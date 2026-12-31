using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// The stock issue of a posted sales invoice (SalesInvoices.md §3, Phase4_C9_Task_Plan.md M23/M24): one posted <c>Sale</c> document per
/// invoice (unique source) with an Out line per piece; every piece must still be reserved for the invoice (owner <c>sales.invoice</c>),
/// becomes <c>Sold</c> at its cost and its reservation is released as <c>Issued</c>. The document publishes the cost of sales
/// (<c>STOCK_ISSUED_FOR_SALE</c>) and answers <c>StockSaleRecordedV1</c> with the cost per invoice line. When a rule no longer holds
/// (reservation gone or taken, piece moved) nothing is created and <c>StockSaleRefusedV1</c> is answered. A repeated event for an invoice
/// already issued answers again and changes nothing. A dependency outage is thrown so the message is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class SaleIssues(
    StockPostingCore core, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock,
    ILogger<SaleIssues> logger)
{
    public const string SourceModule = "Sales";
    public const string Actor = "system:sales";
    public const string OwnerType = "sales.invoice";

    public async Task IssueAsync(SalesTaxInvoicePostedV1 posted, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (await processedEvents.HasBeenProcessedAsync(posted.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(Actor);
        using var scope = dataScope.IgnoreDataScope("Stock issue of a posted sales invoice (message consumer without a user)");
        if (await core.Stock.FindBySourceAsync(SourceModule, posted.InvoiceId, cancellationToken) is { } existing)
        {
            // One stock document per invoice: a repeated event (or a retry after it was issued) answers again and changes nothing else.
            if (existing.Status == StockDocumentStatuses.Posted)
            {
                await publisher.PublishAsync(Answer(existing));
            }

            processedEvents.MarkProcessed(posted.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        var lines = posted.Pieces.OrderBy(l => l.LineNo).ToList();
        if (lines.Count == 0 || posted.OrganizationId is not { } organizationId)
        {
            processedEvents.MarkProcessed(posted.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return;
        }

        try
        {
            var pieceIds = lines.Select(l => l.PieceId).Distinct().ToList();
            var reservations = await core.Stock.ActiveReservationsAsync(organizationId, pieceIds, cancellationToken);
            var foreign = lines.Where(l => reservations.FirstOrDefault(r => r.PieceId == l.PieceId) is not { } r || !r.IsOwnedBy(OwnerType, posted.InvoiceId)).ToList();
            if (foreign.Count > 0 || pieceIds.Count != lines.Count)
            {
                throw new DomainException(StockErrors.PieceUnavailable,
                    $"Piece(s) {string.Join(", ", foreign.Select(l => l.TagNumber).DefaultIfEmpty("repeated"))} are no longer reserved for invoice {posted.InvoiceNumber}.");
            }

            var stockLines = lines.Select(l => Out(l.PieceId)).ToList();
            var facts = new StockDocumentFacts(posted.InvoiceDate, null, $"COGS for {posted.InvoiceNumber}", null, null, null, null);
            var document = StockDocument.Draft(organizationId, posted.UnitId, StockDocumentTypes.Sale, facts, stockLines);
            document.SetSource(SourceModule, posted.InvoiceId, posted.InvoiceNumber, lines.Select(l => l.LineId).ToList());
            core.Stock.Add(document);
            await core.PostAsync(document, StockDocumentStatuses.Posted, Actor, "inventory.sale.posted", cancellationToken, async _ =>
            {
                // The pieces are Sold now; their reservations end as Issued (the piece keeps its new status).
                var pieces = (await core.Stock.GetPiecesAsync(organizationId, pieceIds, anyScope: true, cancellationToken)).ToDictionary(p => p.Id);
                var at = clock.GetUtcNow();
                foreach (var reservation in reservations)
                {
                    reservation.Release(pieces[reservation.PieceId], ReleaseReasons.Issued, at);
                }

                await publisher.PublishAsync(Answer(document));
                processedEvents.MarkProcessed(posted.EventId, consumer);
            });
        }
        catch (DomainException ex)
        {
            // The stock changed after Sales' posting check: nothing is created; Sales shows the reason and may retry.
            logger.LogWarning("Sales invoice {InvoiceId} could not be issued: {Code}.", posted.InvoiceId, ex.Code);
            core.Stock.ClearChanges();
            await publisher.PublishAsync(new StockSaleRefusedV1(SourceModule, posted.InvoiceId, ex.Code, ex.Message) { OrganizationId = organizationId });
            processedEvents.MarkProcessed(posted.EventId, consumer);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    private static StockLineFacts Out(Guid pieceId) =>
        new(LineDirections.Out, pieceId, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);

    private static StockSaleRecordedV1 Answer(StockDocument document) => new(
        SourceModule, document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef,
        document.Lines.Where(l => l.SourceLineId is not null).GroupBy(l => l.SourceLineId!.Value)
            .Select(g => new StockSaleLine(g.Key, StockMath.Money(g.Sum(l => l.CostValue ?? 0)))).ToList())
    {
        OrganizationId = document.OrganizationId,
    };
}

public static class SalesTaxInvoicePostedHandler
{
    public const string ConsumerName = "inventory.sales-invoice-posted";

    public static Task Handle(SalesTaxInvoicePostedV1 posted, SaleIssues issues, CancellationToken cancellationToken) =>
        issues.IssueAsync(posted, ConsumerName, cancellationToken);
}
