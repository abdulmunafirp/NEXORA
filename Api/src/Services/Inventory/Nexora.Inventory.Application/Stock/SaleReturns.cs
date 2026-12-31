using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// The stock side of a posted sales return / credit note (SalesReturnsAndReceipts.md §5.3, Phase4_C10_Task_Plan.md N21 / N32): one posted
/// <c>SaleReturn</c> document per return (unique source) with an In line per piece; every piece must be on the <c>Sale</c> document of the
/// return's invoice and still <c>Sold</c>; it becomes <c>InStock</c> in its last location at the cost of its sale issue. The document publishes the
/// cost-of-sales reversal (<c>STOCK_RETURNED_FROM_SALE</c>) and answers <c>StockSaleReturnRecordedV1</c> with the cost per return line. When a rule
/// does not hold (piece not sold on that invoice, sold again, moved) nothing is created and <c>StockSaleReturnRefusedV1</c> is answered. A repeated
/// event for a return already taken back answers again and changes nothing. A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SaleReturns(
    StockPostingCore core, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, ILogger<SaleReturns> logger)
{
    public const string SourceModule = "Sales";
    public const string Actor = "system:sales";

    public async Task ReturnAsync(SalesReturnPostedV1 posted, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (await processedEvents.HasBeenProcessedAsync(posted.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(Actor);
        using var scope = dataScope.IgnoreDataScope("Stock return of a posted sales return (message consumer without a user)");
        if (await core.Stock.FindBySourceAsync(SourceModule, posted.ReturnId, cancellationToken) is { } existing)
        {
            // One stock document per return: a repeated event (or a retry after it was taken back) answers again and changes nothing else.
            if (existing.Status == StockDocumentStatuses.Posted)
            {
                await publisher.PublishAsync(Answer(existing));
            }

            await DoneAsync(posted, consumer, cancellationToken);
            return;
        }

        var lines = posted.Pieces.OrderBy(l => l.LineNo).ToList();
        if (lines.Count == 0 || posted.OrganizationId is not { } organizationId)
        {
            await DoneAsync(posted, consumer, cancellationToken);
            return;
        }

        try
        {
            await EnsureSoldOnInvoiceAsync(posted, lines, cancellationToken);
            var facts = new StockDocumentFacts(posted.ReturnDate, null, $"COGS reversal for {posted.CreditNoteNumber}", null, null, null, null);
            var document = StockDocument.Draft(organizationId, posted.UnitId, StockDocumentTypes.SaleReturn, facts, lines.Select(l => In(l.PieceId)).ToList());
            document.SetSource(SourceModule, posted.ReturnId, posted.CreditNoteNumber, lines.Select(l => l.LineId).ToList());
            core.Stock.Add(document);
            await core.PostAsync(document, StockDocumentStatuses.Posted, Actor, "inventory.sale-return.posted", cancellationToken, async _ =>
            {
                await publisher.PublishAsync(Answer(document));
                processedEvents.MarkProcessed(posted.EventId, consumer);
            });
        }
        catch (DomainException ex)
        {
            // The pieces changed after Sales' check (sold again, moved): nothing is created; Sales shows the reason and may retry.
            logger.LogWarning("Sales return {ReturnId} could not be taken back into stock: {Code}.", posted.ReturnId, ex.Code);
            core.Stock.ClearChanges();
            await publisher.PublishAsync(new StockSaleReturnRefusedV1(SourceModule, posted.ReturnId, ex.Code, ex.Message) { OrganizationId = organizationId });
            await DoneAsync(posted, consumer, cancellationToken);
        }
    }

    /// <summary>Every piece must be on the posted <c>Sale</c> document of the return's invoice (a piece is returned only to the invoice it was sold on).</summary>
    private async Task EnsureSoldOnInvoiceAsync(SalesReturnPostedV1 posted, IReadOnlyList<SalesReturnPieceLine> lines, CancellationToken cancellationToken)
    {
        var sale = await core.Stock.FindBySourceAsync(SourceModule, posted.InvoiceId, cancellationToken);
        var sold = sale is { Status: StockDocumentStatuses.Posted, DocumentType: StockDocumentTypes.Sale }
            ? sale.Lines.Where(l => l.PieceId is not null).Select(l => l.PieceId!.Value).ToHashSet()
            : [];
        var foreign = lines.Where(l => !sold.Contains(l.PieceId)).ToList();
        if (foreign.Count > 0 || lines.Select(l => l.PieceId).Distinct().Count() != lines.Count)
        {
            throw new DomainException(StockErrors.PieceNotSold,
                $"Piece(s) {string.Join(", ", foreign.Select(l => l.TagNumber).DefaultIfEmpty("repeated"))} were not sold on invoice {posted.InvoiceNumber}.");
        }
    }

    private async Task DoneAsync(SalesReturnPostedV1 posted, string consumer, CancellationToken cancellationToken)
    {
        processedEvents.MarkProcessed(posted.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static StockLineFacts In(Guid pieceId) =>
        new(LineDirections.In, pieceId, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    private static StockSaleReturnRecordedV1 Answer(StockDocument document) => new(
        SourceModule, document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef,
        document.Lines.Where(l => l.SourceLineId is not null).GroupBy(l => l.SourceLineId!.Value)
            .Select(g => new StockSaleReturnLine(g.Key, StockMath.Money(g.Sum(l => l.CostValue ?? 0)))).ToList())
    {
        OrganizationId = document.OrganizationId,
    };
}

public static class SalesReturnPostedHandler
{
    public const string ConsumerName = "inventory.sales-return-posted";

    public static Task Handle(SalesReturnPostedV1 posted, SaleReturns returns, CancellationToken cancellationToken) =>
        returns.ReturnAsync(posted, ConsumerName, cancellationToken);
}
