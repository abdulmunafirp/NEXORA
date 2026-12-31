using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>The financial year of a date (Accounting Configuration <c>PeriodService</c>; W6).</summary>
public sealed record FinancialYearFacts(Guid YearId, string YearCode, DateOnly? StartDate, DateOnly? EndDate);

/// <summary><c>PeriodService.GetPeriodForDate</c> with the service token.</summary>
public interface IFinancialYears
{
    /// <returns>The year, or null when no financial year covers the date.</returns>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<FinancialYearFacts?> ForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken);
}

/// <summary>Stock settings of a company (StockManagement.md §1.13).</summary>
public sealed record StockSettings(IReadOnlyDictionary<string, string> DocumentFormats, string TagFormat, string LotFormat, int ReservationMinutes, decimal MeltGainToleranceGrams);

/// <summary>Stock settings through the Configuration service; usable in requests and message consumers (service token).</summary>
public interface IStockSettings
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The settings could not be read.</exception>
    Task<StockSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>The fine weight and value of a company's metal pool (Average lots).</summary>
public sealed record PoolState(Guid MetalId, decimal FineWeight, decimal Value);

public sealed record PieceSearch(
    Guid OrganizationId, Guid? UnitId, Guid? LocationId, Guid? CategoryId, Guid? PurityId, string? Status, Guid? DesignId, bool? HasHuid, string? Text, int PageNumber, int PageSize);

public sealed record LotSearch(Guid OrganizationId, Guid? UnitId, Guid? LocationId, Guid? CategoryId, Guid? PurityId, string? Status, string? Text, int PageNumber, int PageSize);

public sealed record DocumentSearch(Guid OrganizationId, string DocumentType, string? Status, Guid? UnitId, bool IncomingOnly, int PageNumber, int PageSize);

/// <summary>Stock at one location per category and purity (Σ movements to − Σ movements from).</summary>
public sealed record StockSummaryRow(Guid UnitId, Guid LocationId, Guid CategoryId, Guid PurityId, int Pieces, decimal GrossWeight, decimal NetWeight, decimal FineWeight, decimal Value);

/// <summary>
/// C12b (E-C12-4): what the Reporting stock ledger needs of a moved piece or lot – its category, purity and metal, the tag or lot number and
/// the valuation (<c>Specific</c> for pieces).
/// </summary>
public sealed record StockItemFact(Guid CategoryId, Guid PurityId, Guid MetalId, string Code, string Valuation);

/// <summary>Stock documents, pieces, lots, the ledger, reservations, sequences and pools (data scope applies unless <c>anyScope</c>).</summary>
public interface IStockRepository
{
    /// <summary>
    /// C12b: facts of the given pieces and lots of the company, keyed by piece / lot id – tracked rows first (pieces and lots created in the
    /// current transaction), the rest from the database (data scope off; the caller is a posting or the service-only feed).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, StockItemFact>> ItemFactsAsync(
        Guid organizationId, IReadOnlyCollection<Guid> pieceIds, IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken);

    void Add(StockDocument document);

    Task<StockDocument?> GetDocumentAsync(Guid organizationId, Guid id, bool anyScope, CancellationToken cancellationToken);

    Task<StockDocument?> FindBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>The document generated from another module's posted document (one per source), any scope.</summary>
    Task<StockDocument?> FindBySourceAsync(string module, Guid sourceDocumentId, CancellationToken cancellationToken);

    Task<PagedResult<StockDocument>> SearchDocumentsAsync(DocumentSearch search, IReadOnlyCollection<Guid>? targetUnits, CancellationToken cancellationToken);

    Task<bool> OpenCountExistsAsync(Guid locationId, Guid? exceptId, CancellationToken cancellationToken);

    void Add(StockPiece piece);

    Task<IReadOnlyList<StockPiece>> GetPiecesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, bool anyScope, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockPiece>> GetPiecesByTagAsync(Guid organizationId, IReadOnlyCollection<string> tags, bool anyScope, CancellationToken cancellationToken);

    Task<bool> HuidExistsAsync(Guid organizationId, string huid, Guid? exceptPieceId, CancellationToken cancellationToken);

    Task<PagedResult<StockPiece>> SearchPiecesAsync(PieceSearch search, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockPiece>> PiecesAtLocationAsync(Guid locationId, CancellationToken cancellationToken);

    void Add(StockLot lot);

    Task<IReadOnlyList<StockLot>> GetLotsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, bool anyScope, CancellationToken cancellationToken);

    /// <summary>Pieces holding any of the HUIDs (C7: the HUID check of a job-work receipt).</summary>
    Task<IReadOnlyList<StockPiece>> GetPiecesByHuidAsync(Guid organizationId, IReadOnlyCollection<string> huids, bool anyScope, CancellationToken cancellationToken);

    /// <summary>
    /// The open lots at the karigar's locations of a branch for a metal, oldest first (C7, J13); <paramref name="lockRows"/> takes them
    /// <c>FOR UPDATE</c> inside the posting transaction.
    /// </summary>
    Task<IReadOnlyList<StockLot>> KarigarLotsAsync(Guid organizationId, Guid unitId, Guid partyId, Guid metalId, bool lockRows, CancellationToken cancellationToken);

    Task<PagedResult<StockLot>> SearchLotsAsync(LotSearch search, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockLot>> OpenLotsAsync(Guid organizationId, Guid? locationId, Guid? metalId, Guid? categoryId, bool anyScope, CancellationToken cancellationToken);

    void Add(StockMovement movement);

    Task<IReadOnlyList<StockMovement>> HistoryAsync(Guid organizationId, Guid? pieceId, Guid? lotId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockMovement>> DocumentMovementsAsync(Guid documentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockSummaryRow>> SummaryAsync(Guid organizationId, Guid? unitId, Guid? locationId, CancellationToken cancellationToken);

    void Add(StockReservation reservation);

    Task<IReadOnlyList<StockReservation>> ActiveReservationsAsync(Guid organizationId, IReadOnlyCollection<Guid> pieceIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockReservation>> OwnerReservationsAsync(Guid organizationId, string ownerType, Guid ownerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockReservation>> ExpiredReservationsAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>Pieces and lots on lines of submitted adjustments and melts (held until the Workflow answers), except one document.</summary>
    Task<(IReadOnlySet<Guid> Pieces, IReadOnlySet<Guid> Lots)> HeldAsync(Guid organizationId, Guid? exceptDocumentId, CancellationToken cancellationToken);

    void Add(StockAccountingEvent accountingEvent);

    Task<StockAccountingEvent?> GetAccountingEventAsync(Guid eventId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockAccountingEvent>> DocumentAccountingEventsAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>Next gapless document number value (row lock inside the posting transaction; D11).</summary>
    Task<long> NextDocumentValueAsync(Guid organizationId, string documentType, Guid scopeUnitId, Guid yearId, CancellationToken cancellationToken);

    /// <summary>Next tag / lot number value of a branch (row lock inside the posting transaction).</summary>
    Task<long> NextCodeValueAsync(Guid organizationId, Guid unitId, string kind, CancellationToken cancellationToken);

    /// <summary>The metal pool locked FOR UPDATE until the transaction ends (created empty on first use).</summary>
    Task<PoolState> LockPoolAsync(Guid organizationId, Guid metalId, CancellationToken cancellationToken);

    Task SavePoolAsync(Guid organizationId, PoolState pool, CancellationToken cancellationToken);

    Task<IReadOnlyList<PoolState>> PoolsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Master usage (StockManagement.md §1.14).</summary>
    Task<bool> PurityHasStockAsync(Guid purityId, CancellationToken cancellationToken);

    Task<bool> CategoryHasStockAsync(Guid categoryId, CancellationToken cancellationToken);

    Task<bool> LocationHoldsStockAsync(Guid locationId, CancellationToken cancellationToken);

    Task<IInventoryTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    Task FlushAsync(CancellationToken cancellationToken);

    /// <summary>Undoes unsaved changes of loaded pieces and lots (after a preview or valuation run).</summary>
    void DiscardItemChanges();

    /// <summary>Forgets every tracked change (a failed posting before its rejection is recorded).</summary>
    void ClearChanges();

    void ExpectVersion(object entity, uint rowVersion);
}

/// <summary>Kinds of <c>stock_code_sequences</c>.</summary>
public static class StockCodeKinds
{
    public const string Tag = "Tag";
    public const string Lot = "Lot";
}

/// <summary>A permission check that does not throw (optional parts of an answer: cost and value need <c>inventory.cost.view</c>).</summary>
public interface IPermissionProbe
{
    Task<bool> HasAsync(string permission, CancellationToken cancellationToken);
}
