using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Contracts.IntegrationEvents.Reporting;
using Nexora.Inventory.Application.Reporting;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Rates;
using Nexora.Inventory.Domain.Stock;
using Nexora.Inventory.Infrastructure.Persistence;

namespace Nexora.Inventory.Infrastructure.Reporting;

/// <summary>
/// Phase 4 C12b (OperationalReports.md §1.1, E-C12-4): the Inventory reporting feed – stock movements (one record per stock document), active board
/// rates and the inventory reference (metals, purities, categories, locations), built by <see cref="InventoryReportingSnapshots"/> exactly as the live
/// events. Reads bypass the data-scope filter on purpose: the gRPC frame admits service clients only and every statement filters by the company.
/// </summary>
/// <remarks>Public: Wolverine cannot reference internal types.</remarks>
public sealed class InventoryReportingFeedReader(InventoryDbContext context, IStockRepository stock) : IReportingFeedReader
{
    /// <summary>Key of the movement-count total of <c>StockMovements</c> (the other keys are branch|location|category|purity).</summary>
    public const string MovementCountKey = "movements";

    public IReadOnlyCollection<string> Kinds { get; } =
    [
        ReportingFeedKinds.StockMovements, ReportingFeedKinds.BoardRates, ReportingFeedKinds.Metals, ReportingFeedKinds.Purities, ReportingFeedKinds.Categories,
        ReportingFeedKinds.Locations,
    ];

    public async Task<IReadOnlyList<FeedRecordRow>> ListAsync(Guid organizationId, string kind, Guid? afterId, int limit, CancellationToken cancellationToken)
    {
        var ids = await context.Database.SqlQueryRaw<Guid>(PageSql(kind),
            ReconciliationSql.Org(organizationId), ReconciliationSql.OptionalId("after", afterId), ReconciliationSql.Limit(limit)).ToListAsync(cancellationToken);
        return await RecordsAsync(organizationId, kind, ids, cancellationToken);
    }

    public async Task<IReadOnlyList<FeedRecordRow>> ListByIdsAsync(Guid organizationId, string kind, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var known = await context.Database.SqlQueryRaw<Guid>(ByIdsSql(kind),
            ReconciliationSql.Org(organizationId), ReconciliationSql.Ids(ids)).ToListAsync(cancellationToken);
        return await RecordsAsync(organizationId, kind, known, cancellationToken);
    }

    public async Task<IReadOnlyList<FeedTotalRow>> TotalsAsync(Guid organizationId, string kind, CancellationToken cancellationToken) => kind switch
    {
        ReportingFeedKinds.StockMovements => await StockTotalsAsync(organizationId, cancellationToken),
        ReportingFeedKinds.BoardRates => (await context.BoardRates.AsNoTracking().Where(r => r.OrganizationId == organizationId && r.Status == RateStatuses.Active)
                .GroupBy(r => r.PurityId).Select(g => new { g.Key, Count = g.LongCount(), Sum = g.Sum(r => r.RatePerGram) }).ToListAsync(cancellationToken))
            .OrderBy(r => r.Key).Select(r => new FeedTotalRow(r.Key.ToString(), r.Count, [r.Sum])).ToList(),
        _ => [new FeedTotalRow("all", await context.Database.SqlQueryRaw<long>(CountSql(kind), ReconciliationSql.Org(organizationId))
            .SingleAsync(cancellationToken), [])],
    };

    private static string PageSql(string kind) => "SELECT s.\"Value\" FROM (" + IdSql(kind) + ") s WHERE (@after IS NULL OR s.\"Value\" > @after) ORDER BY s.\"Value\" LIMIT @limit";

    private static string ByIdsSql(string kind) => "SELECT s.\"Value\" FROM (" + IdSql(kind) + ") s WHERE s.\"Value\" = ANY(@ids) ORDER BY s.\"Value\"";

    private static string CountSql(string kind) => "SELECT count(*) AS \"Value\" FROM (" + IdSql(kind) + ") s";

    // Record ids of a kind (column "Value"), every statement filtered by the company; paging compares uuids in PostgreSQL.
    private static string IdSql(string kind) => kind switch
    {
        ReportingFeedKinds.StockMovements => "SELECT DISTINCT document_id AS \"Value\" FROM inventory.stock_movements WHERE organization_id = @org",
        ReportingFeedKinds.BoardRates => "SELECT id AS \"Value\" FROM inventory.board_rates WHERE organization_id = @org AND status = 'Active'",
        ReportingFeedKinds.Metals => "SELECT id AS \"Value\" FROM inventory.metals WHERE organization_id = @org",
        ReportingFeedKinds.Purities => "SELECT id AS \"Value\" FROM inventory.purities WHERE organization_id = @org",
        ReportingFeedKinds.Categories => "SELECT id AS \"Value\" FROM inventory.item_categories WHERE organization_id = @org",
        ReportingFeedKinds.Locations => "SELECT id AS \"Value\" FROM inventory.locations WHERE organization_id = @org",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown Inventory feed kind."),
    };

    private async Task<IReadOnlyList<FeedRecordRow>> RecordsAsync(Guid organizationId, string kind, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var records = kind switch
        {
            ReportingFeedKinds.StockMovements => await MovementRecordsAsync(organizationId, ids, cancellationToken),
            ReportingFeedKinds.BoardRates => await RateRecordsAsync(organizationId, ids, cancellationToken),
            ReportingFeedKinds.Metals => (await context.Metals.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(cancellationToken))
                .ToDictionary(m => m.Id, m => ReportingFeedJson.Write(InventoryReportingSnapshots.ForMetal(m))),
            ReportingFeedKinds.Purities => (await context.Purities.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => ReportingFeedJson.Write(InventoryReportingSnapshots.ForPurity(p))),
            ReportingFeedKinds.Categories => await CategoryRecordsAsync(organizationId, ids, cancellationToken),
            _ => (await context.Locations.IgnoreDataScope().AsNoTracking().Where(l => ids.Contains(l.Id)).ToListAsync(cancellationToken))
                .ToDictionary(l => l.Id, l => ReportingFeedJson.Write(InventoryReportingSnapshots.ForLocation(l))),
        };
        return ids.Where(records.ContainsKey).Select(id => new FeedRecordRow(id, records[id])).ToList();
    }

    private async Task<Dictionary<Guid, string>> CategoryRecordsAsync(Guid organizationId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var mains = await context.MainCategories.AsNoTracking().Where(m => m.OrganizationId == organizationId).ToDictionaryAsync(m => m.Id, cancellationToken);
        var categories = await context.Categories.AsNoTracking().Where(c => c.OrganizationId == organizationId && ids.Contains(c.Id)).ToListAsync(cancellationToken);
        return categories.ToDictionary(c => c.Id, c => ReportingFeedJson.Write(
            InventoryReportingSnapshots.ForCategory(c, c.MainCategoryId is { } main ? mains.GetValueOrDefault(main) : null)));
    }

    private async Task<Dictionary<Guid, string>> MovementRecordsAsync(Guid organizationId, IReadOnlyList<Guid> documentIds, CancellationToken cancellationToken)
    {
        var movements = await context.StockMovements.IgnoreDataScope().AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && documentIds.Contains(m.DocumentId)).ToListAsync(cancellationToken);
        var units = await context.StockDocuments.IgnoreDataScope().AsNoTracking().Where(d => d.OrganizationId == organizationId && documentIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.OrganizationUnitId, cancellationToken);
        var (pieces, lots) = InventoryReportingSnapshots.Items(movements);
        var facts = await stock.ItemFactsAsync(organizationId, pieces, lots, cancellationToken);
        return movements.GroupBy(m => m.DocumentId).ToDictionary(g => g.Key, g =>
        {
            var first = g.OrderBy(m => m.OccurredAt).First();
            return ReportingFeedJson.Write(InventoryReportingSnapshots.ForMovements(
                organizationId, g.Key, first.DocumentType, first.DocumentNumber, units.GetValueOrDefault(g.Key, first.OrganizationUnitId), first.BusinessDate, g, facts));
        });
    }

    private async Task<Dictionary<Guid, string>> RateRecordsAsync(Guid organizationId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var rates = await context.BoardRates.AsNoTracking().Where(r => r.OrganizationId == organizationId && ids.Contains(r.Id)).ToListAsync(cancellationToken);
        var purityIds = rates.Select(r => r.PurityId).Distinct().ToList();
        var codes = await context.Purities.AsNoTracking().Where(p => purityIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, cancellationToken);
        return rates.ToDictionary(r => r.Id, r => ReportingFeedJson.Write(InventoryReportingSnapshots.ForRate(r, codes.GetValueOrDefault(r.PurityId, string.Empty))));
    }

    /// <summary>
    /// On-hand stock per branch, location, category and purity exactly as Inventory's <i>Stock → Summary</i> (pieces not gone, open lots; Average
    /// lots valued at their metal pool's average per fine gram, 2 decimals per lot) – count = pieces, values gross, net, fine, value – plus the
    /// movement count (key <see cref="MovementCountKey"/>).
    /// </summary>
    private async Task<IReadOnlyList<FeedTotalRow>> StockTotalsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var pieces = await context.StockPieces.IgnoreDataScope().AsNoTracking()
            .Where(p => p.OrganizationId == organizationId && !PieceStatuses.Gone.Contains(p.Status))
            .GroupBy(p => new { p.OrganizationUnitId, p.LocationId, p.CategoryId, p.PurityId })
            .Select(g => new StockKeyRow(g.Key.OrganizationUnitId, g.Key.LocationId, g.Key.CategoryId, g.Key.PurityId, g.Count(), g.Sum(p => p.GrossWeight), g.Sum(p => p.NetWeight),
                g.Sum(p => p.FineWeight), g.Sum(p => p.CostTotal)))
            .ToListAsync(cancellationToken);
        var lots = await context.StockLots.IgnoreDataScope().AsNoTracking().Where(l => l.OrganizationId == organizationId && l.Status == LotStatuses.Open)
            .Select(l => new { l.OrganizationUnitId, l.LocationId, l.CategoryId, l.PurityId, l.MetalId, l.Valuation, l.OpenGrossWeight, l.OpenFineWeight, l.OpenCost })
            .ToListAsync(cancellationToken);
        var pools = (await stock.PoolsAsync(organizationId, cancellationToken)).ToDictionary(p => p.MetalId);
        var rows = pieces.ToList();
        rows.AddRange(lots.GroupBy(l => new { l.OrganizationUnitId, l.LocationId, l.CategoryId, l.PurityId }).Select(g => new StockKeyRow(
            g.Key.OrganizationUnitId, g.Key.LocationId, g.Key.CategoryId, g.Key.PurityId, 0, g.Sum(l => l.OpenGrossWeight), g.Sum(l => l.OpenGrossWeight), g.Sum(l => l.OpenFineWeight),
            g.Sum(l => l.Valuation == LotValuations.Specific
                ? l.OpenCost
                : pools.GetValueOrDefault(l.MetalId) is { FineWeight: > 0 } pool ? StockMath.Money(pool.Value / pool.FineWeight * l.OpenFineWeight) : 0m))));
        var totals = rows.GroupBy(r => $"{r.UnitId}|{r.LocationId}|{r.CategoryId}|{r.PurityId}", StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new FeedTotalRow(g.Key, g.Sum(r => r.Pieces), [g.Sum(r => r.Gross), g.Sum(r => r.Net), g.Sum(r => r.Fine), g.Sum(r => r.Value)])).ToList();
        totals.Add(new FeedTotalRow(MovementCountKey, await context.StockMovements.IgnoreDataScope().LongCountAsync(m => m.OrganizationId == organizationId, cancellationToken), []));
        return totals;
    }

    private sealed record StockKeyRow(Guid UnitId, Guid LocationId, Guid CategoryId, Guid PurityId, int Pieces, decimal Gross, decimal Net, decimal Fine, decimal Value);
}
