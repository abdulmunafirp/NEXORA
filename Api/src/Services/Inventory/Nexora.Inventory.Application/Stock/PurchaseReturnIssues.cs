using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// The stock issue of a posted purchase return (SupplierBills.md §2.4, Phase4_C6_Task_Plan.md Z12): one posted <c>PurchaseReturn</c>
/// document per return (unique source) with an Out line per lot weight or piece, valued as every issue (metal: pool average;
/// jewellery: specific cost share; pieces: their cost); pieces become <c>ReturnedToSupplier</c>. Posted as <c>system:purchasing</c>,
/// no accounting event (the debit note carries the value). Answers <c>StockReturnRecordedV1</c> with the value per return line; when a
/// rule no longer holds (lot short, piece sold or moved) nothing is created and <c>StockReturnRefusedV1</c> is answered. A repeated
/// event for a return already issued answers again and changes nothing. A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class PurchaseReturnIssues(
    StockPostingCore core, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope,
    ILogger<PurchaseReturnIssues> logger)
{
    public async Task IssueAsync(PurchaseReturnPostedV1 posted, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (await processedEvents.HasBeenProcessedAsync(posted.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(PurchaseReceipts.Actor);
        using var scope = dataScope.IgnoreDataScope("Stock issue of a posted purchase return (message consumer without a user)");
        if (await core.Stock.FindBySourceAsync(PurchaseReceipts.SourceModule, posted.ReturnId, cancellationToken) is { } existing)
        {
            // One stock document per return: a repeated event (or a retry after it was issued) answers again and changes nothing else.
            if (existing.Status == StockDocumentStatuses.Posted)
            {
                await publisher.PublishAsync(Answer(existing));
            }

            processedEvents.MarkProcessed(posted.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        var lines = posted.Lines.OrderBy(l => l.LineNo).ToList();
        if (lines.Count == 0 || posted.OrganizationId is not { } organizationId)
        {
            processedEvents.MarkProcessed(posted.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        var stockLines = new List<StockLineFacts>();
        var sourceLines = new List<Guid>();
        foreach (var line in lines)
        {
            if (line.LotId is { } lotId)
            {
                stockLines.Add(Out(null, lotId, line.LotWeight));
                sourceLines.Add(line.LineId);
            }

            foreach (var pieceId in line.PieceIds)
            {
                stockLines.Add(Out(pieceId, null, null));
                sourceLines.Add(line.LineId);
            }
        }

        try
        {
            var facts = new StockDocumentFacts(posted.ReturnDate, null, $"Purchase return {posted.Number} against {posted.BillNumber}", null, null, null, null);
            var document = StockDocument.Draft(organizationId, posted.UnitId, StockDocumentTypes.PurchaseReturn, facts, stockLines);
            document.SetSource(PurchaseReceipts.SourceModule, posted.ReturnId, posted.Number, sourceLines);
            core.Stock.Add(document);
            await core.PostAsync(document, StockDocumentStatuses.Posted, PurchaseReceipts.Actor, "inventory.purchase-return.posted", cancellationToken, async _ =>
            {
                await publisher.PublishAsync(Answer(document));
                processedEvents.MarkProcessed(posted.EventId, consumer);
            });
        }
        catch (DomainException ex)
        {
            // The stock changed after Purchasing's posting check: nothing is created; Purchasing shows the reason and may retry.
            logger.LogWarning("Purchase return {ReturnId} could not be issued: {Code}.", posted.ReturnId, ex.Code);
            core.Stock.ClearChanges();
            await publisher.PublishAsync(new StockReturnRefusedV1(PurchaseReceipts.SourceModule, posted.ReturnId, ex.Code, ex.Message) { OrganizationId = organizationId });
            processedEvents.MarkProcessed(posted.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    private static StockLineFacts Out(Guid? pieceId, Guid? lotId, decimal? weight) =>
        new(LineDirections.Out, pieceId, lotId, null, null, null, null, null, null, null, weight, null, null, null, null, null, null, null, null);

    private static StockReturnRecordedV1 Answer(StockDocument document) => new(
        PurchaseReceipts.SourceModule, document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef,
        document.Lines.Where(l => l.SourceLineId is not null).GroupBy(l => l.SourceLineId!.Value)
            .Select(g => new StockReturnValue(g.Key, StockMath.Money(g.Sum(l => l.CostValue ?? 0)))).ToList())
    {
        OrganizationId = document.OrganizationId,
    };
}

public static class PurchaseReturnPostedHandler
{
    public const string ConsumerName = "inventory.purchase-return-posted";

    public static Task Handle(PurchaseReturnPostedV1 posted, PurchaseReturnIssues issues, CancellationToken cancellationToken) =>
        issues.IssueAsync(posted, ConsumerName, cancellationToken);
}
