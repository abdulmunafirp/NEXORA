using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// The stock receipt of a posted old-gold receipt (OldGoldExchange.md §1.3, C14a, E-C14-1): one posted <c>OldGoldReceipt</c> per old-gold
/// receipt (unique source <c>Sales</c>, movement <c>OldGoldReceipt</c>) with one metal lot (pool) per line at the line's value and tested purity, posted as <c>system:sales</c>. No
/// accounting event (Sales' <c>OLD_GOLD_RECEIVED</c> carries the value, as a supplier bill's does). Answers <c>OldGoldStockRecordedV1</c> with the
/// lots; when a rule no longer holds (category inactive, location of another branch or not receivable) nothing is created and
/// <c>OldGoldStockRefusedV1</c> is answered (Sales offers <i>Retry stock</i>). A repeated event answers again and changes nothing. A dependency
/// outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OldGoldReceipts(
    StockPostingCore core, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, ILogger<OldGoldReceipts> logger)
{
    public const string SourceModule = "Sales";
    public const string Actor = "system:sales";

    public async Task ReceiveAsync(OldGoldReceivedV1 received, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (await processedEvents.HasBeenProcessedAsync(received.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(Actor);
        using var scope = dataScope.IgnoreDataScope("Stock receipt of a posted old-gold receipt (message consumer without a user)");
        if (await core.Stock.FindBySourceAsync(SourceModule, received.ReceiptId, cancellationToken) is { } existing)
        {
            // One receipt per old-gold receipt: a repeated event (or a retry after it was received) answers again and changes nothing else.
            if (existing.Status == StockDocumentStatuses.Posted)
            {
                var lots = await core.Stock.GetLotsAsync(existing.OrganizationId, existing.Lines.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).ToList(), true, cancellationToken);
                await publisher.PublishAsync(Answer(existing, lots.ToDictionary(l => l.Id, l => l.LotNo)));
            }

            await DoneAsync(received, consumer, cancellationToken);
            return;
        }

        var lines = received.Lines.OrderBy(l => l.LineNo).ToList();
        if (lines.Count == 0 || received.OrganizationId is not { } organizationId)
        {
            await DoneAsync(received, consumer, cancellationToken);
            return;
        }

        try
        {
            var facts = new StockDocumentFacts(received.ReceiptDate, null, $"Old gold {received.Number}", null, null, null, null);
            var document = StockDocument.Draft(organizationId, received.UnitId, StockDocumentTypes.OldGoldReceipt, facts, lines.Select(l => new StockLineFacts(
                LineDirections.In, null, null, l.CategoryId, null, l.MetalId, l.PurityId, null, null, l.PurityPercent, l.NetWeight, null, null, null, null, null, null, l.Cost,
                received.LocationId)).ToList());
            document.SetSource(SourceModule, received.ReceiptId, received.Number, lines.Select(l => l.LineId).ToList());
            core.Stock.Add(document);
            await core.PostAsync(document, StockDocumentStatuses.Posted, Actor, "inventory.old-gold-receipt.posted", cancellationToken, async run =>
            {
                await publisher.PublishAsync(Answer(document, run.Lines.Where(l => l.LotId is not null).ToDictionary(l => l.LotId!.Value, l => l.Code ?? string.Empty)));
                processedEvents.MarkProcessed(received.EventId, consumer);
            });
        }
        catch (DomainException ex)
        {
            // The masters changed after Sales' check (category inactive, location moved): nothing is created; Sales shows the reason and may retry.
            logger.LogWarning("Old-gold receipt {ReceiptId} could not be received into stock: {Code}.", received.ReceiptId, ex.Code);
            core.Stock.ClearChanges();
            await publisher.PublishAsync(new OldGoldStockRefusedV1(received.ReceiptId, ex.Code, ex.Message) { OrganizationId = organizationId });
            await DoneAsync(received, consumer, cancellationToken);
        }
    }

    private async Task DoneAsync(OldGoldReceivedV1 received, string consumer, CancellationToken cancellationToken)
    {
        processedEvents.MarkProcessed(received.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static OldGoldStockRecordedV1 Answer(StockDocument document, IReadOnlyDictionary<Guid, string> lotNumbers) => new(
        document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef,
        document.Lines.Where(l => l.SourceLineId is not null && l.LotId is not null).OrderBy(l => l.LineNo)
            .Select(l => new StockReceiptLot(l.SourceLineId!.Value, l.LotId!.Value, lotNumbers.GetValueOrDefault(l.LotId!.Value) ?? string.Empty)).ToList())
    {
        OrganizationId = document.OrganizationId,
    };
}

public static class OldGoldReceivedHandler
{
    public const string ConsumerName = "inventory.old-gold-received";

    public static Task Handle(OldGoldReceivedV1 received, OldGoldReceipts receipts, CancellationToken cancellationToken) =>
        receipts.ReceiveAsync(received, ConsumerName, cancellationToken);
}
