using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Numbering;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Workflow;
using Nexora.Purchasing.Application.Bills;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Application.Returns;

/// <summary>Submits a draft return for approval (SupplierBills.md §2.2); it posts when Workflow completes the approval.</summary>
public sealed record PostReturn(Guid Id, uint RowVersion);

/// <summary><i>Retry stock issue</i> of a posted return whose stock issue Inventory refused (§2.4).</summary>
public sealed record RetryReturnStock(Guid Id, uint RowVersion);

/// <summary>
/// Posting of purchase returns (SupplierBills.md §2.2–§2.4). <see cref="SubmitAsync"/> re-checks the draft and asks Workflow (type
/// <c>purchasing.return</c>); <see cref="PostAsync"/> locks the bill, re-checks again (rest of the bill, stock, period), takes the gapless
/// <c>DN/</c> number and posts in one transaction: with stock lines <c>PurchaseReturnPostedV1</c> goes to Inventory (the accounting event
/// follows its answer, with Inventory's stock value); a value-only return publishes <c>PURCHASE_RETURN_POSTED</c> at once. Purchasing
/// never writes GL.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReturnPosting(
    CompanyGuard guard, PurchasingOrganizationResolver organizations, ReturnDrafter drafter, ReturnService service, ReturnQueryService queries, IReturnRepository returns,
    IBillRepository bills, IDocumentSequences sequences, IPurchasingSettings settings, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork,
    ICurrentUser currentUser)
{
    public const string SourceModule = "Purchasing";

    public Task<ReturnDto> SubmitAsync(PostReturn command, CancellationToken cancellationToken) => ReturnFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var purchaseReturn = await service.RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        purchaseReturn.EnsureStatus(BillStatuses.Draft);
        await RecheckAsync(company, purchaseReturn, cancellationToken);
        var unit = await organizations.FindAsync(purchaseReturn.OrganizationUnitId, cancellationToken)
            ?? throw new NotFoundException("Organisation", purchaseReturn.OrganizationUnitId);
        var currency = company.BaseCurrencyCode
            ?? throw PurchasingValidation.Invalid(BillErrors.UnitInvalid, "unitId", "The company has no base currency; approvals need one.");
        var submissionId = Guid.CreateVersion7();
        purchaseReturn.Submit(submissionId);
        var initiator = Guid.TryParse(currentUser.UserId, out var userId) ? userId : Guid.Empty;
        var amount = ReturnQueryService.Money(purchaseReturn.TotalAmount);
        var description = $"{purchaseReturn.DraftRef} - {purchaseReturn.PartyName} - against {purchaseReturn.BillNumber} - {PurchasingFormat.Number(amount)} {currency}";
        await publisher.PublishAsync(new ApprovalRequestedV1(
            submissionId, PurchasingApprovalTypes.Return, purchaseReturn.Id, unit.Id, PurchasingOrganizationResolver.PathIds(unit), amount, currency, initiator,
            ApprovalRequiredWithoutRule: false,
            new ApprovalSummary(purchaseReturn.DraftRef, purchaseReturn.ReturnDate, description.Length <= 200 ? description : description[..200], purchaseReturn.Lines.Count))
        {
            OrganizationId = company.Id,
        });
        await audit.RecordAsync(ReturnService.Entry("purchasing.return.submitted", purchaseReturn), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(purchaseReturn, cancellationToken);
    });

    /// <summary>
    /// Posts an approved (Submitted) return: bill row lock, re-check, number (row lock), Posted, outbox (stock or accounting event, audit),
    /// one save. The caller holds no transaction.
    /// </summary>
    /// <remarks>beforeSave runs inside the transaction before the save (the consumer marks its message processed).</remarks>
    public async Task PostAsync(PurchasingOrganization company, PurchaseReturn purchaseReturn, string actor, DateTimeOffset at, Action? beforeSave,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        purchaseReturn.EnsureStatus(BillStatuses.Submitted);
        var format = (await settings.GetAsync(company.Id, cancellationToken)).ReturnFormat;
        await using var transaction = await returns.BeginTransactionAsync(cancellationToken);
        await bills.LockAsync(purchaseReturn.BillId, cancellationToken);
        var drafted = await RecheckAsync(company, purchaseReturn, cancellationToken);
        var unit = drafted.Unit;
        var scope = DocumentNumber.IsPerBranch(format) ? unit.Id : company.Id;
        var value = await sequences.NextValueAsync(company.Id, DocumentTypes.PurchaseReturn, scope, drafted.Year.YearId, cancellationToken);
        purchaseReturn.AssignNumber(DocumentNumber.Format(format, new DocumentNumberContext(
            DocumentTypes.PurchaseReturn, drafted.Year.YearCode, drafted.Year.StartDate, drafted.Year.EndDate, purchaseReturn.ReturnDate, unit.Code, value)));
        purchaseReturn.Post(actor, at);
        if (purchaseReturn.HasStockLines)
        {
            await publisher.PublishAsync(Stock(purchaseReturn));
        }
        else
        {
            await PublishAccountingAsync(bills, publisher, purchaseReturn, at);
        }

        beforeSave?.Invoke();
        await audit.RecordAsync(ReturnService.Entry("purchasing.return.posted", purchaseReturn) with { UserId = actor, OrganizationId = company.Id }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary><i>Retry stock issue</i>: a return with stock Failed waits for Inventory again and <c>PurchaseReturnPostedV1</c> is published again.</summary>
    public Task<ReturnDto> RetryStockAsync(RetryReturnStock command, CancellationToken cancellationToken) => ReturnFailures.RunAsync(async () =>
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var purchaseReturn = await service.RequireAsync(company, command.Id, command.RowVersion, cancellationToken);
        purchaseReturn.RetryStock();
        await publisher.PublishAsync(Stock(purchaseReturn));
        await audit.RecordAsync(ReturnService.Entry("purchasing.return.stock-retried", purchaseReturn), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await queries.DetailAsync(purchaseReturn, cancellationToken);
    });

    /// <summary>
    /// The re-check on the stored return (§2.1): bill posted and visible, period open, every line within the rest of its bill line (amount,
    /// weight and each tax share; 422 <c>return.exceeds_bill</c>) and its stock still available (422 <c>return.stock_unavailable</c>).
    /// </summary>
    public async Task<DraftedReturn> RecheckAsync(PurchasingOrganization company, PurchaseReturn purchaseReturn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        var drafted = await drafter.DraftAsync(company, InputOf(purchaseReturn), forSave: true, purchaseReturn.Id, cancellationToken);
        foreach (var line in purchaseReturn.Lines.OrderBy(l => l.LineNo))
        {
            var left = drafted.Lines.First(d => d.BillLine.Id == line.BillLineId).Remaining;
            if (line.CgstAmount > left.Cgst || line.SgstAmount > left.Sgst || line.UtgstAmount > left.Utgst || line.IgstAmount > left.Igst || line.CessAmount > left.Cess)
            {
                throw new DomainException(ReturnErrors.ExceedsBill, $"Line {line.LineNo}: the tax of the return is more than the bill line can still return.");
            }
        }

        return drafted;
    }

    /// <summary>The stored return as input (weights, tags and amounts as saved).</summary>
    public static ReturnInput InputOf(PurchaseReturn purchaseReturn)
    {
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        return new ReturnInput(
            purchaseReturn.BillId, purchaseReturn.ReturnDate, purchaseReturn.Reason, purchaseReturn.RoundOff,
            purchaseReturn.Lines.OrderBy(l => l.LineNo).Select(l => new ReturnLineInput(
                l.BillLineId, l.PieceIds.Length == 0 ? l.GrossWeight : null, l.TagNumbers, l.Amount)).ToList());
    }

    /// <summary>The operational event Inventory issues the stock lines from (§2.4; no GSTIN).</summary>
    public static PurchaseReturnPostedV1 Stock(PurchaseReturn purchaseReturn)
    {
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        return new PurchaseReturnPostedV1(
            purchaseReturn.Id, purchaseReturn.Number!, purchaseReturn.BillId, purchaseReturn.BillNumber, purchaseReturn.OrganizationUnitId, purchaseReturn.ReturnDate,
            purchaseReturn.PartyId,
            purchaseReturn.Lines.Where(l => BillLineKinds.IsStock(l.LineKind)).OrderBy(l => l.LineNo).Select(l => new PurchaseReturnStockLine(
                l.Id, l.LineNo, l.LineKind, l.LotId, l.LotId is null ? null : l.NetWeight, l.PieceIds, l.GrossWeight!.Value)).ToList())
        {
            OrganizationId = purchaseReturn.OrganizationId,
        };
    }

    /// <summary>Records and publishes <c>PURCHASE_RETURN_POSTED</c> for a posted return (stock issued, or value-only).</summary>
    public static async Task PublishAccountingAsync(IBillRepository bills, IIntegrationEventPublisher publisher, PurchaseReturn purchaseReturn, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(bills);
        ArgumentNullException.ThrowIfNull(publisher);
        var accounting = Accounting(purchaseReturn);
        bills.Add(PurchaseAccountingEvent.Published(accounting.EventId, purchaseReturn, at));
        await publisher.PublishAsync(accounting);
    }

    /// <summary>
    /// <c>PURCHASE_RETURN_POSTED</c> v1 (§2.4): Gross (Dr payable) = debit note total; per component and item category the stock lines at
    /// Inventory's stock value and the value lines at their amount (Cr); per stock line amount − stock value as price variance (credit when
    /// positive, debit when negative, summed by sign); the tax shares (Cr); the round-off (positive → credit). Amounts positive with 2
    /// decimals, zero lines left out; Σ debits = Σ credits. Allocation: the bill's number for Gross, mode <c>UpToOpen</c>.
    /// </summary>
    public static PurchaseReturnAccountingPostedV1 Accounting(PurchaseReturn purchaseReturn)
    {
        ArgumentNullException.ThrowIfNull(purchaseReturn);
        var r = purchaseReturn;
        var lines = new List<AccountingComponentLine>();
        decimal Valued(PurchaseReturnLine l) => BillLineKinds.IsStock(l.LineKind) ? Money(l.StockValue ?? 0m) : Money(l.Amount);
        foreach (var group in r.Lines.GroupBy(l => (Component: Component(l.LineKind), l.CategoryCode)).OrderBy(g => g.Key.Component, StringComparer.Ordinal)
            .ThenBy(g => g.Key.CategoryCode, StringComparer.Ordinal))
        {
            Add(lines, group.Key.Component, group.Sum(Valued), group.Key.CategoryCode);
        }

        var variances = r.Lines.Where(l => BillLineKinds.IsStock(l.LineKind)).Select(l => Money(l.Amount) - Money(l.StockValue ?? 0m)).ToList();
        Add(lines, "PriceVarianceCredit", variances.Where(v => v > 0).Sum(), null);
        Add(lines, "PriceVarianceDebit", -variances.Where(v => v < 0).Sum(), null);
        Add(lines, "CGST", r.Lines.Sum(l => l.CgstAmount), null);
        Add(lines, "SGST", r.Lines.Sum(l => l.SgstAmount), null);
        Add(lines, "UTGST", r.Lines.Sum(l => l.UtgstAmount), null);
        Add(lines, "IGST", r.Lines.Sum(l => l.IgstAmount), null);
        Add(lines, "Cess", r.Lines.Sum(l => l.CessAmount), null);
        Add(lines, r.RoundOff >= 0 ? "RoundOffCredit" : "RoundOffDebit", Math.Abs(r.RoundOff), null);
        Add(lines, "Gross", r.TotalAmount, null);
        var document = new AccountingSourceDocument(
            r.OrganizationUnitId, SourceModule, DocumentTypes.PurchaseReturn, r.Id.ToString(), r.Number!, r.ReturnDate, Narration(r), r.PartyId, null, null, null);
        return new PurchaseReturnAccountingPostedV1(document, lines, [new AccountingAllocation(r.BillNumber, Money(r.TotalAmount))])
        {
            OrganizationId = r.OrganizationId,
        };
    }

    private static decimal Money(decimal value) => ReturnQueryService.Money(value);

    private static string Narration(PurchaseReturn purchaseReturn)
    {
        var text = $"Debit note {purchaseReturn.Number} - {purchaseReturn.PartyName} - against {purchaseReturn.BillNumber}";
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
        var rounded = Money(amount);
        if (rounded > 0)
        {
            lines.Add(new AccountingComponentLine(component, rounded, category));
        }
    }
}

/// <summary>
/// Workflow answers for purchase returns (§2.2): an approval posts the return as the last approver (or <c>system:workflow</c>); a check
/// that fails at that moment makes the return Rejected with <c>code: message</c> as reason (audited, nothing posted). A rejection sets
/// Rejected. Idempotent (inbox); a return that is no longer Submitted with that submission is left as it is. An outage is thrown (retry).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReturnApprovalAnswers(
    ReturnPosting posting, PurchasingOrganizationResolver organizations, IReturnRepository returns, IAuditPublisher audit, IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork, IDataScope dataScope, ILogger<ReturnApprovalAnswers> logger)
{
    public async Task ApplyAsync(Guid eventId, string consumer, Guid returnId, Guid submissionId, bool approved, string? by, string? comment, DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var actor = by ?? BillApprovalAnswers.WorkflowActor;
        using var system = SystemActor.Enter(actor);
        using var scope = dataScope.IgnoreDataScope("Workflow answer for a purchase return (message consumer without a user)");
        var purchaseReturn = await returns.GetAnyScopeAsync(returnId, cancellationToken);
        if (purchaseReturn is null || purchaseReturn.Status != BillStatuses.Submitted || purchaseReturn.ApprovalSubmissionId != submissionId)
        {
            await DoneAsync(eventId, consumer, cancellationToken);
            return;
        }

        if (!approved)
        {
            await RejectAsync(purchaseReturn, string.IsNullOrWhiteSpace(comment) ? "Rejected in the approval workflow." : comment.Trim(), actor, at, eventId, consumer,
                cancellationToken);
            return;
        }

        var company = await organizations.FindAsync(purchaseReturn.OrganizationId, cancellationToken)
            ?? throw new NotFoundException("Organisation", purchaseReturn.OrganizationId);
        try
        {
            purchaseReturn.Approve(actor, at);
            await posting.PostAsync(company, purchaseReturn, actor, at, () => processedEvents.MarkProcessed(eventId, consumer), cancellationToken);
        }
        catch (Exception ex) when (ex is DomainException or ConflictException or FluentValidation.ValidationException or ForbiddenAccessException or NotFoundException)
        {
            // The bill, its other returns, the stock or the period changed while the return waited: Rejected with the reason, nothing posted.
            var code = ex switch
            {
                DomainException d => d.Code,
                ConflictException c => c.Code,
                FluentValidation.ValidationException v => v.Errors.FirstOrDefault()?.ErrorCode ?? ReturnErrors.LineInvalid,
                _ => BillErrors.StatusInvalid,
            };
            logger.LogWarning("Approved purchase return {ReturnId} could not be posted: {Code}.", purchaseReturn.Id, code);
            returns.ClearChanges();
            var current = await returns.GetAnyScopeAsync(returnId, cancellationToken);
            if (current is null || current.Status != BillStatuses.Submitted)
            {
                await DoneAsync(eventId, consumer, cancellationToken);
                return;
            }

            var message = ex is FluentValidation.ValidationException ve ? ve.Errors.FirstOrDefault()?.ErrorMessage ?? ex.Message : ex.Message;
            await RejectAsync(current, $"{code}: {message}", actor, at, eventId, consumer, cancellationToken);
        }
    }

    private async Task RejectAsync(PurchaseReturn purchaseReturn, string reason, string actor, DateTimeOffset at, Guid eventId, string consumer,
        CancellationToken cancellationToken)
    {
        purchaseReturn.Reject(reason, actor, at);
        await audit.RecordAsync(ReturnService.Entry("purchasing.return.rejected", purchaseReturn) with { UserId = actor, OrganizationId = purchaseReturn.OrganizationId },
            cancellationToken);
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
/// Inventory's answers for posted returns (§2.4; inbox, idempotent, data scope off): issued → stock Issued with the stock value per line and
/// <c>PURCHASE_RETURN_POSTED</c> published (once); refused → stock Failed with the reason, no accounting.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReturnStockAnswers(
    IReturnRepository returns, IBillRepository bills, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope,
    TimeProvider clock)
{
    public async Task RecordedAsync(StockReturnRecordedV1 recorded, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        if (await processedEvents.HasBeenProcessedAsync(recorded.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope("Inventory stock answer for a purchase return (message consumer)");
        await using var transaction = await returns.BeginTransactionAsync(cancellationToken);
        await returns.LockAsync(recorded.SourceDocumentId, cancellationToken);
        if (await returns.GetAnyScopeAsync(recorded.SourceDocumentId, cancellationToken) is { } purchaseReturn)
        {
            var values = recorded.Values.GroupBy(v => v.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(v => v.CostValue));
            if (purchaseReturn.StockIssued(recorded.StockDocumentId, recorded.StockDocumentNumber, values))
            {
                await ReturnPosting.PublishAccountingAsync(bills, publisher, purchaseReturn, clock.GetUtcNow());
            }
        }

        processedEvents.MarkProcessed(recorded.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RefusedAsync(StockReturnRefusedV1 refused, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        if (await processedEvents.HasBeenProcessedAsync(refused.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope("Inventory stock answer for a purchase return (message consumer)");
        await using var transaction = await returns.BeginTransactionAsync(cancellationToken);
        await returns.LockAsync(refused.SourceDocumentId, cancellationToken);
        (await returns.GetAnyScopeAsync(refused.SourceDocumentId, cancellationToken))?.StockRefused(refused.ReasonCode, refused.Message);
        processedEvents.MarkProcessed(refused.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

public static class ReturnPostingHandler
{
    public static Task<ReturnDto> Handle(PostReturn command, ReturnPosting posting, CancellationToken cancellationToken) => posting.SubmitAsync(command, cancellationToken);

    public static Task<ReturnDto> Handle(RetryReturnStock command, ReturnPosting posting, CancellationToken cancellationToken) =>
        posting.RetryStockAsync(command, cancellationToken);
}

/// <summary>Inventory issued a return's stock (only answers to Purchasing documents).</summary>
public static class ReturnStockRecordedHandler
{
    public const string ConsumerName = "purchasing.stock-return-recorded";

    public static Task Handle(StockReturnRecordedV1 recorded, ReturnStockAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        return string.Equals(recorded.SourceModule, ReturnPosting.SourceModule, StringComparison.Ordinal)
            ? answers.RecordedAsync(recorded, ConsumerName, cancellationToken)
            : Task.CompletedTask;
    }
}

/// <summary>Inventory refused a return's stock issue (only answers to Purchasing documents).</summary>
public static class ReturnStockRefusedHandler
{
    public const string ConsumerName = "purchasing.stock-return-refused";

    public static Task Handle(StockReturnRefusedV1 refused, ReturnStockAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return string.Equals(refused.SourceModule, ReturnPosting.SourceModule, StringComparison.Ordinal)
            ? answers.RefusedAsync(refused, ConsumerName, cancellationToken)
            : Task.CompletedTask;
    }
}
