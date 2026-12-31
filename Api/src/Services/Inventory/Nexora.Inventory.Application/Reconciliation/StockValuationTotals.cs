namespace Nexora.Inventory.Application.Reconciliation;

/// <summary>Phase 4 C11b (E-C11-6): value held at cost in one location type and item category (pieces, or open specific lots).</summary>
/// <remarks>Property names match the SQL column aliases of the reader.</remarks>
public sealed class HeldValueRow
{
    public string LocationType { get; init; } = string.Empty;
    public string CategoryCode { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public decimal Value { get; init; }
    public int Items { get; init; }
}

/// <summary>An open average lot with its fine weight (valued from its metal's company-wide pool).</summary>
public sealed class AverageLotRow
{
    public Guid LotId { get; init; }
    public Guid MetalId { get; init; }
    public string LocationType { get; init; } = string.Empty;
    public string CategoryCode { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public decimal OpenFineWeight { get; init; }
}

/// <summary>A metal's company-wide cost pool.</summary>
public sealed class MetalPoolRow
{
    public Guid MetalId { get; init; }
    public decimal FineWeight { get; init; }
    public decimal Value { get; init; }
}

/// <summary>Read-only stock value facts of a company for the Reporting reconciliation (check S); totals only, no piece cost leaves.</summary>
public interface IStockValuationReader
{
    /// <summary>Pieces still held (not sold, melted, written off or returned to the supplier) at cost, per location type and category.</summary>
    Task<IReadOnlyList<HeldValueRow>> PiecesAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Open specific lots at their open cost, per location type and category.</summary>
    Task<IReadOnlyList<HeldValueRow>> SpecificLotsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AverageLotRow>> AverageLotsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<MetalPoolRow>> PoolsAsync(Guid organizationId, CancellationToken cancellationToken);
}

public sealed record StockValueSplit(string Key, string Name, decimal Value);

public sealed record StockValuationResult(decimal Total, IReadOnlyList<StockValueSplit> ByLocationType, IReadOnlyList<StockValueSplit> ByCategory, int Pieces, int Lots);

/// <summary>
/// Phase 4 C11b (E-C11-6, OperationalAccountingEvents.md §4.3): the company's current stock value – pieces at cost, specific lots
/// at open cost, average lots at their metal pool's value allocated by fine weight (the last lot of a metal taking the
/// remainder, so the splits add up to Σ pools exactly; StockManagement.md §1.3, P4-Q5).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockValuationTotals(IStockValuationReader reader)
{
    /// <summary>Decimal places of an allocated pool share (the scale of the cost columns).</summary>
    public const int Scale = 4;

    public async Task<StockValuationResult> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var held = (await reader.PiecesAsync(organizationId, cancellationToken)).ToList();
        var pieces = held.Sum(r => r.Items);
        var specific = await reader.SpecificLotsAsync(organizationId, cancellationToken);
        var lots = await reader.AverageLotsAsync(organizationId, cancellationToken);
        var pools = (await reader.PoolsAsync(organizationId, cancellationToken)).ToDictionary(p => p.MetalId);
        held.AddRange(specific);
        held.AddRange(Allocate(lots, pools));
        var total = held.Sum(r => r.Value) + pools.Values.Where(p => lots.All(l => l.MetalId != p.MetalId)).Sum(p => p.Value);
        return new StockValuationResult(total,
            Split(held, r => (r.LocationType, r.LocationType)),
            Split(held, r => (r.CategoryCode, r.CategoryName)),
            pieces, specific.Sum(r => r.Items) + lots.Count);
    }

    /// <summary>Each metal's pool value over its open average lots by fine weight; the last lot (by id) takes the remainder.</summary>
    private static IEnumerable<HeldValueRow> Allocate(IReadOnlyList<AverageLotRow> lots, IReadOnlyDictionary<Guid, MetalPoolRow> pools)
    {
        foreach (var metal in lots.GroupBy(l => l.MetalId))
        {
            var pool = pools.GetValueOrDefault(metal.Key);
            var ordered = metal.OrderBy(l => l.LotId).ToList();
            var weight = ordered.Sum(l => l.OpenFineWeight);
            var left = pool?.Value ?? 0m;
            for (var i = 0; i < ordered.Count; i++)
            {
                var lot = ordered[i];
                var share = i == ordered.Count - 1 || weight == 0m ? left : Math.Round((pool?.Value ?? 0m) * lot.OpenFineWeight / weight, Scale, MidpointRounding.AwayFromZero);
                left -= share;
                yield return new HeldValueRow { LocationType = lot.LocationType, CategoryCode = lot.CategoryCode, CategoryName = lot.CategoryName, Value = share, Items = 1 };
            }
        }
    }

    private static List<StockValueSplit> Split(IEnumerable<HeldValueRow> rows, Func<HeldValueRow, (string Key, string Name)> by) =>
        rows.GroupBy(by).Select(g => new StockValueSplit(g.Key.Key, g.Key.Name, g.Sum(r => r.Value))).OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
}
