using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Application.Payments;
using Nexora.Purchasing.Application.Returns;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;

namespace Nexora.Purchasing.Application.Bills;

/// <summary>Submits a draft bill for approval (SupplierBills.md §1.8); it posts when Workflow completes the approval.</summary>
public sealed record PostBill(Guid Id, uint RowVersion);

/// <summary>
/// Posting of supplier bills (task plan §2.3). <see cref="SubmitAsync"/> re-checks the draft (§1.7) and asks Workflow;
/// <see cref="PostAsync"/> re-checks again, takes the gapless number and posts in one transaction with the stock and accounting
/// events in the outbox.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillPosting(
    CompanyGuard guard, PurchasingOrganizationResolver organizations, BillDrafter drafter, BillService service, BillQueryService queries, IBillRepository bills,
    IDocumentSequences sequences, IFinancialYears years, IPurchasingSettings settings, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
    ICurrentUser currentUser)
{
    public const string PeriodNotOpen = "period.not_open";
    public const string TypeToken = DocumentTypes.PurchaseBill;

    public Task<BillDto> SubmitAsync(PostBill command, CancellationToken cancellationToken) => BillFailures.RunAsync(async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var bill = await service.RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        bill.EnsureStatus(BillStatuses.Draft);
        await RecheckAsync(company, bill, checkOverridePermission: true, cancellationToken);
        var unit = await organizations.FindAsync(bill.OrganizationUnitId, cancellationToken) ?? throw new NotFoundException("Organisation", bill.OrganizationUnitId);
        var currency = company.BaseCurrencyCode
            ?? throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var type = bill.TaxOverridden ? PurchasingApprovalTypes.BillTaxOverride : PurchasingApprovalTypes.Bill;
        var submissionId = Guid.CreateVersion7();
        bill.Submit(type, submissionId);
        var initiator = Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty;
        var description = $"{bill.DraftRef} - {bill.PartyName} - {bill.Lines.Count} line(s) - {PurchasingFormat.Number(BillQueryService.Money(bill.TotalAmount))} {currency}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, type, bill.Id, unit.Id, PurchasingOrganizationResolver.PathIds(unit), BillQueryService.Money(bill.TotalAmount), currency, initiator,
            ApprovalRequiredWithoutRule: false, new ApprovalSummary(bill.DraftRef, bill.BillDate, description.Length <= 200 ? description : description[..200], bill.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(BillService.Entry("purchasing.bill.submitted", bill), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(bill, cancellationToken);
    });

    /// <summary>
    /// Posts an approved (Submitted) bill: re-check, number (row lock), supplier snapshot, Posted, outbox
    /// (<c>PurchaseBillPostedV1</c> with stock lines, <c>PurchaseBillAccountingPostedV1</c>, audit), one save. The caller holds no transaction.
    /// </summary>
    /// <remarks>beforeSave runs inside the transaction before the save (the consumer marks its message processed).</remarks>
    public async Task PostAsync(PurchasingOrganization company, PurchaseBill bill, string actor, DateTimeOffset at, Action? beforeSave, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(bill);
        bill.EnsureStatus(BillStatuses.Submitted);
        var drafted = await RecheckAsync(company, bill, checkOverridePermission: false, cancellationToken);
        var unit = drafted.Unit;
        var format = (await settings.GetAsync(company.Id, cancellationToken)).BillFormat;
        await using var transaction = await bills.BeginTransactionAsync(cancellationToken);
        await bills.LockAsync(bill.Id, cancellationToken);
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : company.Id;
        var value = await sequences.NextValueAsync(company.Id, DocumentTypes.PurchaseBill, scope, drafted.Year.YearId, cancellationToken);
        bill.AssignNumber(DocumentNumber.Format(format, new DocumentNumberContext(
            TypeToken, drafted.Year.YearCode, drafted.Year.StartDate, drafted.Year.EndDate, bill.BillDate, unit.Code, value)));
        var supplier = drafted.Supplier!;
        bill.Post(new PartySnapshot(supplier.Gstin, supplier.StateCode, supplier.RegistrationType, supplier.Address), actor, at);

        if (bill.HasStockLines)
        {
            await publisher.PublishAsync(Stock(bill));
        }

        var accounting = Accounting(bill);
        bills.Add(PurchaseAccountingEvent.Published(accounting.EventId, bill, at));
        await publisher.PublishAsync(accounting);
        beforeSave?.Invoke();
        await audit.RecordAsync(BillService.Entry("purchasing.bill.posted", bill) with { UserId = actor, OrganizationId = company.Id }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// The re-check of §1.7 on the stored bill: supplier, categories, purities and location still valid, tax unchanged (409
    /// <c>tax.changed</c>), period open (422 <c>period.not_open</c>), attachment when required, supplier's number unique.
    /// </summary>
    public async Task<DraftedBill> RecheckAsync(PurchasingOrganization company, PurchaseBill bill, bool checkOverridePermission, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bill);
        var drafted = await drafter.DraftAsync(company, InputOf(bill), forSave: true, checkOverridePermission, cancellationToken);
        if (TaxChanged(bill, drafted))
        {
            throw new DomainException(BillErrors.TaxChanged, "Tax rates changed since the bill was saved; save the bill again to take the current rates.");
        }

        var period = await years.ForDateAsync(company.Id, bill.BillDate, cancellationToken);
        if (period is null || !string.Equals(period.PeriodStatus, "Open", StringComparison.Ordinal))
        {
            throw new DomainException(PeriodNotOpen, $"The accounting period of {PurchasingFormat.Date(bill.BillDate)} is not open.");
        }

        if ((await settings.GetAsync(company.Id, cancellationToken)).AttachmentRequired && bill.AttachmentCount == 0)
        {
            throw new DomainException(BillErrors.AttachmentRequired,
                "Attach the scanned supplier bill before posting (an upload completed a moment ago may need a few seconds; try again).");
        }

        await service.EnsureUniqueAsync(company, drafted, bill.Id, cancellationToken);
        return drafted;
    }

    /// <summary>The stored bill as input: an override is kept as the chosen tax code; board-rate amounts are kept as entered.</summary>
    public static BillInput InputOf(PurchaseBill bill)
    {
        ArgumentNullException.ThrowIfNull(bill);
        return new BillInput(
            bill.OrganizationUnitId, bill.PartyId, bill.SupplierBillNo, bill.BillDate, bill.DueDate, bill.LocationId, bill.RoundOff, null, bill.Note,
            bill.Lines.OrderBy(l => l.LineNo).Select(l => new BillLineInput(
                l.CategoryId, l.Description, l.PurityId, l.PurityPercent, l.GrossWeight, l.LineKind == BillLineKinds.Jewellery ? l.StoneWeight : null, l.Amount, false,
                l.TaxCodeId is { } code && code != l.DefaultTaxCodeId ? code : null)).ToList());
    }

    private static bool TaxChanged(PurchaseBill bill, DraftedBill drafted)
    {
        if (bill.TaxTreatment != drafted.TaxTreatment || bill.InterState != drafted.InterState)
        {
            return true;
        }

        var stored = bill.Lines.OrderBy(l => l.LineNo).ToList();
        return stored.Count != drafted.Lines.Count || stored.Zip(drafted.Lines).Any(p =>
            p.First.TaxCodeId != p.Second.TaxCodeId || p.First.RateVersionId != p.Second.RateVersionId || p.First.CgstAmount != p.Second.Cgst || p.First.SgstAmount != p.Second.Sgst
            || p.First.UtgstAmount != p.Second.Utgst || p.First.IgstAmount != p.Second.Igst || p.First.CessAmount != p.Second.Cess);
    }

    /// <summary>The operational event Inventory receives the stock lines from (§1.9; no GSTIN).</summary>
    public static PurchaseBillPostedV1 Stock(PurchaseBill bill) => new(
        bill.Id, bill.Number!, bill.OrganizationUnitId, bill.LocationId!.Value, bill.BillDate, bill.PartyId,
        bill.Lines.Where(l => BillLineKinds.IsStock(l.LineKind)).OrderBy(l => l.LineNo).Select(l => new PurchaseBillStockLine(
            l.Id, l.LineNo, l.LineKind, l.CategoryId, l.MetalId!.Value, l.PurityId!.Value, l.PurityPercent!.Value, l.GrossWeight!.Value, l.StoneWeight ?? 0m, l.NetWeight!.Value,
            l.FineWeight!.Value, BillQueryService.Money(l.Amount), l.Description)).ToList())
    {
        OrganizationId = bill.OrganizationId,
    };

    /// <summary>
    /// <c>PURCHASE_BILL_POSTED</c> (§1.10): value lines per component and item category, tax components, round-off and Gross;
    /// amounts positive with 2 decimals, zero lines left out; Σ debits = Gross.
    /// </summary>
    public static PurchaseBillAccountingPostedV1 Accounting(PurchaseBill bill)
    {
        ArgumentNullException.ThrowIfNull(bill);
        var lines = new List<AccountingComponentLine>();
        foreach (var group in bill.Lines.GroupBy(l => (Component: Component(l.LineKind), l.CategoryCode)).OrderBy(g => g.Key.Component, StringComparer.Ordinal)
            .ThenBy(g => g.Key.CategoryCode, StringComparer.Ordinal))
        {
            Add(lines, group.Key.Component, group.Sum(l => l.Amount), group.Key.CategoryCode);
        }

        Add(lines, "CGST", bill.Lines.Sum(l => l.CgstAmount), null);
        Add(lines, "SGST", bill.Lines.Sum(l => l.SgstAmount), null);
        Add(lines, "UTGST", bill.Lines.Sum(l => l.UtgstAmount), null);
        Add(lines, "IGST", bill.Lines.Sum(l => l.IgstAmount), null);
        Add(lines, "Cess", bill.Lines.Sum(l => l.CessAmount), null);
        Add(lines, bill.RoundOff >= 0 ? "RoundOffDebit" : "RoundOffCredit", Math.Abs(bill.RoundOff), null);
        Add(lines, "Gross", bill.TotalAmount, null);
        var document = new AccountingSourceDocument(
            bill.OrganizationUnitId, "Purchasing", "SupplierBill", bill.Id.ToString(), bill.Number!, bill.BillDate,
            Narration(bill), bill.PartyId, null, null, bill.DueDate);
        return new PurchaseBillAccountingPostedV1(document, lines) { OrganizationId = bill.OrganizationId };
    }

    private static string Narration(PurchaseBill bill)
    {
        var text = $"Supplier bill {bill.Number} - {bill.PartyName} - their no. {bill.SupplierBillNo}";
        return text.Length <= 300 ? text : text[..300];
    }

    private static string Component(string kind) => kind switch
    {
        BillLineKinds.Metal => "MetalValue",
        BillLineKinds.Jewellery => "JewelleryValue",
        BillLineKinds.Stone => "StoneValue",
        _ => "ServiceCharges",
    };

    private static void Add(List<AccountingComponentLine> lines, string component, decimal amount, string? category)
    {
        var rounded = BillQueryService.Money(amount);
        if (rounded > 0)
        {
            lines.Add(new AccountingComponentLine(component, rounded, category));
        }
    }
}

/// <summary>
/// Workflow answers for supplier bills (§1.8): an approval posts the bill as the last approver (or <c>system:workflow</c>); a check
/// that fails at that moment makes the bill Rejected with the code as reason (audited, nothing posted). A rejection sets Rejected.
/// Idempotent (inbox); a bill that is no longer Submitted with that submission is left as it is. An outage is thrown (retry).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillApprovalAnswers(
    BillPosting posting, PurchasingOrganizationResolver organizations, IBillRepository bills, IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork,
    IDataScope dataScope, ILogger<BillApprovalAnswers> logger)
{
    public const string WorkflowActor = "system:workflow";

    public async Task ApplyAsync(Guid eventId, string consumer, Guid billId, Guid submissionId, bool approved, string? by, string? comment, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a supplier bill (message consumer without a user)");
        var bill = await bills.GetAnyScopeAsync(billId, cancellationToken);
        if (bill is null || bill.Status != BillStatuses.Submitted || bill.ApprovalSubmissionId != submissionId)
        {
            await DoneAsync(eventId, consumer, cancellationToken);
            return;
        }

        if (!approved)
        {
            await RejectAsync(bill, string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim(), actor, at, eventId, consumer, cancellationToken);
            return;
        }

        var company = await organizations.FindAsync(bill.OrganizationId, cancellationToken) ?? throw new NotFoundException("Organisation", bill.OrganizationId);
        try
        {
            bill.Approve(actor, at);
            await posting.PostAsync(company, bill, actor, at, () => processedEvents.MarkProcessed(eventId, consumer), cancellationToken);
        }
        catch (Exception ex) when (ex is DomainException or ConflictException or FluentValidation.ValidationException or ForbiddenAccessException or NotFoundException)
        {
            // The supplier, masters, tax or period changed while the bill waited: Rejected with the reason, nothing else changes.
            var code = ex switch
            {
                DomainException d => d.Code,
                ConflictException c => c.Code,
                FluentValidation.ValidationException v => v.Errors.FirstOrDefault()?.ErrorCode ?? BillErrors.LineInvalid,
                _ => BillErrors.StatusInvalid,
            };
            logger.LogWarning("Approved supplier bill {BillId} could not be posted: {Code}.", bill.Id, code);
            bills.ClearChanges();
            var current = await bills.GetAnyScopeAsync(billId, cancellationToken);
            if (current is null || current.Status != BillStatuses.Submitted)
            {
                await DoneAsync(eventId, consumer, cancellationToken);
                return;
            }

            var message = ex is FluentValidation.ValidationException ve ? ve.Errors.FirstOrDefault()?.ErrorMessage ?? ex.Message : ex.Message;
            await RejectAsync(current, $"{code}: {message}", actor, at, eventId, consumer, cancellationToken);
        }
    }

    private async Task RejectAsync(PurchaseBill bill, string reason, string actor, DateTimeOffset at, Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        bill.Reject(reason, actor, at);
        await audit.RecordAsync(BillService.Entry("purchasing.bill.rejected", bill) with { UserId = actor, OrganizationId = bill.OrganizationId }, cancellationToken);
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task DoneAsync(Guid eventId, string consumer, CancellationToken cancellationToken)
    {
        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Accounting Engine answers to the events Purchasing published (<c>PURCHASE_BILL_POSTED</c>, <c>SUPPLIER_PAYMENT_MADE</c>,
/// <c>PURCHASE_RETURN_POSTED</c>, <c>JOBWORK_METAL_ISSUED</c>, <c>JOBWORK_METAL_RECEIVED</c>): the owner the event row names (bill, payment, return, metal document or job-work receipt, Z22, J21) gets accounting status Posted (journal) or Failed (reason; a reprocessed exception answers
/// Completed later). Answers for events Purchasing did not publish are ignored.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillAccountingAnswers(
    IBillRepository bills, IPaymentRepository payments, IReturnRepository returns, JobWork.IJobWorkRepository jobWork, IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock)
{
    public async Task ApplyAsync(Guid eventId, string consumer, Guid sourceEventId, Action<PurchaseAccountingEvent, IAccountingAnswered?, DateTimeOffset> apply,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope("Accounting Engine answer for a Purchasing document (message consumer without a user)");
        await using var transaction = await bills.BeginTransactionAsync(cancellationToken);
        if (await bills.GetAccountingEventAsync(sourceEventId, cancellationToken) is { } accounting)
        {
            // Row lock first: another answer for the same document (a bill's stock receipt) waits instead of failing with a
            // concurrency conflict, which is not retried.
            await (accounting switch
            {
                { BillId: { } lockedBill } => bills.LockAsync(lockedBill, cancellationToken),
                { PaymentId: { } lockedPayment } => payments.LockAsync(lockedPayment, cancellationToken),
                { ReturnId: { } lockedReturn } => returns.LockAsync(lockedReturn, cancellationToken),
                { MetalDocumentId: { } lockedDocument } => jobWork.LockMetalDocumentAsync(lockedDocument, cancellationToken),
                { JobReceiptId: { } lockedReceipt } => jobWork.LockReceiptAsync(lockedReceipt, cancellationToken),
                { SettlementId: { } lockedSettlement } => jobWork.LockSettlementAsync(lockedSettlement, cancellationToken),
                _ => Task.CompletedTask,
            });
            IAccountingAnswered? owner = accounting switch
            {
                { BillId: { } billId } => await bills.GetAnyScopeAsync(billId, cancellationToken),
                { PaymentId: { } paymentId } => await payments.GetAnyScopeAsync(paymentId, cancellationToken),
                { ReturnId: { } returnId } => await returns.GetAnyScopeAsync(returnId, cancellationToken),
                { MetalDocumentId: { } documentId } => await jobWork.GetMetalDocumentAnyScopeAsync(documentId, cancellationToken),
                { JobReceiptId: { } receiptId } => await jobWork.GetReceiptAnyScopeAsync(receiptId, cancellationToken),
                { SettlementId: { } settlementId } => await jobWork.GetSettlementAnyScopeAsync(settlementId, cancellationToken),
                _ => null,
            };
            apply(accounting, owner, clock.GetUtcNow());
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

public static class BillPostingHandler
{
    public static Task<BillDto> Handle(PostBill command, BillPosting posting, CancellationToken cancellationToken) => posting.SubmitAsync(command, cancellationToken);
}

/// <summary><c>ApprovalCompletedV1</c> of Purchasing's types (Z22): a bill, payment, return or fine-gold settlement posts (other types are ignored).</summary>
public static class BillApprovalCompletedHandler
{
    public const string ConsumerName = "purchasing.approval-completed";

    public static Task Handle(
        ApprovalCompletedV1 completed, BillApprovalAnswers answers, PaymentApprovalAnswers paymentAnswers, ReturnApprovalAnswers returnAnswers,
        JobWork.SettlementApprovalAnswers settlementAnswers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);

        // approved_by holds the last approver (varchar(100)); an automatic approval records no user.
        var by = completed.ApprovedBy.Count > 0 ? completed.ApprovedBy[^1].ToString() : null;
        if (PurchasingApprovalTypes.IsBillType(completed.TransactionType))
        {
            return answers.ApplyAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true, by, null, completed.OccurredAt,
                cancellationToken);
        }

        if (PurchasingApprovalTypes.IsSettlementType(completed.TransactionType))
        {
            return settlementAnswers.ApplyAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true, by, null,
                completed.OccurredAt, cancellationToken);
        }

        if (PurchasingApprovalTypes.IsReturnType(completed.TransactionType))
        {
            return returnAnswers.ApplyAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true, by, null, completed.OccurredAt,
                cancellationToken);
        }

        return PurchasingApprovalTypes.IsPaymentType(completed.TransactionType)
            ? paymentAnswers.ApplyAsync(completed.EventId, ConsumerName, completed.TransactionId, completed.SubmissionId, approved: true, by, null, completed.OccurredAt,
                cancellationToken)
            : Task.CompletedTask;
    }
}

/// <summary><c>ApprovalRejectedV1</c> of Purchasing's types (Z22): the bill, payment, return or settlement becomes Rejected.</summary>
public static class BillApprovalRejectedHandler
{
    public const string ConsumerName = "purchasing.approval-rejected";

    public static Task Handle(
        ApprovalRejectedV1 rejected, BillApprovalAnswers answers, PaymentApprovalAnswers paymentAnswers, ReturnApprovalAnswers returnAnswers,
        JobWork.SettlementApprovalAnswers settlementAnswers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rejected);
        if (PurchasingApprovalTypes.IsBillType(rejected.TransactionType))
        {
            return answers.ApplyAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false, rejected.RejectedBy?.ToString(),
                rejected.Comment, rejected.OccurredAt, cancellationToken);
        }

        if (PurchasingApprovalTypes.IsSettlementType(rejected.TransactionType))
        {
            return settlementAnswers.ApplyAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false,
                rejected.RejectedBy?.ToString(), rejected.Comment, rejected.OccurredAt, cancellationToken);
        }

        if (PurchasingApprovalTypes.IsReturnType(rejected.TransactionType))
        {
            return returnAnswers.ApplyAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false, rejected.RejectedBy?.ToString(),
                rejected.Comment, rejected.OccurredAt, cancellationToken);
        }

        return PurchasingApprovalTypes.IsPaymentType(rejected.TransactionType)
            ? paymentAnswers.ApplyAsync(rejected.EventId, ConsumerName, rejected.TransactionId, rejected.SubmissionId, approved: false, rejected.RejectedBy?.ToString(),
                rejected.Comment, rejected.OccurredAt, cancellationToken)
            : Task.CompletedTask;
    }
}

public static class BillAccountingPostingCompletedHandler
{
    public const string ConsumerName = "purchasing.accounting-posting-completed";

    public static Task Handle(AccountingPostingCompletedV1 completed, BillAccountingAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(completed);
        return answers.ApplyAsync(completed.EventId, ConsumerName, completed.SourceEventId, (e, owner, at) =>
        {
            e.Completed(completed.JournalId, completed.JournalNumber, at);
            owner?.AccountingCompleted(completed.JournalId, completed.JournalNumber);
        }, cancellationToken);
    }
}

public static class BillAccountingPostingFailedHandler
{
    public const string ConsumerName = "purchasing.accounting-posting-failed";

    public static Task Handle(AccountingPostingFailedV1 failed, BillAccountingAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return answers.ApplyAsync(failed.EventId, ConsumerName, failed.SourceEventId, (e, owner, at) =>
        {
            e.Failed(failed.ReasonCode, failed.Message, at);
            owner?.AccountingFailed(failed.ReasonCode, failed.Message);
        }, cancellationToken);
    }
}
