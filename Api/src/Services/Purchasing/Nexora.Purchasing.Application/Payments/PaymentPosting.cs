using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Payments;

namespace Nexora.Purchasing.Application.Payments;

/// <summary>Submits a draft payment for approval (SupplierPayments.md §1.3); it posts when Workflow completes the approval.</summary>
public sealed record PostPayment(Guid Id, uint RowVersion);

/// <summary>
/// Posting of supplier payments (SupplierPayments.md §1.3–§1.4). <see cref="SubmitAsync"/> re-checks the draft and asks Workflow;
/// <see cref="PostAsync"/> re-checks again (allocations still open, Z6), takes the gapless <c>PP/</c> number and posts in one transaction
/// with <c>SUPPLIER_PAYMENT_MADE</c> in the outbox. Purchasing never writes GL: the Engine posts the event and applies the allocations.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PaymentPosting(
    CompanyGuard guard, PurchasingOrganizationResolver organizations, PaymentDrafter drafter, PaymentService service, PaymentQueryService queries,
    IPaymentRepository payments, IBillRepository bills, IDocumentSequences sequences, IPurchasingSettings settings, IIntegrationEventPublisher publisher, IAuditPublisher audit,
    IUnitOfWork unitOfWork, ICurrentUser currentUser)
{
    public const string SourceModule = "Purchasing";

    public Task<PaymentDto> SubmitAsync(PostPayment command, CancellationToken cancellationToken) => PaymentFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var payment = await service.RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        payment.EnsureStatus(BillStatuses.Draft);
        var drafted = await RecheckAsync(company, payment, cancellationToken);
        await service.EnsureCashLimitAsync(company, drafted, payment.Id, payment.DraftRef, cancellationToken);
        var unit = await organizations.FindAsync(payment.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", payment.OrganizationUnitId);
        var currency = company.BaseCurrencyCode
            ?? throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var submissionId = Guid.CreateVersion7();
        payment.Submit(submissionId);
        var initiator = Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty;
        var amount = PaymentQueryService.Money(payment.PaidAmount);
        var description = $"{payment.DraftRef} - {payment.PartyName} - {payment.Mode} - {PurchasingFormat.Number(amount)} {currency}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, PurchasingApprovalTypes.Payment, payment.Id, unit.Id, PurchasingOrganizationResolver.PathIds(unit), amount, currency, initiator,
            ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(payment.DraftRef, payment.PaymentDate, description.Length <= 200 ? description : description[..200], payment.Allocations.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(PaymentService.Entry("purchasing.payment.submitted", payment), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(payment, cancellationToken);
    }, posting: true);

    /// <summary>
    /// Posts an approved (Submitted) payment: re-check (allocations open, period open, cash limit), number (row lock), Posted, outbox
    /// (<c>SupplierPaymentAccountingPostedV1</c>, audit), one save. The caller holds no transaction.
    /// </summary>
    /// <remarks>beforeSave runs inside the transaction before the save (the consumer marks its message processed).</remarks>
    public async Task PostAsync(PurchasingOrganization company, SupplierPayment payment, string actor, DateTimeOffset at, Action? beforeSave, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(payment);
        payment.EnsureStatus(BillStatuses.Submitted);
        var drafted = await RecheckAsync(company, payment, cancellationToken);
        if (await drafter.CashLimitRefusalAsync(company, drafted, payment.Id, cancellationToken) is { } refusal)
        {
            throw refusal;
        }

        payment.RefreshOutstanding(drafted.Allocations.ToDictionary(a => a.DocumentRef, a => a.Outstanding, StringComparer.Ordinal));
        var format = (await settings.GetAsync(company.Id, cancellationToken)).PaymentFormat;
        await using var transaction = await payments.BeginTransactionAsync(cancellationToken);
        await payments.LockAsync(payment.Id, cancellationToken);
        var unit = drafted.Unit;
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : company.Id;
        var value = await sequences.NextValueAsync(company.Id, DocumentTypes.SupplierPayment, scope, drafted.Year.YearId, cancellationToken);
        payment.AssignNumber(DocumentNumber.Format(format, new DocumentNumberContext(
            DocumentTypes.SupplierPayment, drafted.Year.YearCode, drafted.Year.StartDate, drafted.Year.EndDate, payment.PaymentDate, unit.Code, value)));
        payment.Post(actor, at);
        var accounting = Accounting(payment);
        bills.Add(PurchaseAccountingEvent.Published(accounting.EventId, payment, at));
        await publisher.PublishAsync(accounting);
        beforeSave?.Invoke();
        await audit.RecordAsync(PaymentService.Entry("purchasing.payment.posted", payment) with { UserId = actor, OrganizationId = company.Id }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// The re-check on the stored payment: party, account, period open (422 <c>period.not_open</c>), every allocation still an open credit item
    /// of the party with enough outstanding (400 at save, 409 <c>allocation.exceeds_open</c> at posting through <see cref="PaymentFailures"/>).
    /// </summary>
    public async Task<DraftedPayment> RecheckAsync(PurchasingOrganization company, SupplierPayment payment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return await drafter.DraftAsync(company, InputOf(payment), forSave: true, checkDiscountPermission: false, cancellationToken);
    }

    /// <summary>The stored payment as input (amounts and discounts as saved).</summary>
    public static PaymentInput InputOf(SupplierPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return new PaymentInput(
            payment.OrganizationUnitId, payment.PartyId, payment.PaymentDate, payment.Mode, payment.BankAccountId, payment.InstrumentNo, payment.InstrumentDate, payment.PaidAmount,
            payment.Note, payment.Allocations.OrderBy(a => a.LineNo).Select(a => new PaymentAllocationInput(a.DocumentRef, a.Amount, a.DiscountAmount)).ToList());
    }

    /// <summary>
    /// <c>SUPPLIER_PAYMENT_MADE</c> v1 (§1.4): components <c>Paid</c> (*Paying*) and <c>EarlyDiscount</c> (Σ discount), zero lines left out;
    /// allocations by document ref (allocate + discount per line, mode Exact).
    /// </summary>
    public static SupplierPaymentAccountingPostedV1 Accounting(SupplierPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var lines = new List<AccountingComponentLine>();
        Add(lines, "Paid", payment.PaidAmount);
        Add(lines, "EarlyDiscount", payment.DiscountAmount);
        var allocations = payment.Allocations.OrderBy(a => a.LineNo)
            .Select(a => new AccountingAllocation(a.DocumentRef, PaymentQueryService.Money(a.Settled)))
            .Where(a => a.Amount > 0)
            .ToList();
        var document = new AccountingSourceDocument(
            payment.OrganizationUnitId, SourceModule, DocumentTypes.SupplierPayment, payment.Id.ToString(), payment.Number!, payment.PaymentDate, Narration(payment),
            payment.PartyId, payment.BankAccountId, payment.Mode, null);
        return new SupplierPaymentAccountingPostedV1(document, lines, allocations) { OrganizationId = payment.OrganizationId };
    }

    private static string Narration(SupplierPayment payment)
    {
        var text = $"Supplier payment {payment.Number} - {payment.PartyName} - {payment.Mode}{(payment.InstrumentNo is null ? string.Empty : " " + payment.InstrumentNo)}";
        return text.Length <= 300 ? text : text[..300];
    }

    private static void Add(List<AccountingComponentLine> lines, string component, decimal amount)
    {
        var rounded = PaymentQueryService.Money(amount);
        if (rounded > 0)
        {
            lines.Add(new AccountingComponentLine(component, rounded, null));
        }
    }
}

/// <summary>
/// Workflow answers for supplier payments (§1.3): an approval posts the payment as the last approver (or <c>system:workflow</c>); a check
/// that fails at that moment makes the payment Rejected with the code as reason (audited, nothing posted). A rejection sets Rejected.
/// Idempotent (inbox); a payment that is no longer Submitted with that submission is left as it is. An outage is thrown (retry).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PaymentApprovalAnswers(
    PaymentPosting posting, PurchasingOrganizationResolver organizations, IPaymentRepository payments, IAuditPublisher audit, IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork, IDataScope dataScope, ILogger<PaymentApprovalAnswers> logger)
{
    public async Task ApplyAsync(Guid eventId, string consumer, Guid paymentId, Guid submissionId, bool approved, string? by, string? comment, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? BillApprovalAnswers.WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a supplier payment (message consumer without a user)");
        var payment = await payments.GetAnyScopeAsync(paymentId, cancellationToken);
        if (payment is null || payment.Status != BillStatuses.Submitted || payment.ApprovalSubmissionId != submissionId)
        {
            await DoneAsync(eventId, consumer, cancellationToken);
            return;
        }

        if (!approved)
        {
            await RejectAsync(payment, string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim(), actor, at, eventId, consumer, cancellationToken);
            return;
        }

        var company = await organizations.FindAsync(payment.OrganizationId, cancellationToken) ?? throw new NotFoundException("Organisation", payment.OrganizationId);
        try
        {
            payment.Approve(actor, at);
            await posting.PostAsync(company, payment, actor, at, () => processedEvents.MarkProcessed(eventId, consumer), cancellationToken);
        }
        catch (Exception ex) when (ex is DomainException or ConflictException or FluentValidation.ValidationException or ForbiddenAccessException or NotFoundException)
        {
            // The party, account, period or open items changed while the payment waited: Rejected with the reason, nothing posted.
            var code = ex switch
            {
                DomainException d => d.Code,
                ConflictException c => c.Code,
                FluentValidation.ValidationException v => v.Errors.FirstOrDefault()?.ErrorCode ?? PaymentErrors.AllocationInvalid,
                _ => BillErrors.StatusInvalid,
            };
            if (code is PaymentErrors.AllocationUnknown)
            {
                code = PaymentErrors.ExceedsOpen;
            }

            logger.LogWarning("Approved supplier payment {PaymentId} could not be posted: {Code}.", payment.Id, code);
            payments.ClearChanges();
            var current = await payments.GetAnyScopeAsync(paymentId, cancellationToken);
            if (current is null || current.Status != BillStatuses.Submitted)
            {
                await DoneAsync(eventId, consumer, cancellationToken);
                return;
            }

            var message = ex is FluentValidation.ValidationException ve ? ve.Errors.FirstOrDefault()?.ErrorMessage ?? ex.Message : ex.Message;
            await RejectAsync(current, $"{code}: {message}", actor, at, eventId, consumer, cancellationToken);
        }
    }

    private async Task RejectAsync(SupplierPayment payment, string reason, string actor, DateTimeOffset at, Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        payment.Reject(reason, actor, at);
        await audit.RecordAsync(PaymentService.Entry("purchasing.payment.rejected", payment) with { UserId = actor, OrganizationId = payment.OrganizationId }, cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task DoneAsync(Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public static class PaymentPostingHandler
{
    public static Task<PaymentDto> Handle(PostPayment command, PaymentPosting posting, CancellationToken cancellationToken) => posting.SubmitAsync(command, cancellationToken);
}
