using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Accounting;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Purchasing.Application.Returns;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;

namespace Nexora.Purchasing.Application.JobWork;

/// <summary>
/// The accounting events of job work (KarigarJobWork.md §1.6), published by Purchasing after Inventory's answer with Inventory's values (J14):
/// <c>JOBWORK_METAL_ISSUED</c> (<c>MetalIssued</c> / <c>MetalReturned</c> per item category) and <c>JOBWORK_METAL_RECEIVED</c>
/// (<c>PieceValue</c> Dr per piece category; <c>MetalConsumed</c> Cr per consumed-lot category; <c>MetalOwed</c>, <c>JobWorkCharges</c> Cr).
/// Amounts positive with 2 decimals, zero lines left out, Σ Dr = Σ Cr; no party control line.
/// </summary>
public static class JobWorkAccounting
{
    public static async Task PublishAsync(IBillRepository bills, IIntegrationEventPublisher publisher, KarigarMetalDocument document, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(bills);
        ArgumentNullException.ThrowIfNull(publisher);
        var accounting = Metal(document);
        bills.Add(PurchaseAccountingEvent.Published(accounting.EventId, document, at));
        await publisher.PublishAsync(accounting);
    }

    public static async Task PublishAsync(
        IBillRepository bills, IIntegrationEventPublisher publisher, JobReceipt receipt, IReadOnlyList<JobWorkConsumedValue> consumed, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(bills);
        ArgumentNullException.ThrowIfNull(publisher);
        var accounting = Receipt(receipt, consumed);
        bills.Add(PurchaseAccountingEvent.Published(accounting.EventId, receipt, at));
        await publisher.PublishAsync(accounting);
    }

    /// <summary><c>JOBWORK_METAL_ISSUED</c>: one line per item category at Inventory's value of the metal moved.</summary>
    public static JobWorkMetalAccountingPostedV1 Metal(KarigarMetalDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var component = document.IsIssue ? "MetalIssued" : "MetalReturned";
        var lines = new List<AccountingComponentLine>();
        foreach (var group in document.Lines.GroupBy(l => l.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Add(lines, component, group.Sum(l => l.StockValue ?? 0m), group.Key);
        }

        var kind = document.IsIssue ? "Metal issue" : "Metal return";
        var source = new AccountingSourceDocument(
            document.OrganizationUnitId, ReturnPosting.SourceModule, document.DocumentType, document.Id.ToString(), document.Number!, document.DocumentDate,
            Narration($"{kind} {document.Number} - {document.PartyName}{(document.JobOrderNumber is { } jo ? $" - {jo}" : string.Empty)}"), document.PartyId, null, null, null);
        return new JobWorkMetalAccountingPostedV1(source, lines) { OrganizationId = document.OrganizationId };
    }

    /// <summary>
    /// <c>JOBWORK_METAL_RECEIVED</c>: credits = consumed karigar metal per category + owed value + accrued charges; debits = the pieces'
    /// cost per category (a rounding difference of the per-category sums goes to the largest piece line, so the journal balances).
    /// </summary>
    public static JobWorkReceiptAccountingPostedV1 Receipt(JobReceipt receipt, IReadOnlyList<JobWorkConsumedValue> consumed)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(consumed);
        var credits = new List<AccountingComponentLine>();
        foreach (var group in consumed.GroupBy(c => c.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Add(credits, "MetalConsumed", group.Sum(c => c.CostValue), group.Key);
        }

        Add(credits, "MetalOwed", receipt.OwedValue, null);
        Add(credits, "JobWorkCharges", receipt.Charges, null);
        var debits = new List<AccountingComponentLine>();
        foreach (var group in receipt.Pieces.GroupBy(p => p.CategoryCode).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Add(debits, "PieceValue", group.Sum(p => p.CostValue ?? 0m), group.Key);
        }

        var difference = credits.Sum(l => l.Amount) - debits.Sum(l => l.Amount);
        if (difference != 0 && debits.Count > 0)
        {
            var largest = debits.OrderByDescending(l => l.Amount).First();
            debits[debits.IndexOf(largest)] = largest with { Amount = largest.Amount + difference };
        }

        var source = new AccountingSourceDocument(
            receipt.OrganizationUnitId, ReturnPosting.SourceModule, DocumentTypes.JobReceipt, receipt.Id.ToString(), receipt.Number!, receipt.ReceiptDate,
            Narration($"Job-work receipt {receipt.Number} - {receipt.PartyName} - {receipt.JobOrderNumber}"), receipt.PartyId, null, null, null);
        return new JobWorkReceiptAccountingPostedV1(source, [.. debits.Where(l => l.Amount > 0), .. credits]) { OrganizationId = receipt.OrganizationId };
    }

    private static string Narration(string text) => text.Length <= 300 ? text : text[..300];

    private static void Add(List<AccountingComponentLine> lines, string component, decimal amount, string? category)
    {
        var rounded = JobWorkMath.Money(amount);
        if (rounded > 0)
        {
            lines.Add(new AccountingComponentLine(component, rounded, category));
        }
    }
}

/// <summary>
/// Inventory's answers for posted job-work documents (KarigarJobWork.md §1.3–§1.4; inbox, idempotent, data scope off, row lock first):
/// recorded → stock Issued with Inventory's values and the accounting event published once (none for a value-free document); refused →
/// stock Failed with the reason (audited), no accounting. Answers for documents Purchasing does not know are ignored.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class JobWorkStockAnswers(
    IJobWorkRepository jobWork, IBillRepository bills, IIntegrationEventPublisher publisher, IAuditPublisher audit, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork,
    IDataScope dataScope, TimeProvider clock)
{
    public const string Actor = "system:inventory";

    public async Task RecordedAsync(JobWorkStockRecordedV1 recorded, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        if (await processedEvents.HasBeenProcessedAsync(recorded.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var scope = dataScope.IgnoreDataScope("Inventory stock answer for a job-work document (message consumer)");
        await using var transaction = await jobWork.BeginTransactionAsync(cancellationToken);
        var at = clock.GetUtcNow();
        if (recorded.SourceDocumentType == DocumentTypes.MetalSettlement)
        {
            await jobWork.LockSettlementAsync(recorded.SourceDocumentId, cancellationToken);
            if (await jobWork.GetSettlementAnyScopeAsync(recorded.SourceDocumentId, cancellationToken) is { } settlement)
            {
                var values = recorded.Lines.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.CostValue));
                if (settlement.StockRecorded(recorded.StockDocumentId, recorded.StockDocumentNumber, values) && settlement.AccountingStatus == BillAccountingStatuses.Pending)
                {
                    await MetalSettlementAccounting.PublishAsync(bills, publisher, settlement, at);
                }
            }
        }
        else if (recorded.SourceDocumentType == DocumentTypes.JobReceipt)
        {
            await jobWork.LockReceiptAsync(recorded.SourceDocumentId, cancellationToken);
            if (await jobWork.GetReceiptAnyScopeAsync(recorded.SourceDocumentId, cancellationToken) is { } receipt)
            {
                var values = recorded.Lines.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => (g.Sum(l => l.CostValue), g.First().PieceId, g.First().TagNumber));
                if (receipt.StockRecorded(recorded.StockDocumentId, recorded.StockDocumentNumber, values, recorded.Consumed.Sum(c => c.CostValue))
                    && receipt.AccountingStatus == BillAccountingStatuses.Pending)
                {
                    await JobWorkAccounting.PublishAsync(bills, publisher, receipt, recorded.Consumed, at);
                }
            }
        }
        else
        {
            await jobWork.LockMetalDocumentAsync(recorded.SourceDocumentId, cancellationToken);
            if (await jobWork.GetMetalDocumentAnyScopeAsync(recorded.SourceDocumentId, cancellationToken) is { } document)
            {
                var values = recorded.Lines.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => (g.Sum(l => l.CostValue), g.First().LotId, g.First().LotNumber));
                if (document.StockRecorded(recorded.StockDocumentId, recorded.StockDocumentNumber, values) && document.AccountingStatus == BillAccountingStatuses.Pending)
                {
                    await JobWorkAccounting.PublishAsync(bills, publisher, document, at);
                }
            }
        }

        processedEvents.MarkProcessed(recorded.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RefusedAsync(JobWorkStockRefusedV1 refused, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        if (await processedEvents.HasBeenProcessedAsync(refused.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(Actor);
        using var scope = dataScope.IgnoreDataScope("Inventory stock answer for a job-work document (message consumer)");
        await using var transaction = await jobWork.BeginTransactionAsync(cancellationToken);
        if (refused.SourceDocumentType == DocumentTypes.MetalSettlement)
        {
            await jobWork.LockSettlementAsync(refused.SourceDocumentId, cancellationToken);
            if (await jobWork.GetSettlementAnyScopeAsync(refused.SourceDocumentId, cancellationToken) is { } settlement
                && settlement.StockStatus == Domain.Returns.ReturnStockStatuses.Pending)
            {
                settlement.StockRefused(refused.ReasonCode, refused.Message);
                await audit.RecordAsync(MetalSettlementService.Entry("stock-refused", settlement) with { UserId = Actor, OrganizationId = settlement.OrganizationId },
                    cancellationToken);
            }
        }
        else if (refused.SourceDocumentType == DocumentTypes.JobReceipt)
        {
            await jobWork.LockReceiptAsync(refused.SourceDocumentId, cancellationToken);
            if (await jobWork.GetReceiptAnyScopeAsync(refused.SourceDocumentId, cancellationToken) is { } receipt && receipt.StockStatus == Domain.Returns.ReturnStockStatuses.Pending)
            {
                receipt.StockRefused(refused.ReasonCode, refused.Message);
                await audit.RecordAsync(JobReceiptService.Entry("stock-refused", receipt) with { UserId = Actor, OrganizationId = receipt.OrganizationId }, cancellationToken);
            }
        }
        else
        {
            await jobWork.LockMetalDocumentAsync(refused.SourceDocumentId, cancellationToken);
            if (await jobWork.GetMetalDocumentAnyScopeAsync(refused.SourceDocumentId, cancellationToken) is { } document
                && document.StockStatus == Domain.Returns.ReturnStockStatuses.Pending)
            {
                document.StockRefused(refused.ReasonCode, refused.Message);
                await audit.RecordAsync(MetalDocumentService.Entry("stock-refused", document) with { UserId = Actor, OrganizationId = document.OrganizationId },
                    cancellationToken);
            }
        }

        processedEvents.MarkProcessed(refused.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Inventory posted the stock of a job-work document (only answers to Purchasing documents).</summary>
public static class JobWorkStockRecordedHandler
{
    public const string ConsumerName = "purchasing.jobwork-stock-recorded";

    public static Task Handle(JobWorkStockRecordedV1 recorded, JobWorkStockAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        return string.Equals(recorded.SourceModule, ReturnPosting.SourceModule, StringComparison.Ordinal)
            ? answers.RecordedAsync(recorded, ConsumerName, cancellationToken)
            : Task.CompletedTask;
    }
}

/// <summary>Inventory refused the stock of a job-work document (only answers to Purchasing documents).</summary>
public static class JobWorkStockRefusedHandler
{
    public const string ConsumerName = "purchasing.jobwork-stock-refused";

    public static Task Handle(JobWorkStockRefusedV1 refused, JobWorkStockAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refused);
        return string.Equals(refused.SourceModule, ReturnPosting.SourceModule, StringComparison.Ordinal)
            ? answers.RefusedAsync(refused, ConsumerName, cancellationToken)
            : Task.CompletedTask;
    }
}
