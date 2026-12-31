using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Application.Companies;

/// <summary>Reporting service settings (section <c>Reporting</c>).</summary>
public sealed class ReportingOptions
{
    public const string SectionName = "Reporting";

    /// <summary>gRPC address of User Administration (<c>OrganizationService</c>).</summary>
    public string? OrganizationServiceAddress { get; set; }

    /// <summary>gRPC address of Accounting Configuration (<c>AccountLookup</c>, <c>PeriodService</c>).</summary>
    public string? AccountingConfigAddress { get; set; }

    /// <summary>gRPC address of the Accounting Engine (<c>LedgerFeed</c>).</summary>
    public string? EngineAddress { get; set; }

    /// <summary>
    /// C11b: gRPC addresses of Sales, Purchasing and Inventory (<c>AccountingSourceLedger</c>, <c>JobWorkLedger</c>,
    /// <c>StockValuation</c>) for the operational reconciliation. Optional: when one is missing the service still starts and an
    /// operational reconciliation run fails as <c>dependency_unavailable</c> naming the service (OR-R5).
    /// </summary>
    public string? SalesAddress { get; set; }

    public string? PurchasingAddress { get; set; }

    public string? InventoryAddress { get; set; }

    /// <summary>Deadline of a gRPC call in seconds.</summary>
    public int CallTimeoutSeconds { get; set; } = 10;

    /// <summary>How often the sync worker looks for companies to load or refresh.</summary>
    public int SyncIntervalSeconds { get; set; } = 5;

    /// <summary>Wait after a failed load or sync before the next attempt.</summary>
    public int LoadRetrySeconds { get; set; } = 30;

    /// <summary>Page size of <c>LedgerFeed</c> reads (C2).</summary>
    public int FeedPageSize { get; set; } = 5000;

    /// <summary>How often the run worker looks for requested rebuilds and reconciliations (C2).</summary>
    public int RunPollSeconds { get; set; } = 2;

    /// <summary>Scheduled reconciliation of every live company (C2 D5).</summary>
    public int ReconciliationIntervalMinutes { get; set; } = 30;

    /// <summary>Differences are compared again after this wait; only persistent ones are drift (postings in flight are not).</summary>
    public int ReconciliationGraceSeconds { get; set; } = 60;

    /// <summary>Differences stored per run (the total count is always kept).</summary>
    public int ReconciliationMaxDifferences { get; set; } = 500;

    /// <summary>Rebuild and reconciliation history (with differences) older than this is deleted (Q5).</summary>
    public int RunRetentionDays { get; set; } = 90;

    /// <summary>Freshness probe interval (C2 D1): the Engine head of every live company.</summary>
    public int FreshnessProbeSeconds { get; set; } = 30;

    /// <summary>C3 (D4, D13): line reports with more rows than this answer 413 <c>report.too_large</c> (background export in C10).</summary>
    public int InteractiveMaxRows { get; set; } = 5000;

    /// <summary>
    /// Scheduled reconciliations started per worker pass (C3 follow-up): a backlog of due companies is worked off over
    /// several passes, and manual runs requested meanwhile are claimed at the start of the next pass.
    /// </summary>
    public int ScheduledReconciliationsPerPass { get; set; } = 1;

    /// <summary>
    /// C3 G2: standard statement layout files loaded at start-up, relative to the application folder (FinancialReports.md
    /// §1.1.2); an unchanged standard + kind + version is skipped, a new version is added.
    /// </summary>
    public IReadOnlyList<string> LayoutFiles { get; set; } = ["Layouts/ifrs.json", "Layouts/ind-as.json"];

    /// <summary>Test seams (Q4). Refused outside the Development environment at start-up.</summary>
    public ReportingTestingOptions Testing { get; set; } = new();
}

/// <summary>Development-only test seams (section <c>Reporting:Testing</c>, same pattern as the Sample harness flag).</summary>
public sealed class ReportingTestingOptions
{
    /// <summary>Pause between the shadow copy and the swap of a rebuild, so a test can post meanwhile (RB-02). 0 = off.</summary>
    public int RebuildPauseSeconds { get; set; }

    /// <summary>
    /// R-C4-a: longest time a test may hold a rebuild in that pause (`POST rebuild-runs/{id}/test-hold`, ended by
    /// `test-release`), so a forgotten hold cannot keep the company rebuilding. Used only while the pause is on.
    /// </summary>
    public int RebuildHoldSeconds { get; set; } = 300;

    /// <summary>
    /// C2 follow-up X13: pause of a live company's re-read after it has read the source and before it commits, while it
    /// holds the company row lock, so a test can change the chart / calendar meanwhile (RS-02). Loads are not paused. 0 = off.
    /// </summary>
    public int SyncPauseSeconds { get; set; }

    /// <summary>
    /// C12a (E-C12-11): pause of an operational run after its feeds were read and before it completes, so a test can observe the
    /// 503 of the operational reports while the company is <c>Loading</c> (OR-01) and the 409 of a second rebuild request while a
    /// rebuild is <c>Running</c> (OR-09). 0 = off.
    /// </summary>
    public int OperationalLoadPauseSeconds { get; set; }
}

/// <summary>C12a operational projections (section <c>Reporting:Operational</c>, OperationalReports.md §4.2).</summary>
public sealed class OperationalProjectionOptions
{
    public const string SectionName = "Reporting:Operational";

    /// <summary>Wait after a failed operational load (an owner did not answer) before the next attempt.</summary>
    public int LoadRetrySeconds { get; set; } = 30;

    /// <summary>An operational run still <c>Running</c> after this many minutes is failed by the run worker (nothing swept).</summary>
    public int MaxRebuildMinutes { get; set; } = 60;

    public bool IsValid() => LoadRetrySeconds is >= 1 and <= 3600 && MaxRebuildMinutes is >= 1 and <= 1440;

    public const string ValidationMessage = "Reporting:Operational: LoadRetrySeconds 1-3600, MaxRebuildMinutes 1-1440.";
}

/// <summary>Persistence of the reporting store (one repository: every table belongs to the same read model).</summary>
public interface IReportingStore
{
    Task<ReportingCompany?> GetCompanyAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>
    /// The company row (tracked). A company the store did not know yet is inserted first as <c>NotLoaded</c> with
    /// <c>INSERT … ON CONFLICT DO NOTHING</c>, committed at once – parallel requests and consumers never collide, and an
    /// empty <c>NotLoaded</c> row is harmless even if the caller's own transaction rolls back.
    /// </summary>
    Task<ReportingCompany> TrackCompanyAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportingCompany>> ListCompaniesAsync(CancellationToken cancellationToken);

    /// <summary>Companies that need a load or have a sync request due at <paramref name="now"/>.</summary>
    Task<IReadOnlyList<Guid>> ListCompaniesNeedingSyncAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Starts a transaction and locks the company row (<c>FOR UPDATE SKIP LOCKED</c>): null when another worker holds it.
    /// The caller commits with <see cref="IReportingTransaction.CommitAsync"/>.
    /// </summary>
    Task<(IReportingTransaction Transaction, ReportingCompany Company)?> TryLockCompanyAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>
    /// X13 Plan 2: starts a transaction for a reference event, registers the company if it is new and locks its row
    /// (<c>FOR UPDATE</c>, waiting) <b>before</b> any reference row is touched – the same lock order as the sync worker
    /// (company row, then reference rows), so the two can never deadlock. The company is tracked afterwards (fresh state).
    /// </summary>
    Task<ICompanyLockScope> LockCompanyForEventAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>
    /// X13 Plan 3: the tracked company a unit belongs to – the unit itself or its nearest ancestor (by parent id) that is a
    /// financial entity and has a reporting company row; null when unknown.
    /// </summary>
    Task<Guid?> FindCompanyOfUnitAsync(Guid unitId, CancellationToken cancellationToken);

    /// <summary>Stored units whose path starts with <paramref name="pathPrefix"/> (a company's subtree).</summary>
    Task<IReadOnlyList<ReportingOrganization>> ListOrganizationsUnderAsync(string pathPrefix, CancellationToken cancellationToken);

    Task<ReportingOrganization?> GetOrganizationAsync(Guid id, CancellationToken cancellationToken);

    void Add(ReportingOrganization organization);

    /// <summary>Inserts unless an event or a parallel request inserted it first; committed at once (outside the unit of work).</summary>
    Task InsertIfMissingAsync(ReportingOrganization organization, CancellationToken cancellationToken);

    Task<IReadOnlyList<StatementClassification>> ListClassificationsAsync(CancellationToken cancellationToken);

    void Add(StatementClassification classification);

    Task<ReportingAccountGroup?> GetGroupAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportingAccountGroup>> ListGroupsAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(ReportingAccountGroup group);

    Task<ReportingAccount?> GetAccountAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportingAccount>> ListAccountsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>How many of the given account ids the store knows (ledger consumer: unknown accounts trigger a chart sync).</summary>
    Task<int> CountKnownAccountsAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);

    void Add(ReportingAccount account);

    Task<ReportingYear?> GetYearAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportingYear>> ListYearsAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(ReportingYear year);

    Task<ReportingPeriod?> GetPeriodAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportingPeriod>> ListPeriodsAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(ReportingPeriod period);

    Task<ReportingParty?> GetPartyAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportingParty>> ListPartiesAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(ReportingParty party);

    /// <summary>Row counts of a company's reference projections (status screen).</summary>
    Task<ReferenceCounts> CountAsync(Guid organizationId, CancellationToken cancellationToken);
}

public sealed record ReferenceCounts(int Groups, int Accounts, int Years, int Periods, int Parties);

/// <summary>An open database transaction of the sync worker.</summary>
public interface IReportingTransaction : IAsyncDisposable
{
    /// <summary>Saves the tracked changes and commits.</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The transaction of a reference event that holds the company row lock (X13 Plan 2). The handler saves through the
/// outbox unit of work, which commits the open transaction; <see cref="CompleteAsync"/> commits only if it is still open.
/// Disposing without completing rolls back.
/// </summary>
public interface ICompanyLockScope : IAsyncDisposable
{
    Task CompleteAsync(CancellationToken cancellationToken);
}

/// <summary>An organisation unit from User Administration (gRPC <c>OrganizationService</c> with the caller's token).</summary>
public interface IOrganizationDirectory
{
    /// <returns>Null when the unit does not exist.</returns>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration could not answer.</exception>
    Task<OrganizationFacts?> FindAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>
/// X13 Plan 3: User Administration read with the Reporting <b>service</b> token (permission <c>admin.organization.view</c>) –
/// used by the sync worker (organisation re-sync) and the reconciliation only, never by message handlers.
/// </summary>
public interface IOrganizationSource
{
    /// <summary>The company unit and every unit below it, inactive units included.</summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">User Administration could not answer.</exception>
    Task<IReadOnlyList<OrganizationFacts>> GetSubtreeAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>A company's chart as Accounting Configuration answers it (<c>AccountLookup.GetChart</c>).</summary>
public sealed record ChartFacts(IReadOnlyList<GroupFacts> Groups, IReadOnlyList<AccountFacts> Accounts, IReadOnlyList<ClassificationFacts> Classifications);

public sealed record ClassificationFacts(string Code, string Name, string AccountTypeCode, int SortOrder);

/// <summary>A period as <c>PeriodService.ListPeriods</c> answers it (with its year's code).</summary>
public sealed record PeriodListing(PeriodFacts Period, string YearCode);

/// <summary>
/// The accounting services as the sync worker reads them (gRPC with the Reporting service token, P2B-Q17). Never called from
/// message handlers: they record sync requests on the company instead.
/// </summary>
public interface IAccountingSource
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The service could not answer.</exception>
    Task<ChartFacts> GetChartAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The service could not answer.</exception>
    Task<IReadOnlyList<PeriodListing>> ListPeriodsAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Engine could not answer.</exception>
    Task<IReadOnlyList<PartyFacts>> GetPartiesAsync(Guid organizationId, CancellationToken cancellationToken);

    // ---- Ledger feed (C2): rebuild / initial load, reconciliation, freshness probe. Background workers only.

    /// <summary>One page of posted GL rows after <paramref name="afterId"/> (id order); the journal class is decided on the way in.</summary>
    Task<FeedPage<Ledger.LedgerRow>> GetEntriesAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The Engine's canonical GL rows for the given ids (at most 5000 per call); ids the Engine does not hold for the company
    /// are left out. Used by the rebuild swap to verify live candidate rows (C2 remediation).
    /// </summary>
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Engine could not answer.</exception>
    Task<IReadOnlyList<Ledger.LedgerRow>> GetEntriesByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> glEntryIds, CancellationToken cancellationToken);

    Task<FeedPage<Ledger.OpenItemRow>> GetOpenItemsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>C5 (E-C5-1): the company's allocations, paged by id.</summary>
    Task<FeedPage<Ledger.AllocationRow>> GetAllocationsAsync(Guid organizationId, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>Engine balances per account, branch and period (all periods).</summary>
    Task<IReadOnlyList<EngineBalance>> GetBalancesAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Engine GL row count and newest posting time (D1).</summary>
    Task<EngineHead> GetHeadAsync(Guid organizationId, CancellationToken cancellationToken);
}

public sealed record FeedPage<T>(IReadOnlyList<T> Rows, Guid? LastId, bool HasMore);

public sealed record EngineBalance(Guid LedgerAccountId, Guid UnitId, Guid PeriodId, decimal DebitTotal, decimal CreditTotal);

public sealed record EngineHead(long EntryCount, DateTimeOffset? LastPostedAt);
