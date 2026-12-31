using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>
/// The stock issue of a posted gold balance return (OldGoldExchange.md §3.2, C14b, E-C14-1 part 2): one posted <c>CustomerMetalIssue</c> per
/// return (unique source <c>Sales</c>, movement <c>CustomerMetalIssue</c>) whose Out lines give lot weight of the return's metal out of the
/// company, valued as every issue (pool average or cost share), posted as <c>system:sales</c>. No accounting event (Sales'
/// <c>OLD_GOLD_BALANCE_RETURNED</c> carries the value answered). Answers <c>OldGoldReturnStockRecordedV1</c> with the cost per return line; when
/// a lot no longer qualifies (closed, too light, held, other metal or location) nothing is created and <c>OldGoldReturnStockRefusedV1</c> is
/// answered (Sales offers <i>Retry stock</i>). A repeated event answers again and changes nothing. A dependency outage is thrown so the message
/// is retried.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class CustomerMetalIssues(
    StockPostingCore core, IIntegrationEventPublisher publisher, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, IDataScope dataScope,
    ILogger<CustomerMetalIssues> logger)
{
    public async Task IssueAsync(OldGoldReturnIssuedV1 issued, string consumer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(issued);
        if (await processedEvents.HasBeenProcessedAsync(issued.EventId, consumer, cancellationToken))
        {
            return;
        }

        using var system = SystemActor.Enter(OldGoldReceipts.Actor);
        using var scope = dataScope.IgnoreDataScope("Stock issue of a posted old-gold balance return (message consumer without a user)");
        if (await core.Stock.FindBySourceAsync(OldGoldReceipts.SourceModule, issued.ReturnId, cancellationToken) is { } existing)
        {
            // One issue per return: a repeated event (or a retry after it was issued) answers again from the stored line costs.
            if (existing.Status == StockDocumentStatuses.Posted)
            {
                await publisher.PublishAsync(Answer(existing, existing.Lines.ToDictionary(l => l.LineNo, l => l.CostValue ?? 0m)));
            }

            await DoneAsync(issued, consumer, cancellationToken);
            return;
        }

        var lines = issued.Lines.OrderBy(l => l.LineNo).ToList();
        if (lines.Count == 0 || issued.OrganizationId is not { } organizationId)
        {
            await DoneAsync(issued, consumer, cancellationToken);
            return;
        }

        try
        {
            var facts = new StockDocumentFacts(issued.ReturnDate, null, $"Old gold balance returned {issued.Number}", null, null, null, null);
            var document = StockDocument.Draft(organizationId, issued.UnitId, StockDocumentTypes.CustomerMetalIssue, facts, lines.Select(l => new StockLineFacts(
                LineDirections.Out, null, l.LotId, null, null, null, null, null, null, null, l.GrossWeight, null, null, null, null, null, null, null, null)).ToList());
            document.SetSource(OldGoldReceipts.SourceModule, issued.ReturnId, issued.Number, lines.Select(l => l.LineId).ToList());
            core.Stock.Add(document);
            var context = new KarigarContext(Guid.Empty, issued.MetalId, null, 0m, new Dictionary<int, decimal>());
            await core.PostAsync(document, StockDocumentStatuses.Posted, OldGoldReceipts.Actor, "inventory.customer-metal-issue.posted", cancellationToken, async run =>
            {
                await publisher.PublishAsync(Answer(document, run.Lines.ToDictionary(p => p.LineNo, p => p.Value)));
                processedEvents.MarkProcessed(issued.EventId, consumer);
            }, context);
        }
        catch (DomainException ex)
        {
            // The lots changed after Sales' check (issued elsewhere, closed, held): nothing is created; Sales shows the reason and may retry.
            logger.LogWarning("Old-gold balance return {ReturnId} could not be issued from stock: {Code}.", issued.ReturnId, ex.Code);
            core.Stock.ClearChanges();
            await publisher.PublishAsync(new OldGoldReturnStockRefusedV1(issued.ReturnId, ex.Code, ex.Message) { OrganizationId = organizationId });
            await DoneAsync(issued, consumer, cancellationToken);
        }
    }

    private async Task DoneAsync(OldGoldReturnIssuedV1 issued, string consumer, CancellationToken cancellationToken)
    {
        processedEvents.MarkProcessed(issued.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static OldGoldReturnStockRecordedV1 Answer(StockDocument document, IReadOnlyDictionary<int, decimal> values) => new(
        document.SourceDocumentId!.Value, document.Id, document.Number ?? document.DraftRef,
        document.Lines.Where(l => l.SourceLineId is not null).OrderBy(l => l.LineNo)
            .Select(l => new StockSaleLine(l.SourceLineId!.Value, StockMath.Money(values.GetValueOrDefault(l.LineNo)))).ToList())
    {
        OrganizationId = document.OrganizationId,
    };
}

public static class OldGoldReturnIssuedHandler
{
    public const string ConsumerName = "inventory.old-gold-return-issued";

    public static Task Handle(OldGoldReturnIssuedV1 issued, CustomerMetalIssues issues, CancellationToken cancellationToken) =>
        issues.IssueAsync(issued, ConsumerName, cancellationToken);
}
