using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// The stock receipt of a posted supplier bill (SupplierBills.md §1.9, Phase4_C5_Task_Plan.md §2.5, Y17): one posted <c>Receipt</c>
/// per bill (unique source) with one metal lot (pool) per Metal line and one untagged jewellery lot (specific cost) per Jewellery
/// line, posted as <c>system:purchasing</c>. No accounting event (the bill's event carries the value). Answers
/// <c>StockReceiptRecordedV1</c>; a repeated bill event changes nothing and answers again. A rule that fails (e.g. the location was
/// deleted) is thrown: the message is retried and then dead-lettered, and the bill keeps <i>stock receipt pending</i>.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PurchaseReceipts(StockPostingCore core, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope)
{
    public const string SourceModule = "Purchasing";
    public const string Actor = "system:purchasing";

    public async Task ReceiveAsync(PurchaseBillPostedV1 bill, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bill);
        if (await processedEvents.HasBeenProcessedAsync(bill.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(Actor);
        using var scope = dataScope.IgnoreDataScope("Stock receipt of a posted supplier bill (message consumer without a user)");
        if (await core.Stock.FindBySourceAsync(SourceModule, bill.BillId, cancellationToken) is { } existing)
        {
            // One receipt per bill: a repeated event publishes the answer again and changes nothing else.
            if (existing.Status == StockDocumentStatuses.Posted)
            {
                var lots = await core.Stock.GetLotsAsync(existing.OrganizationId, existing.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).ToList(), true, cancellationToken);
                await publisher.PublishAsync(Answer(existing, lots.ToDictionary(l => l.Id, l => l.LotNo)));
            }

            processedEvents.MarkProcessed(bill.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        var lines = bill.Lines.OrderBy(l => l.LineNo).ToList();
        if (lines.Count == 0 || bill.OrganizationId is not { } organizationId)
        {
            processedEvents.MarkProcessed(bill.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        var facts = new StockDocumentFacts(bill.BillDate, null, $"Supplier bill {bill.Number}", null, null, null, null);
        var document = StockDocument.Draft(organizationId, bill.UnitId, StockDocumentTypes.Receipt, facts, lines.Select(l => new StockLineFacts(
            LineDirections.In, null, null, l.CategoryId, null, l.MetalId, l.PurityId, null, null, l.PurityPercent, l.GrossWeight, l.StoneWeight > 0 ? l.StoneWeight : null, null, null, null, null, null,
            l.Amount, bill.LocationId)).ToList());
        document.SetSource(SourceModule, bill.BillId, bill.Number, lines.Select(l => l.LineId).ToList());
        core.Stock.Add(document);
        await core.PostAsync(document, StockDocumentStatuses.Posted, Actor, "inventory.receipt.posted", cancellationToken, async run =>
        {
            await publisher.PublishAsync(Answer(document, run.Lines.Where(l => l.LotId is not null).ToDictionary(l => l.LotId!.Value, l => l.Code ?? string.Empty)));
            processedEvents.MarkProcessed(bill.EventId, consumer);
        });
    }

    private static StockReceiptRecordedV1 Answer(StockDocument document, IReadOnlyDictionary<Guid, string> lotNumbers) => new(
        SourceModule, document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef,
        document.Lines.Where(l => l.SourceLineId is not null && l.LotId is not null).OrderBy(l => l.LineNo)
            .Select(l => new StockReceiptLot(l.SourceLineId!.Value, l.LotId!.Value, lotNumbers.GetValueOrDefault(l.LotId!.Value) ?? string.Empty)).ToList())
    {
        OrganizationId = document.OrganizationId,
    };
}

public static class PurchaseBillPostedHandler
{
    public const string ConsumerName = "inventory.purchase-bill-posted";

    public static Task Handle(PurchaseBillPostedV1 bill, PurchaseReceipts receipts, CancellationToken cancellationToken) =>
        receipts.ReceiveAsync(bill, ConsumerName, cancellationToken);
}
