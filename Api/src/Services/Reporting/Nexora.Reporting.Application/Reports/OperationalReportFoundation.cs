using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Reporting.Application.Companies;

namespace Nexora.Reporting.Application.Reports;

// Phase 4 C12a operational reports (OperationalReports.md §2): the report gate of the operational projections, the answer metadata
// and the SQL port. Author: admin@nexroa.com · © 2026 NEXORA.

/// <summary>Company columns of the operational answer metadata, read inside the report snapshot.</summary>
public sealed record OperationalCompanyState(string OperationalStatus, DateTimeOffset? OperationalLastEventAt, string ReconciliationStatus, DateTimeOffset? LastReconciledAt);

/// <summary>
/// Metadata of every operational report answer: the fields of the ledger reports' <c>meta</c> (so the shared viewer shows them alike)
/// with <see cref="DataAsOf"/> = <see cref="OperationalDataAsOf"/> = the newest applied operational event (no Engine lag applies), plus
/// the operational status.
/// </summary>
public sealed record OperationalReportMeta(
    Guid CompanyId, DateTimeOffset GeneratedAt, DateTimeOffset? DataAsOf, DateTimeOffset? OperationalDataAsOf, string OperationalStatus, long PendingPostings,
    long LagSeconds, bool Stale, DateTimeOffset? EngineCheckedAt, string ReconciliationStatus, DateTimeOffset? LastReconciledAt, DeadLetterSummary? DeadLetters,
    bool ReferenceDataPending, bool BranchFiltered, IReadOnlyList<Guid> UnitIds, bool CostHidden = false);

/// <summary>
/// The operational report gate (OperationalReports.md §2, OP-R7): active company, operational status <c>Live</c> / <c>Rebuilding</c>
/// (otherwise the request starts the company's lazy operational load and answers 503 with <c>Retry-After</c>), branch scope, one
/// read-only snapshot. The ledger status does not matter: the operational projections are loaded on their own.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OperationalReportGate(
    ReportingCompanyGuard guard, IDataScope dataScope, IReportSessionFactory sessions, IOperationalReportReader reader, IReportReader reports, IUnitOfWork unitOfWork,
    IOptions<ReportingOptions> options, TimeProvider time)
{
    public IOperationalReportReader Reader => reader;

    public int Cap => options.Value.InteractiveMaxRows;

    public async Task<ReportContext> OpenAsync(IReadOnlyCollection<Guid>? unitIds, CancellationToken cancellationToken)
    {
        var (organization, company) = await guard.ActiveCompanyAsync(cancellationToken);
        if (!company.IsOperationalReady)
        {
            if (company.RequestOperationalLoad())
            {
                await unitOfWork.SaveChangesAsync(cancellationToken); // the run worker starts the load
            }

            throw new ReportNotReadyException();
        }

        var scope = ReportScope.Resolve(dataScope, company.OrganizationId, unitIds);
        var session = await sessions.BeginAsync(cancellationToken);
        return new ReportContext(company, organization, scope, session);
    }

    public async Task<OperationalReportMeta> MetaAsync(ReportContext report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        var state = await reader.CompanyStateAsync(report.CompanyId, cancellationToken);
        return new OperationalReportMeta(report.CompanyId, time.GetUtcNow(), state.OperationalLastEventAt, state.OperationalLastEventAt, state.OperationalStatus, 0, 0, false, null,
            state.ReconciliationStatus, state.LastReconciledAt, null, false, !report.Scope.CompanyWide, report.Scope.UnitIds);
    }

    /// <summary>Branch codes of the rows (display only).</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> UnitCodesAsync(IEnumerable<Guid> unitIds, CancellationToken cancellationToken)
    {
        var names = await reports.UnitNamesAsync(unitIds.Distinct().ToList(), cancellationToken);
        return names.ToDictionary(n => n.Key, n => n.Value.Code);
    }

    /// <summary>
    /// The item categories a report is limited to: the chosen subcategories, those of the chosen main categories, or – with both – the chosen
    /// ones that belong to them. Null = no filter; an empty list = nothing matches.
    /// </summary>
    public async Task<IReadOnlyCollection<Guid>?> CategoryFilterAsync(
        ReportContext report, IReadOnlyList<Guid>? mainCategoryIds, IReadOnlyList<Guid>? categoryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        var chosen = categoryIds is { Count: > 0 } ? categoryIds : null;
        if (mainCategoryIds is not { Count: > 0 })
        {
            return chosen;
        }

        var members = await reader.CategoriesOfMainAsync(report.CompanyId, mainCategoryIds, cancellationToken);
        return chosen is null ? members : [.. members.Intersect(chosen)];
    }

    /// <summary>413 above the interactive row cap.</summary>
    public void EnsureWithinCap(long rows)
    {
        if (rows > Cap)
        {
            throw new ReportTooLargeException(rows, Cap);
        }
    }
}

/// <summary>Filter of the sales register (document date range, types, customer, categories).</summary>
public sealed record SalesRegisterFilter(DateOnly From, DateOnly To, IReadOnlyCollection<string> Types, Guid? CustomerId, IReadOnlyCollection<Guid>? CategoryIds);

/// <summary>Filter of the purchase register.</summary>
public sealed record PurchaseRegisterFilter(DateOnly From, DateOnly To, IReadOnlyCollection<string> Types, Guid? PartyId, IReadOnlyCollection<string>? Kinds,
    IReadOnlyCollection<Guid>? CategoryIds);

/// <summary>Filter of the order book.</summary>
public sealed record OrderBookFilter(DateOnly AsOf, IReadOnlyCollection<string> Statuses, Guid? KarigarId, Guid? CustomerId, bool OverdueOnly,
    IReadOnlyCollection<Guid>? CategoryIds = null);

/// <summary>
/// SQL of the operational reports over the C12a projections. Every statement carries the branch scope (fail closed) and runs inside the
/// open report session; returns are signed negative by the SQL; totals cover the whole filtered set.
/// </summary>
public interface IOperationalReportReader
{
    Task<OperationalCompanyState> CompanyStateAsync(Guid companyId, CancellationToken cancellationToken);

    Task<(SalesRegisterTotalsDto Totals, IReadOnlyList<SalesRegisterDocumentDto> Rows)> SalesDocumentsAsync(
        Guid companyId, ReportScope scope, SalesRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken);

    Task<(SalesRegisterTotalsDto Totals, IReadOnlyList<SalesRegisterLineDto> Rows)> SalesLinesAsync(
        Guid companyId, ReportScope scope, SalesRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken);

    Task<(PurchaseRegisterTotalsDto Totals, IReadOnlyList<PurchaseRegisterDocumentDto> Rows)> PurchaseDocumentsAsync(
        Guid companyId, ReportScope scope, PurchaseRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken);

    Task<(PurchaseRegisterTotalsDto Totals, IReadOnlyList<PurchaseRegisterLineDto> Rows)> PurchaseLinesAsync(
        Guid companyId, ReportScope scope, PurchaseRegisterFilter filter, int offset, int limit, CancellationToken cancellationToken);

    /// <summary>Ids of the item categories below the main categories (current assignment).</summary>
    Task<IReadOnlyList<Guid>> CategoriesOfMainAsync(Guid companyId, IReadOnlyCollection<Guid> mainCategoryIds, CancellationToken cancellationToken);

    /// <summary>Lines of the filtered sales documents summed per item category.</summary>
    Task<IReadOnlyList<CategoryTotalRow>> SalesCategoryTotalsAsync(Guid companyId, ReportScope scope, SalesRegisterFilter filter, CancellationToken cancellationToken);

    /// <summary>Lines of the filtered bills and purchase returns summed per item category.</summary>
    Task<IReadOnlyList<CategoryTotalRow>> PurchaseCategoryTotalsAsync(Guid companyId, ReportScope scope, PurchaseRegisterFilter filter, CancellationToken cancellationToken);

    /// <summary>Lines of the filtered orders summed per item category (lines and estimated net weight).</summary>
    Task<IReadOnlyList<CategoryTotalRow>> OrderCategoryTotalsAsync(Guid companyId, ReportScope scope, OrderBookFilter filter, CancellationToken cancellationToken);

    /// <summary>GST rows of every section (<see cref="GstSections"/>) for the group key.</summary>
    Task<IReadOnlyList<GstSummaryRowDto>> GstAsync(Guid companyId, ReportScope scope, DateOnly from, DateOnly to, string groupBy, CancellationToken cancellationToken);

    /// <summary>Tax-region names of the company by state code.</summary>
    Task<IReadOnlyDictionary<string, string>> TaxRegionNamesAsync(Guid companyId, CancellationToken cancellationToken);

    Task<(OrderBookTotalsDto Totals, IReadOnlyList<OrderBookRowDto> Rows)> OrdersAsync(
        Guid companyId, ReportScope scope, OrderBookFilter filter, int offset, int limit, CancellationToken cancellationToken);

    /// <summary>Item categories that occur on the company's projected sales, purchase and order lines (form filter).</summary>
    Task<IReadOnlyList<ReportFormCategoryDto>> CategoriesAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>C12b: on-hand stock as of a date grouped by the chosen keys (unchosen keys null); value per lot / piece as Inventory values it.</summary>
    Task<IReadOnlyList<StockSummaryRowDto>> StockSummaryAsync(Guid companyId, ReportScope scope, StockSummaryFilter filter, CancellationToken cancellationToken);

    /// <summary>C12b: the selection's opening before <c>From</c>, the legs in the range (page, with running balances) and their count and sums.</summary>
    Task<StockLedgerSlice> StockLedgerAsync(Guid companyId, ReportScope scope, StockLedgerFilter filter, int offset, int limit, CancellationToken cancellationToken);

    /// <summary>C12b: karigar metal entries up to a date (or in a range) for the scope, oldest first.</summary>
    Task<IReadOnlyList<KarigarEntryRow>> KarigarEntriesAsync(
        Guid companyId, ReportScope scope, DateOnly? from, DateOnly to, Guid? partyId, IReadOnlyCollection<Guid>? metalIds, CancellationToken cancellationToken);

    /// <summary>C12b: party code and name of the projected parties (karigars).</summary>
    Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> PartiesAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    /// <summary>C12b: the projected board rates of a metal up to <paramref name="to"/> (company-level), oldest first.</summary>
    Task<IReadOnlyList<BoardRateRow>> BoardRatesAsync(Guid companyId, Guid metalId, DateOnly to, CancellationToken cancellationToken);

    /// <summary>C12b: the Inventory reference copies (metals, purities, categories, locations) of the company.</summary>
    Task<InventoryReferenceSet> InventoryReferenceAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>C12b: the parties with karigar metal entries (form list), by name.</summary>
    Task<IReadOnlyList<ReportFormPartyDto>> KarigarPartiesAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>C12b: signed sales totals per document date in the range (dashboard <c>sales</c> widget).</summary>
    Task<IReadOnlyList<SalesDayRow>> SalesByDayAsync(Guid companyId, ReportScope scope, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>A projected karigar metal entry (report rows and FIFO ageing).</summary>
public sealed record KarigarEntryRow(
    Guid EntryId, Guid UnitId, Guid PartyId, Guid MetalId, DateOnly EntryDate, string DocumentType, Guid DocumentId, string DocumentNumber, decimal DebitWeight,
    decimal CreditWeight, decimal OwedValueChange, DateTimeOffset CreatedAt);

/// <summary>A projected board rate.</summary>
public sealed record BoardRateRow(Guid RateId, Guid PurityId, string PurityCode, DateOnly RateDate, DateTimeOffset EffectiveAt, decimal RatePerGram, string Source, string? ApprovedBy);

/// <summary>Signed sales totals of one document date.</summary>
public sealed record SalesDayRow(DateOnly Date, long Invoices, long Returns, decimal Total, decimal Taxable, decimal NetWeight, decimal FineWeight);

public sealed record InventoryMetalDto(Guid Id, string Code, string Name, bool Active);

public sealed record InventoryPurityDto(Guid Id, Guid MetalId, string Code, string Name, decimal PurityPercent, bool IsBasis, int SortOrder, bool Active);

public sealed record InventoryCategoryDto(
    Guid Id, string Code, string Name, string Kind, bool Active, Guid? MainCategoryId, string? MainCategoryCode, string? MainCategoryName);

public sealed record InventoryLocationDto(Guid Id, Guid UnitId, string Code, string Name, string LocationType, Guid? PartyId, bool Active);

/// <summary>The Inventory reference copies of a company (report names and form lists).</summary>
public sealed record InventoryReferenceSet(
    IReadOnlyList<InventoryMetalDto> Metals, IReadOnlyList<InventoryPurityDto> Purities, IReadOnlyList<InventoryCategoryDto> Categories,
    IReadOnlyList<InventoryLocationDto> Locations);

/// <summary>An item category of the operational report forms (from the projected lines).</summary>
public sealed record ReportFormCategoryDto(Guid Id, string Code, string? Name, Guid? MainCategoryId, string? MainCategoryCode, string? MainCategoryName);
