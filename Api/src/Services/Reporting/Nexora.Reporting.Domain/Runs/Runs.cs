namespace Nexora.Reporting.Domain.Runs;

public static class RunStatuses
{
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Failed = "Failed";

    public static IReadOnlyList<string> All { get; } = [Running, Completed, Failed];
}

/// <summary>Why a shadow-and-swap run was started (D3: one mechanism for both).</summary>
public static class RebuildKinds
{
    /// <summary>First ledger load of a company (system work, not audited).</summary>
    public const string InitialLoad = "InitialLoad";

    /// <summary>Rebuild requested by a user with <c>reports.projection.rebuild</c> (audited).</summary>
    public const string Manual = "Manual";

    /// <summary>
    /// C5 (Z3): one-time rebuild of a company loaded before C5, so its rows carry the journal header details and its
    /// allocations are loaded (system work, not audited, no Development pause; one per worker pass after manual runs).
    /// </summary>
    public const string Upgrade = "Upgrade";

    /// <summary>C12a: first operational load of a company (OperationalReports.md OP-R7; system work, not audited).</summary>
    public const string OperationalLoad = "OperationalLoad";

    /// <summary>C12a: operational rebuild requested by a user with <c>reports.projection.rebuild</c> (mark and sweep; audited).</summary>
    public const string OperationalRebuild = "OperationalRebuild";

    public static IReadOnlyList<string> All { get; } = [InitialLoad, Manual, Upgrade, OperationalLoad, OperationalRebuild];

    /// <summary>The ledger kinds (shadow and swap); the operational kinds re-read the operational feeds in place.</summary>
    public static IReadOnlyList<string> Ledger { get; } = [InitialLoad, Manual, Upgrade];

    public static IReadOnlyList<string> Operational { get; } = [OperationalLoad, OperationalRebuild];

    public static bool IsOperational(string kind) => kind is OperationalLoad or OperationalRebuild;
}

/// <summary>
/// A shadow-and-swap run (ReportingProjections.md §1.4, C2 plan §3): the Engine ledger is copied into shadow tables page by
/// page, then swapped into the live projections in one transaction. At most one <c>Running</c> run per company
/// (<c>ux_rebuild_runs_running</c>).
/// </summary>
public sealed class RebuildRun
{
    public const int ReasonMaxLength = 500;
    public const int MessageMaxLength = 1000;

    private RebuildRun()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Kind { get; private set; } = RebuildKinds.Manual;
    public string Status { get; private set; } = RunStatuses.Running;
    public string? Reason { get; private set; }
    public Guid? RequestedByUserId { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }

    /// <summary>Set when a worker takes the run (a run is executed once).</summary>
    public DateTimeOffset? ClaimedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public int EntriesLoaded { get; private set; }
    public int OpenItemsLoaded { get; private set; }

    /// <summary>Live rows added to the shadow at the swap (posted while the copy ran).</summary>
    public int LiveRowsMerged { get; private set; }
    public string? LiveChecksum { get; private set; }
    public string? RebuiltChecksum { get; private set; }
    public bool? Matched { get; private set; }
    public string? Message { get; private set; }

    public static RebuildRun Request(Guid organizationId, string kind, string? reason, Guid? userId, DateTimeOffset at) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizationId = organizationId,
        Kind = kind,
        Reason = reason,
        RequestedByUserId = userId,
        RequestedAt = at,
        Status = RunStatuses.Running,
    };

    public void Claim(DateTimeOffset at) => ClaimedAt = at;

    /// <summary>C12a: the run read <paramref name="records"/> operational records (shown as entries loaded) and swept <paramref name="removed"/>.</summary>
    public void CompleteOperational(int records, int removed, DateTimeOffset at)
    {
        Status = RunStatuses.Completed;
        EntriesLoaded = records;
        LiveRowsMerged = removed;
        Matched = removed == 0;
        CompletedAt = at;
        Message = removed == 0 ? null : $"{removed} record(s) held only in Reporting were removed.";
    }

    public void Progress(int entries, int openItems)
    {
        EntriesLoaded = entries;
        OpenItemsLoaded = openItems;
    }

    public void Complete(int liveRowsMerged, string liveChecksum, string rebuiltChecksum, bool matched, DateTimeOffset at)
    {
        Status = RunStatuses.Completed;
        LiveRowsMerged = liveRowsMerged;
        LiveChecksum = liveChecksum;
        RebuiltChecksum = rebuiltChecksum;
        Matched = matched;
        CompletedAt = at;
        Message = matched ? null : "The rebuilt projection differed from the live one; the rebuilt data from the Accounting Engine is now in use.";
    }

    public void Fail(string message, DateTimeOffset at)
    {
        Status = RunStatuses.Failed;
        CompletedAt = at;
        Message = message.Length <= MessageMaxLength ? message : message[..MessageMaxLength];
    }
}

public static class ReconciliationTriggers
{
    public const string Scheduled = "Scheduled";
    public const string Manual = "Manual";

    public static IReadOnlyList<string> All { get; } = [Scheduled, Manual];
}

/// <summary>Outcome of a reconciliation run (C2 plan §4).</summary>
public static class ReconciliationOutcomes
{
    public const string Running = "Running";
    public const string Matched = "Matched";
    public const string Drift = "Drift";

    /// <summary>The Engine could not answer: no drift is claimed.</summary>
    public const string Failed = "Failed";

    public static IReadOnlyList<string> All { get; } = [Running, Matched, Drift, Failed];
}

/// <summary>One comparison of the reporting store with the Accounting Engine for a company.</summary>
public sealed class ReconciliationRun
{
    public const int MessageMaxLength = 1000;

    private ReconciliationRun()
    {
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Trigger { get; private set; } = ReconciliationTriggers.Scheduled;
    public Guid? RequestedByUserId { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Set when the run worker takes the run (a manual request is executed once).</summary>
    public DateTimeOffset? ClaimedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public string Status { get; private set; } = ReconciliationOutcomes.Running;
    public int KeysCompared { get; private set; }

    /// <summary>All differences found (only the first <c>Reporting:ReconciliationMaxDifferences</c> are stored).</summary>
    public int Differences { get; private set; }
    public long EngineEntryCount { get; private set; }
    public long ReportingEntryCount { get; private set; }
    public string? Message { get; private set; }

    public static ReconciliationRun Start(Guid organizationId, string trigger, Guid? userId, DateTimeOffset at) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizationId = organizationId,
        Trigger = trigger,
        RequestedByUserId = userId,
        StartedAt = at,
        Status = ReconciliationOutcomes.Running,
    };

    public void Finish(int keysCompared, int differences, long engineEntries, long reportingEntries, DateTimeOffset at)
    {
        KeysCompared = keysCompared;
        Differences = differences;
        EngineEntryCount = engineEntries;
        ReportingEntryCount = reportingEntries;
        Status = differences == 0 ? ReconciliationOutcomes.Matched : ReconciliationOutcomes.Drift;
        CompletedAt = at;
    }

    public void Fail(string message, DateTimeOffset at)
    {
        Status = ReconciliationOutcomes.Failed;
        CompletedAt = at;
        Message = message.Length <= MessageMaxLength ? message : message[..MessageMaxLength];
    }
}

public static class DifferenceKinds
{
    public const string Balance = "Balance";
    public const string EntryCount = "EntryCount";
    public const string OpenItem = "OpenItem";

    /// <summary>X13 Plan 1: a chart, calendar or party row that differs from the owning service.</summary>
    public const string Reference = "Reference";

    /// <summary>C5: an allocation missing, extra or with another version / amount than in the Accounting Engine.</summary>
    public const string Allocation = "Allocation";

    /// <summary>C12a: sales or purchase document totals per type and branch differ from the owner's feed totals.</summary>
    public const string OperationalDocument = "OperationalDocument";

    /// <summary>C12a: sales order totals per status and branch differ from the Sales feed totals.</summary>
    public const string OperationalOrder = "OperationalOrder";

    /// <summary>C12b: on-hand stock per branch, location, category and purity, or the movement count, differs from Inventory.</summary>
    public const string OperationalStock = "OperationalStock";

    /// <summary>C12b: a karigar's fine balance, owed fine or owed value per branch and metal differs from Purchasing.</summary>
    public const string KarigarMetal = "KarigarMetal";

    /// <summary>C12b: the count or Σ rate of active board rates per purity differs from Inventory.</summary>
    public const string BoardRate = "BoardRate";

    public static IReadOnlyList<string> All { get; } =
        [Balance, EntryCount, OpenItem, Reference, Allocation, OperationalDocument, OperationalOrder, OperationalStock, KarigarMetal, BoardRate];
}

/// <summary>One persistent difference found by a reconciliation run.</summary>
public sealed class ReconciliationDifference
{
    public const int DetailMaxLength = 300;

    private ReconciliationDifference()
    {
    }

    public Guid RunId { get; private set; }
    public int Seq { get; private set; }
    public string Kind { get; private set; } = DifferenceKinds.Balance;
    public Guid? LedgerAccountId { get; private set; }
    public Guid? OrganizationUnitId { get; private set; }
    public Guid? PeriodId { get; private set; }
    public Guid? PartyId { get; private set; }
    public Guid? OpenItemId { get; private set; }
    public decimal ReportingDebit { get; private set; }
    public decimal ReportingCredit { get; private set; }
    public decimal EngineDebit { get; private set; }
    public decimal EngineCredit { get; private set; }
    public string? Detail { get; private set; }

    public static ReconciliationDifference Balance(Guid runId, int seq, Guid account, Guid unit, Guid period, decimal reportingDebit, decimal reportingCredit, decimal engineDebit, decimal engineCredit) => new()
    {
        RunId = runId, Seq = seq, Kind = DifferenceKinds.Balance, LedgerAccountId = account, OrganizationUnitId = unit, PeriodId = period,
        ReportingDebit = reportingDebit, ReportingCredit = reportingCredit, EngineDebit = engineDebit, EngineCredit = engineCredit,
    };

    public static ReconciliationDifference Count(Guid runId, int seq, long reporting, long engine) => new()
    {
        RunId = runId, Seq = seq, Kind = DifferenceKinds.EntryCount, ReportingDebit = reporting, EngineDebit = engine,
        Detail = $"Reporting holds {reporting} GL rows, the Accounting Engine {engine}.",
    };

    /// <summary>An open item that differs; the detail says what (missing, extra, version / amount / status), without sensitive data.</summary>
    public static ReconciliationDifference OpenItem(Guid runId, int seq, Guid openItemId, Guid? partyId, Guid? account, decimal reportingOpen, decimal engineOpen, string detail) => new()
    {
        RunId = runId, Seq = seq, Kind = DifferenceKinds.OpenItem, OpenItemId = openItemId, PartyId = partyId, LedgerAccountId = account,
        ReportingDebit = reportingOpen, EngineDebit = engineOpen, Detail = detail.Length <= DetailMaxLength ? detail : detail[..DetailMaxLength],
    };

    /// <summary>
    /// A reference row (group, account, year, period, party) that differs from its owning service (X13 Plan 1). The ids that
    /// have a column are kept so the screen shows names; the detail names the row and the differing fields (no values of
    /// sensitive fields – none are projected).
    /// </summary>
    /// <summary>C5: an allocation that differs (the open-item id column holds the allocation's debit item).</summary>
    public static ReconciliationDifference Allocation(Guid runId, int seq, Guid? debitOpenItemId, Guid? party, decimal reportingAmount, decimal engineAmount, string detail) => new()
    {
        RunId = runId, Seq = seq, Kind = DifferenceKinds.Allocation, OpenItemId = debitOpenItemId, PartyId = party,
        ReportingDebit = reportingAmount, EngineDebit = engineAmount, Detail = detail.Length <= DetailMaxLength ? detail : detail[..DetailMaxLength],
    };

    /// <summary>
    /// C12a: an operational aggregate (record kind and key) that differs from the owner's <c>GetTotals</c>; the branch column holds the
    /// key's branch, reporting / owner values the differing figure, the detail names the record kind, key and field.
    /// </summary>
    public static ReconciliationDifference Operational(Guid runId, int seq, string kind, Guid? unit, decimal reporting, decimal owner, string detail) => new()
    {
        RunId = runId, Seq = seq, Kind = kind, OrganizationUnitId = unit, ReportingDebit = reporting, EngineDebit = owner,
        Detail = detail.Length <= DetailMaxLength ? detail : detail[..DetailMaxLength],
    };

    public static ReconciliationDifference Reference(Guid runId, int seq, Guid? account, Guid? period, Guid? party, string detail) => new()
    {
        RunId = runId, Seq = seq, Kind = DifferenceKinds.Reference, LedgerAccountId = account, PeriodId = period, PartyId = party,
        Detail = detail.Length <= DetailMaxLength ? detail : detail[..DetailMaxLength],
    };
}
