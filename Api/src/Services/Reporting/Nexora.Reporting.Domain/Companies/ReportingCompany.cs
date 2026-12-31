namespace Nexora.Reporting.Domain.Companies;

/// <summary>Load status of a company in the reporting store (ReportingProjections.md §1.1).</summary>
public static class CompanyStatuses
{
    public const string NotLoaded = "NotLoaded";
    public const string Loading = "Loading";
    public const string Live = "Live";
    public const string Rebuilding = "Rebuilding";
    public const string Faulted = "Faulted";

    public static IReadOnlyList<string> All { get; } = [NotLoaded, Loading, Live, Rebuilding, Faulted];
}

/// <summary>Freshness fields of every status answer and, from C3, every report answer (C2 plan §5).</summary>
/// <param name="DataAsOf">Posting time of the newest GL row applied in Reporting.</param>
/// <param name="PendingPostings">GL rows the Engine had at the last probe that Reporting has not applied yet.</param>
/// <param name="LagSeconds">Seconds since the probe first saw rows pending; 0 when nothing is pending.</param>
/// <param name="Stale">Lag above <c>reports.freshness.warn-seconds</c>.</param>
/// <param name="EngineCheckedAt">Last successful probe (an Engine outage freezes it).</param>
public sealed record Freshness(DateTimeOffset? DataAsOf, long PendingPostings, long LagSeconds, bool Stale, DateTimeOffset? EngineCheckedAt);

/// <summary>Outcome of the latest reconciliation with the Engine (C2).</summary>
public static class ReconciliationStatuses
{
    public const string NotRun = "NotRun";
    public const string Matched = "Matched";
    public const string Drift = "Drift";

    public static IReadOnlyList<string> All { get; } = [NotRun, Matched, Drift];
}

/// <summary>
/// A company (financial entity) the reporting store knows, with its load status and the durable sync requests that the
/// sync worker turns into gRPC reads (ReportingProjections.md §1.1). Message handlers never call other services: they only
/// record what changed here, so a request survives restarts and is handled once however many events asked for it.
/// </summary>
public sealed class ReportingCompany
{
    public const int FaultMessageMaxLength = 1000;

    private ReportingCompany()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Status { get; private set; } = CompanyStatuses.NotLoaded;

    /// <summary>Start of the current or last load; backfilled rows carry this time, so newer events win over them.</summary>
    public DateTimeOffset? LoadStartedAt { get; private set; }

    public DateTimeOffset? LoadedAt { get; private set; }

    /// <summary>Occurred-at of the newest applied ledger event (C2: <c>dataAsOf</c>).</summary>
    public DateTimeOffset? LastEventAt { get; private set; }

    public DateTimeOffset? LastReconciledAt { get; private set; }

    public string ReconciliationStatus { get; private set; } = ReconciliationStatuses.NotRun;

    public string? FaultMessage { get; private set; }

    /// <summary>A chart event asked for a full chart re-read (event carried only part of the facts); null when none is pending.</summary>
    public DateTimeOffset? ChartSyncRequestedAt { get; private set; }

    /// <summary>A calendar event asked for a periods re-read (new year or unknown period); null when none is pending.</summary>
    public DateTimeOffset? CalendarSyncRequestedAt { get; private set; }

    /// <summary>A party event asked for a parties re-read (type or category changed); null when none is pending.</summary>
    public DateTimeOffset? PartySyncRequestedAt { get; private set; }

    /// <summary>X13 Plan 3: an organisation re-read (the company unit and its descendants) is pending; null when none.</summary>
    public DateTimeOffset? OrganizationSyncRequestedAt { get; private set; }

    /// <summary>
    /// C5 (Z3): when the company's rows last went through a load / rebuild that carries the journal header details and the
    /// allocations (set by the swap). Null for a company loaded before C5: the register and sub-ledger reports answer 503
    /// until its upgrade run completed.
    /// </summary>
    public DateTimeOffset? RegistersReadyAt { get; private set; }

    /// <summary>Earliest time of the next load attempt after a failed one.</summary>
    public DateTimeOffset? NextAttemptAt { get; private set; }

    // ---- Ledger counters (C2). Maintained by atomic SQL in the ledger consumer and the rebuild swap, never through this
    // entity, so they do not compete with the status columns above (no optimistic row version on this row – C2 D7: status
    // changes happen under the sync worker's row lock and EF writes only changed columns).

    /// <summary>GL rows held in <c>ledger_lines</c> for the company (avoids <c>count(*)</c> on status requests).</summary>
    public long LedgerLineCount { get; private set; }

    /// <summary><c>PostedAt</c> of the newest applied GL row: the <c>dataAsOf</c> of the company's reports.</summary>
    public DateTimeOffset? LastPostedAt { get; private set; }

    // ---- Freshness probe (C2 D1): the Engine's head, written by the freshness worker.

    public long? EngineLineCount { get; private set; }

    public DateTimeOffset? EngineLastPostedAt { get; private set; }

    /// <summary>Time of the last successful probe; an Engine outage leaves it unchanged (visible on the status screen).</summary>
    public DateTimeOffset? EngineCheckedAt { get; private set; }

    /// <summary>First probe that saw postings not yet applied; null when nothing is pending.</summary>
    public DateTimeOffset? PendingSince { get; private set; }

    // ---- Operational projections (Phase 4 C12a, OperationalReports.md OP-R7, Phase4_Database_Design.md §26.1): a status of its own
    // beside the ledger status. Loaded lazily (first operational event, report or dashboard request); the last event time is kept by
    // atomic SQL in the consumers, like the ledger counters.

    public const int OperationalResyncMaxLength = 200;

    /// <summary>Operational load status (<see cref="CompanyStatuses"/>).</summary>
    public string OperationalStatus { get; private set; } = CompanyStatuses.NotLoaded;

    /// <summary>When the operational data first became <c>Live</c>.</summary>
    public DateTimeOffset? OperationalLoadedAt { get; private set; }

    /// <summary>Occurred-at of the newest applied operational event (<c>meta.operationalDataAsOf</c>).</summary>
    public DateTimeOffset? OperationalLastEventAt { get; private set; }

    /// <summary>Record kinds to re-read (comma list, e.g. <c>SalesDocuments,SalesOrders</c>); null when none is pending.</summary>
    public string? OperationalResyncRequested { get; private set; }

    /// <summary>Latest operational re-read request (X13 rule: the latest time is kept).</summary>
    public DateTimeOffset? OperationalResyncRequestedAt { get; private set; }

    public bool IsOperationalReady => OperationalStatus is CompanyStatuses.Live or CompanyStatuses.Rebuilding;

    public bool IsLive => Status == CompanyStatuses.Live;

    public bool NeedsLoad => Status is CompanyStatuses.NotLoaded or CompanyStatuses.Loading;

    public bool HasSyncRequest => ChartSyncRequestedAt is not null || CalendarSyncRequestedAt is not null || PartySyncRequestedAt is not null || OrganizationSyncRequestedAt is not null;

    public static ReportingCompany Discovered(Guid organizationId) => new() { OrganizationId = organizationId };

    // C2 follow-up X13 (Fix A): a request keeps the LATEST request time. With the oldest time (the former `??=`), a request
    // raised while a re-read was running was absorbed by an older pending request and then cleared by Complete…Sync
    // (older than the re-read's start) although that re-read had read the source before the change – silently lost.
    // Writing the later time also always marks the column modified, so the update is written after the sync worker's row
    // lock is released and the request stays pending for the next re-read.

    public void RequestChartSync(DateTimeOffset at) => ChartSyncRequestedAt = Latest(ChartSyncRequestedAt, at);

    public void RequestCalendarSync(DateTimeOffset at) => CalendarSyncRequestedAt = Latest(CalendarSyncRequestedAt, at);

    public void RequestPartySync(DateTimeOffset at) => PartySyncRequestedAt = Latest(PartySyncRequestedAt, at);

    public void RequestOrganizationSync(DateTimeOffset at) => OrganizationSyncRequestedAt = Latest(OrganizationSyncRequestedAt, at);

    private static DateTimeOffset Latest(DateTimeOffset? pending, DateTimeOffset at) => pending is { } p && p >= at ? p : at;

    /// <summary>A load begins (first load, or a retry after a failure).</summary>
    public void StartLoad(DateTimeOffset at)
    {
        Status = CompanyStatuses.Loading;
        LoadStartedAt = at;
        NextAttemptAt = null;
    }

    /// <summary>
    /// The load committed: the company is live. Sync requests raised before the load started are covered by it; requests
    /// raised while it ran stay pending, because the load may have read the data before their change.
    /// </summary>
    public void CompleteLoad(DateTimeOffset at)
    {
        Status = CompanyStatuses.Live;
        LoadedAt = at;
        FaultMessage = null;
        ChartSyncRequestedAt = Covered(ChartSyncRequestedAt);
        CalendarSyncRequestedAt = Covered(CalendarSyncRequestedAt);
        PartySyncRequestedAt = Covered(PartySyncRequestedAt);
        OrganizationSyncRequestedAt = Covered(OrganizationSyncRequestedAt);
    }

    /// <summary>The load failed (a dependency did not answer): the company stays <c>Loading</c> and is retried later.</summary>
    public void FailLoad(string message, DateTimeOffset retryAt)
    {
        Status = CompanyStatuses.Loading;
        FaultMessage = Truncate(message);
        NextAttemptAt = retryAt;
    }

    /// <summary>A sync read committed; a request raised after <paramref name="startedAt"/> stays pending.</summary>
    public void CompleteChartSync(DateTimeOffset startedAt) => ChartSyncRequestedAt = ChartSyncRequestedAt > startedAt ? ChartSyncRequestedAt : null;

    public void CompleteCalendarSync(DateTimeOffset startedAt) => CalendarSyncRequestedAt = CalendarSyncRequestedAt > startedAt ? CalendarSyncRequestedAt : null;

    public void CompletePartySync(DateTimeOffset startedAt) => PartySyncRequestedAt = PartySyncRequestedAt > startedAt ? PartySyncRequestedAt : null;

    public void CompleteOrganizationSync(DateTimeOffset startedAt) => OrganizationSyncRequestedAt = OrganizationSyncRequestedAt > startedAt ? OrganizationSyncRequestedAt : null;

    /// <summary>A manual rebuild runs: live rows keep serving (C2 plan §3.1 step 1).</summary>
    public void StartRebuild()
    {
        if (Status == CompanyStatuses.Live)
        {
            Status = CompanyStatuses.Rebuilding;
        }
    }

    /// <summary>The manual rebuild ended (swapped or failed): the company serves its live rows again.</summary>
    public void EndRebuild()
    {
        if (Status == CompanyStatuses.Rebuilding)
        {
            Status = CompanyStatuses.Live;
        }
    }

    /// <summary>
    /// A finished reconciliation (<c>Matched</c> or <c>Drift</c>). A failed run (Engine unavailable) is not an outcome:
    /// the previous status stays and no drift is claimed.
    /// </summary>
    public void RecordReconciliation(string outcome, DateTimeOffset at)
    {
        if (outcome is ReconciliationStatuses.Matched or ReconciliationStatuses.Drift)
        {
            ReconciliationStatus = outcome;
            LastReconciledAt = at;
        }
    }

    /// <summary>The sync reads committed: an earlier failure is resolved.</summary>
    public void SyncSucceeded()
    {
        FaultMessage = null;
        NextAttemptAt = null;
    }

    /// <summary>A sync read failed; it is retried after <paramref name="retryAt"/> (the request stays pending).</summary>
    public void FailSync(string message, DateTimeOffset retryAt)
    {
        FaultMessage = Truncate(message);
        NextAttemptAt = retryAt;
    }

    /// <summary>The newest applied ledger event (C2).</summary>
    public void Touch(DateTimeOffset occurredAt)
    {
        if (LastEventAt is null || occurredAt > LastEventAt)
        {
            LastEventAt = occurredAt;
        }
    }

    /// <summary>
    /// Freshness of the company's reporting data (C2 plan §5). <paramref name="now"/> on Reporting's own clock; nothing is
    /// pending until a probe has compared the counts.
    /// </summary>
    public Freshness FreshnessAt(DateTimeOffset now, int warnSeconds)
    {
        var pending = EngineLineCount is { } engine ? Math.Max(0, engine - LedgerLineCount) : 0;
        var lag = pending > 0 && PendingSince is { } since ? Math.Max(0, (long)(now - since).TotalSeconds) : 0;
        return new Freshness(LastPostedAt, pending, lag, lag > warnSeconds, EngineCheckedAt);
    }

    /// <summary>The operational load is wanted (lazy, OP-R7): a company not loaded yet starts loading; any other status stays.</summary>
    public bool RequestOperationalLoad()
    {
        if (OperationalStatus != CompanyStatuses.NotLoaded)
        {
            return false;
        }

        OperationalStatus = CompanyStatuses.Loading;
        return true;
    }

    /// <summary>The operational load completed: the operational reports answer from now on.</summary>
    public void CompleteOperationalLoad(DateTimeOffset at)
    {
        OperationalStatus = CompanyStatuses.Live;
        OperationalLoadedAt ??= at;
    }

    /// <summary>An operational rebuild runs: the live rows keep serving (OperationalReports.md §1.5).</summary>
    public void StartOperationalRebuild()
    {
        if (OperationalStatus == CompanyStatuses.Live)
        {
            OperationalStatus = CompanyStatuses.Rebuilding;
        }
    }

    /// <summary>The operational rebuild ended (completed or failed).</summary>
    public void EndOperationalRebuild()
    {
        if (OperationalStatus == CompanyStatuses.Rebuilding)
        {
            OperationalStatus = CompanyStatuses.Live;
        }
    }

    /// <summary>Re-read of record kinds requested (reconciliation drift); kinds accumulate, the latest request time is kept.</summary>
    public void RequestOperationalResync(IEnumerable<string> kinds, DateTimeOffset at)
    {
        var merged = (OperationalResyncRequested ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(kinds).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (merged.Count == 0)
        {
            return;
        }

        var text = string.Join(',', merged);
        OperationalResyncRequested = text.Length <= OperationalResyncMaxLength ? text : text[..OperationalResyncMaxLength];
        OperationalResyncRequestedAt = Latest(OperationalResyncRequestedAt, at);
    }

    /// <summary>The requested kinds, in order.</summary>
    public IReadOnlyList<string> OperationalResyncKinds() =>
        (OperationalResyncRequested ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The re-read committed; a request raised after <paramref name="startedAt"/> stays pending.</summary>
    public void CompleteOperationalResync(DateTimeOffset startedAt)
    {
        if (OperationalResyncRequestedAt is { } at && at <= startedAt)
        {
            OperationalResyncRequested = null;
            OperationalResyncRequestedAt = null;
        }
    }

    private DateTimeOffset? Covered(DateTimeOffset? requestedAt) => requestedAt is { } at && LoadStartedAt is { } start && at > start ? requestedAt : null;

    private static string Truncate(string message) => message.Length <= FaultMessageMaxLength ? message : message[..FaultMessageMaxLength];
}
