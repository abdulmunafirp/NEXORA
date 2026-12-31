using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Rates;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Reporting;

/// <summary>
/// Phase 4 C12b (OperationalReports.md §1.1, §1.4, E-C12-4): the records Inventory serves to the Reporting projections – one builder used for the
/// live events (published in the posting transaction) and for the <c>ReportingFeed</c> RPC, so a load and the events always agree.
/// </summary>
public static class InventoryReportingSnapshots
{
    /// <summary>
    /// The movements of one stock document as <see cref="StockMovementRecordedV1"/>: category, purity, metal, tag / lot number and valuation of
    /// the moved piece or lot (<paramref name="facts"/>); a movement whose item is unknown keeps the line's category and purity
    /// (<paramref name="lineItems"/>, publishers only).
    /// </summary>
    public static StockMovementRecordedV1 ForMovements(
        Guid organizationId, Guid documentId, string documentType, string documentNumber, Guid unitId, DateOnly businessDate, IEnumerable<StockMovement> movements,
        IReadOnlyDictionary<Guid, StockItemFact> facts, IReadOnlyDictionary<int, (Guid CategoryId, Guid PurityId)>? lineItems = null)
    {
        ArgumentNullException.ThrowIfNull(movements);
        ArgumentNullException.ThrowIfNull(facts);
        var lines = movements.OrderBy(m => m.OccurredAt).ThenBy(m => m.LineNo).ThenBy(m => m.Id).Select(m => Line(m, facts, lineItems)).ToList();
        return new StockMovementRecordedV1(documentId, documentType, documentNumber, unitId, businessDate, lines) { OrganizationId = organizationId };
    }

    /// <summary>The item ids moved by the movements (for <see cref="IStockRepository.ItemFactsAsync"/>).</summary>
    public static (IReadOnlyCollection<Guid> Pieces, IReadOnlyCollection<Guid> Lots) Items(IEnumerable<StockMovement> movements)
    {
        var list = movements.ToList();
        return (list.Where(m => m.PieceId is not null).Select(m => m.PieceId!.Value).Distinct().ToList(),
            list.Where(m => m.LotId is not null).Select(m => m.LotId!.Value).Distinct().ToList());
    }

    /// <summary>An active board rate as <see cref="BoardRateChangedV1"/> (with its approver).</summary>
    public static BoardRateChangedV1 ForRate(BoardRate rate, string purityCode)
    {
        ArgumentNullException.ThrowIfNull(rate);
        return new BoardRateChangedV1(rate.Id, rate.MetalId, rate.PurityId, purityCode, rate.RatePerGram, rate.RateDate, rate.EffectiveAt, rate.Source, rate.ApprovedBy)
        {
            OrganizationId = rate.OrganizationId,
        };
    }

    public static InventoryMetalRecordV1 ForMetal(Metal m) => new(m.Id, m.Code, m.Name, m.Active);

    public static InventoryPurityRecordV1 ForPurity(Purity p) => new(p.Id, p.MetalId, p.Code, p.Name, p.PurityPercent, p.IsRateBasis, p.SortOrder, p.Active);

    /// <summary>An item category with its main category (null = not grouped).</summary>
    public static InventoryCategoryRecordV1 ForCategory(ItemCategory c, MainCategory? main) =>
        new(c.Id, c.Code, c.Name, c.Kind, c.HsnCode, c.Active, main?.Id, main?.Code, main?.Name, main?.SortOrder);

    public static InventoryLocationRecordV1 ForLocation(Location l) => new(l.Id, l.OrganizationUnitId, l.Code, l.Name, l.Type, l.PartyId, l.Active);

    private static StockMovementLine Line(StockMovement m, IReadOnlyDictionary<Guid, StockItemFact> facts, IReadOnlyDictionary<int, (Guid CategoryId, Guid PurityId)>? lineItems)
    {
        var item = m.PieceId ?? m.LotId;
        var fact = item is { } id ? facts.GetValueOrDefault(id) : null;
        var fallback = lineItems?.GetValueOrDefault(m.LineNo) ?? default;
        return new StockMovementLine(
            m.LineNo, m.MovementType, m.PieceId, m.LotId, fact?.CategoryId ?? fallback.CategoryId, fact?.PurityId ?? fallback.PurityId, m.FromLocationId, m.ToLocationId,
            m.Pieces, m.GrossWeight, m.NetWeight, m.FineWeight, m.CostValue, m.Id, fact?.MetalId, m.PieceId is null ? null : fact?.Code,
            m.LotId is null ? null : fact?.Code, fact?.Valuation, m.OrganizationUnitId, m.OccurredAt);
    }
}
