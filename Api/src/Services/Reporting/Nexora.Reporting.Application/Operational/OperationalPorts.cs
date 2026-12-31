using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Application.Operational;

/// <summary>
/// <c>Reporting:OperationalReconciliation</c> (OperationalAccountingEvents.md §3.4), validated at start-up. The component lists
/// name mapping slots as <c>EVENT_CODE:Component:Side</c>; their fixed accounts are the stock, metal payable and accrual accounts (O15).
/// </summary>
public sealed class OperationalReconciliationOptions
{
    public const string SectionName = "Reporting:OperationalReconciliation";

    /// <summary>Scheduled runs: minutes between two runs of a company; 0 = scheduled runs off.</summary>
    public int IntervalMinutes { get; set; } = 1440;

    /// <summary>Scheduled runs started per worker pass (the longest-unreconciled companies first).</summary>
    public int CompaniesPerPass { get; set; } = 1;

    /// <summary>Document-date window of a scheduled run's check D (the last N days, today included).</summary>
    public int LookbackDays { get; set; } = 35;

    /// <summary>Source events younger than this are in flight, not drift (OR-R3).</summary>
    public int PendingAgeSeconds { get; set; } = 900;

    /// <summary>Wait between the two passes; only differences present in both count (OR-R3).</summary>
    public int GraceSeconds { get; set; } = 60;

    /// <summary>Differences stored per run; a run that finds more records that it was cut short (OR-R6).</summary>
    public int MaxDifferences { get; set; } = 500;

    /// <summary>Runs older than this are deleted with their differences by the retention pass.</summary>
    public int RunRetentionDays { get; set; } = 90;

    public string[] StockComponents { get; set; } = [];

    public string[] MetalPayableComponents { get; set; } = [];

    public string[] AccrualComponents { get; set; } = [];

    /// <summary>C14b check C: the slots of the customers' old gold payable (an account mapped to none of them reads as 0).</summary>
    public string[] CustomerMetalPayableComponents { get; set; } = [];

    /// <summary>
    /// G3-C14b item 1: the old-gold stock slots (receipt into stock, gold return out of stock). Their accounts join the stock accounts of check S
    /// when mapped; they are not required for the run (no <c>accounts_missing</c>) – an unmapped one is reported by check C instead.
    /// </summary>
    public string[] OldGoldStockComponents { get; set; } = [];

    public bool IsValid() =>
        IntervalMinutes is >= 0 and <= 10080 && CompaniesPerPass is >= 1 and <= 100 && LookbackDays is >= 1 and <= 366 && PendingAgeSeconds is >= 0 and <= 86400
        && GraceSeconds is >= 0 and <= 3600 && MaxDifferences is >= 1 and <= 10000 && RunRetentionDays is >= 1 and <= 3650
        && StockComponents.Length > 0 && MetalPayableComponents.Length > 0 && AccrualComponents.Length > 0 && CustomerMetalPayableComponents.Length > 0
        && OldGoldStockComponents.Length > 0
        && StockComponents.Concat(MetalPayableComponents).Concat(AccrualComponents).Concat(CustomerMetalPayableComponents).Concat(OldGoldStockComponents)
            .All(s => OperationalSlot.TryParse(s, out _));

    public const string ValidationMessage =
        "Reporting:OperationalReconciliation: IntervalMinutes 0-10080, CompaniesPerPass 1-100, LookbackDays 1-366, PendingAgeSeconds 0-86400, GraceSeconds 0-3600, "
        + "MaxDifferences 1-10000, RunRetentionDays 1-3650; StockComponents, MetalPayableComponents, AccrualComponents, CustomerMetalPayableComponents and OldGoldStockComponents each list at least one "
        + "EVENT_CODE:Component:Dr|Cr.";
}

/// <summary>A mapping slot of the configuration (event, component, side).</summary>
public sealed record OperationalSlot(string EventCode, string Component, string Side)
{
    public static bool TryParse(string? text, out OperationalSlot slot)
    {
        slot = new OperationalSlot(string.Empty, string.Empty, string.Empty);
        var parts = (text ?? string.Empty).Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length != 3 || parts[0].Length == 0 || parts[1].Length == 0 || parts[2] is not ("Dr" or "Cr"))
        {
            return false;
        }

        slot = new OperationalSlot(parts[0], parts[1], parts[2]);
        return true;
    }

    public static IReadOnlyList<OperationalSlot> ParseAll(IEnumerable<string> texts) =>
        texts.Select(t => TryParse(t, out var s) ? s : throw new InvalidOperationException($"Invalid mapping slot '{t}'.")).Distinct().ToList();

    public override string ToString() => $"{EventCode} {Component} {Side}";
}

/// <summary>The operational services whose source events the run reads (Engine source modules).</summary>
public static class SourceModules
{
    public const string Sales = "Sales";
    public const string Purchasing = "Purchasing";
    public const string Inventory = "Inventory";

    public static IReadOnlyList<string> All { get; } = [Sales, Purchasing, Inventory];

    /// <summary>Modules whose documents have stock legs (Inventory documents are the stock legs).</summary>
    public static IReadOnlyList<string> WithStockLegs { get; } = [Sales, Purchasing];
}

public sealed record SourceEventFact(
    Guid EventId, string EventCode, string DocumentType, string? DocumentId, string? DocumentNumber, DateOnly? DocumentDate, string Status, Guid? JournalId, string? JournalNumber,
    string? ReasonCode, string? Message, DateTimeOffset? PublishedAt);

public sealed record DocumentWithoutEventFact(string DocumentType, string DocumentId, string? DocumentNumber, DateOnly? DocumentDate, string AccountingStatus);

public sealed record SourceEventSet(IReadOnlyList<SourceEventFact> Events, IReadOnlyList<DocumentWithoutEventFact> WithoutEvent);

public sealed record StockLegFact(string DocumentType, string DocumentId, string? DocumentNumber, DateOnly? DocumentDate, string StockStatus, string? Message, DateTimeOffset? PostedAt);

public sealed record EngineEventFact(
    Guid SourceEventId, string EventCode, string SourceModule, string DocumentType, string DocumentId, DateOnly? DocumentDate, string Outcome, Guid? JournalId, string? JournalNumber,
    string? ExceptionStatus, string? ExceptionReason, bool JournalReversed = false);

public sealed record DuplicateJournalFact(string SourceModule, string DocumentType, string DocumentId, string EventCode, IReadOnlyList<Guid> JournalIds, IReadOnlyList<string> JournalNumbers);

public sealed record EngineEventSet(IReadOnlyList<EngineEventFact> Events, IReadOnlyList<DuplicateJournalFact> Duplicates);

/// <summary>Current totals of one account (every posted GL row, every date).</summary>
public sealed record AccountBalanceFact(Guid LedgerAccountId, decimal Debit, decimal Credit)
{
    public decimal DebitBalance => Debit - Credit;
}

public sealed record OpenItemCheckFact(Guid LedgerAccountId, decimal PartyLines, decimal OpenItems, decimal Unassigned);

public sealed record StockSplitFact(string Key, string Name, decimal Value);

public sealed record StockTotalsFact(decimal Total, IReadOnlyList<StockSplitFact> ByLocationType, IReadOnlyList<StockSplitFact> ByCategory, int Pieces, int Lots);

public sealed record KarigarChargeFact(Guid PartyId, string? PartyCode, string? PartyName, decimal Accrued, decimal Billed)
{
    public decimal Unbilled => Accrued - Billed;
}

public sealed record JobWorkFact(decimal OwedTotal, IReadOnlyList<KarigarChargeFact> Karigars);

/// <summary>Σ carried value of the customers' old-gold metal balances in Sales (check C, C14b).</summary>
/// <summary>Sales' customer old gold: Σ carried value of the balances; <paramref name="HasActivity"/>: any posted old-gold receipt (paid immediately
/// or credited), balance return or invoice credit, later cancelled or reversed ones included.</summary>
public sealed record CustomerMetalFact(decimal CarriedTotal, bool HasActivity = true);

/// <summary>An account of a slot; <paramref name="Active"/>: at least one active rule of the slot targets it.</summary>
public sealed record SlotAccountFact(Guid LedgerAccountId, string? AccountCode, bool Active = true);

public sealed record SlotTargetsFact(OperationalSlot Slot, IReadOnlyList<SlotAccountFact> Accounts);

/// <summary>
/// The read sources of a run (gRPC with the Reporting service token): the three operational services, the Engine and
/// Accounting Configuration. Any failure to answer throws <see cref="BuildingBlocks.Application.Exceptions.DependencyUnavailableException"/>
/// naming the service, which fails the run (OR-R5). Paging is done inside; callers get complete sets.
/// </summary>
public interface IOperationalSources
{
    Task<SourceEventSet> SourceEventsAsync(string module, Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<IReadOnlyList<SourceEventFact>> SourceEventsByIdsAsync(string module, Guid organizationId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<StockLegFact>> StockLegsAsync(string module, Guid organizationId, DateTimeOffset olderThan, CancellationToken cancellationToken);

    Task<EngineEventSet> EngineEventsAsync(Guid organizationId, IReadOnlyCollection<string> modules, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    Task<IReadOnlyList<EngineEventFact>> EngineEventsByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, AccountBalanceFact>> AccountBalancesAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);

    Task<IReadOnlyList<OpenItemCheckFact>> VerifyOpenItemsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<StockTotalsFact> StockTotalsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<JobWorkFact> JobWorkAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<CustomerMetalFact> CustomerMetalAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SlotTargetsFact>> TargetsAsync(Guid organizationId, IReadOnlyList<OperationalSlot> slots, CancellationToken cancellationToken);
}

/// <summary>Persistence of operational reconciliation runs (every read filters by the company).</summary>
public interface IOperationalRunStore
{
    void Add(OperationalReconciliationRun run);

    void Add(OperationalReconciliationDifference difference);

    /// <summary>The run for update (runner and worker), or null.</summary>
    Task<OperationalReconciliationRun?> TrackAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Drops tracked changes (a failed run is recorded without its partial differences).</summary>
    void Reset();

    Task<OperationalReconciliationRun?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<PagedResult<OperationalReconciliationRun>> RunsAsync(Guid organizationId, string? outcome, int pageNumber, int pageSize, CancellationToken cancellationToken);

    Task<PagedResult<OperationalReconciliationDifference>> DifferencesAsync(Guid runId, string? check, int pageNumber, int pageSize, CancellationToken cancellationToken);

    /// <summary>The latest run of the company (any outcome), or the latest finished one (Matched / Drift).</summary>
    Task<OperationalReconciliationRun?> LatestAsync(Guid organizationId, bool finishedOnly, CancellationToken cancellationToken);

    /// <summary>Account codes and names ("code – name") from the projection.</summary>
    Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> AccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);
}
