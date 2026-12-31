using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Documents;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Purchasing.Domain.Bills;

namespace Nexora.Purchasing.Application.Bills;

/// <summary>
/// Answers of other services that update a posted bill without a user (inbox, idempotent; data scope off): Inventory's stock
/// receipt (§1.9) and the Document service's attachment count (§1.6).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class BillAnswers(IBillRepository bills, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope)
{
    public async Task ApplyAsync(Guid eventId, string consumer, Guid billId, string reason, Action<PurchaseBill> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await processedEvents.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        // The stock receipt and the Engine's answer of a bill arrive at the same time: the row lock makes the second wait instead of
        // failing with a concurrency conflict (which is not retried).
        using var scope = dataScope.IgnoreDataScope(reason);
        await using var transaction = await bills.BeginTransactionAsync(cancellationToken);
        await bills.LockAsync(billId, cancellationToken);
        if (await bills.GetAnyScopeAsync(billId, cancellationToken) is { } bill)
        {
            apply(bill);
        }

        processedEvents.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>Inventory received the bill's stock lines: stock status Received, the receipt number and a lot per line.</summary>
public static class BillStockReceiptRecordedHandler
{
    public const string ConsumerName = "purchasing.stock-receipt-recorded";
    public const string SourceModule = "Purchasing";

    public static Task Handle(StockReceiptRecordedV1 recorded, BillAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        if (!string.Equals(recorded.SourceModule, SourceModule, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        var lots = recorded.Lots.GroupBy(l => l.SourceLineId).ToDictionary(g => g.Key, g => (g.First().LotId, g.First().LotNumber));
        return answers.ApplyAsync(recorded.EventId, ConsumerName, recorded.SourceDocumentId, "Inventory stock receipt answer for a supplier bill (message consumer)",
            bill => bill.StockReceived(recorded.StockDocumentId, recorded.StockDocumentNumber, lots), cancellationToken);
    }
}

/// <summary>An attachment was added to a bill (owner type <c>purchasing.bill</c>).</summary>
public static class BillDocumentAttachedHandler
{
    public const string ConsumerName = "purchasing.document-attached";

    public static Task Handle(DocumentAttachedV1 attached, BillAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attached);
        return attached.OwnerType != PurchasingAttachmentOwners.Bill
            ? Task.CompletedTask
            : answers.ApplyAsync(attached.EventId, ConsumerName, attached.OwnerId, "Document service attachment count of a supplier bill (message consumer)",
                bill => bill.AttachmentAdded(), cancellationToken);
    }
}

/// <summary>An attachment was removed from a bill (never below zero).</summary>
public static class BillDocumentRemovedHandler
{
    public const string ConsumerName = "purchasing.document-removed";

    public static Task Handle(DocumentRemovedV1 removed, BillAnswers answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(removed);
        return removed.OwnerType != PurchasingAttachmentOwners.Bill
            ? Task.CompletedTask
            : answers.ApplyAsync(removed.EventId, ConsumerName, removed.OwnerId, "Document service attachment count of a supplier bill (message consumer)",
                bill => bill.AttachmentRemoved(), cancellationToken);
    }
}
