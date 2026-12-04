using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Runs;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Application.Reports;

/// <summary>
/// The branch scope of one report (FinancialReports.md §1.2.3, D2 / D7). <see cref="CompanyWide"/> = no unit predicate; otherwise
/// every report statement is limited to <see cref="UnitIds"/> (bound parameter). Built only by <see cref="Resolve"/>, which
/// fails closed.
/// </summary>
public sealed record ReportScope(bool CompanyWide, IReadOnlyList<Guid> UnitIds)
{
    public const string EntityType = "Report";

    /// <summary>
    /// Company-wide caller: no predicate unless <paramref name="requested"/> narrows it. Branch-limited caller: the scope's
    /// units (descendants already expanded); every requested unit must be one of them (else 403). A scope that is not
    /// granted for the company, ignored, or empty for a branch-limited caller is refused – never answered unfiltered.
    /// </summary>
    /// <exception cref="DataScopeDeniedException">Refused (403 <c>data_scope.denied</c>).</exception>
    public static ReportScope Resolve(IDataScope dataScope, Guid companyId, IReadOnlyCollection<Guid>? requested)
    {
        ArgumentNullException.ThrowIfNull(dataScope);
        var current = dataScope.Current;
        if (dataScope.IsIgnored || !current.Granted || current.OrganizationId != companyId)
        {
            throw new DataScopeDeniedException(EntityType, companyId, null);
        }

        var asked = requested?.Where(u => u != Guid.Empty).Distinct().ToList() ?? [];
        if (current.AllUnits)
        {
            return asked.Count == 0 ? new ReportScope(true, []) : new ReportScope(false, asked);
        }

        var allowed = current.UnitIds.ToHashSet();
        if (allowed.Count == 0)
        {
            throw new DataScopeDeniedException(EntityType, companyId, null);
        }

        if (asked.FirstOrDefault(u => !allowed.Contains(u)) is { } foreign && foreign != Guid.Empty)
        {
            throw new DataScopeDeniedException(EntityType, companyId, foreign);
        }

        return new ReportScope(false, asked.Count > 0 ? asked : [.. allowed]);
    }
}

/// <summary>One read-only <c>REPEATABLE READ</c> transaction for every statement of a report (D1). Disposing ends it.</summary>
public interface IReportSession : IAsyncDisposable
{
}

public interface IReportSessionFactory
{
    Task<IReportSession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>The company not ready for reports (spec §1.2.1 step 3): 503 <c>dependency_unavailable</c> with <c>Retry-After</c>.</summary>
/// <remarks>
/// A <see cref="DomainException"/> so the message-handler retry policy treats it as a business answer and does not retry the
/// request (a retried request would wait for the load instead of answering 503 – D9); the Reporting exception filter maps it.
/// </remarks>
public sealed class ReportNotReadyException() : DomainException("dependency_unavailable", RunRequestRules.NotReadyMessage)
{
    public const int RetryAfterSeconds = 5;
}

/// <summary>A line report above <c>Reporting:InteractiveMaxRows</c> (D4, D13): 413 <c>report.too_large</c>.</summary>
/// <remarks>A <see cref="DomainException"/>: answered at once, never retried (see <see cref="ReportNotReadyException"/>).</remarks>
public sealed class ReportTooLargeException(long rowCount, int limit)
    : DomainException(ErrorCode, $"The report has {rowCount} lines; the limit for on-screen reports is {limit}. Narrow the range or use a background export.")
{
    public const string ErrorCode = "report.too_large";

    public long RowCount { get; } = rowCount;

    public int Limit { get; } = limit;
}

/// <summary>Dead-lettered Reporting events of the active company only (X3 option A); null fields = could not be determined.</summary>
public sealed record DeadLetterSummary(int Ledger, int Reference);

/// <summary>Company columns read inside the report snapshot (task plan §3.5).</summary>
public sealed record ReportCompanyState(
    DateTimeOffset? LastPostedAt, long LedgerLineCount, long? EngineLineCount, DateTimeOffset? PendingSince, DateTimeOffset? EngineCheckedAt,
    string ReconciliationStatus, DateTimeOffset? LastReconciledAt);

/// <summary>Freshness and integrity fields of every report answer (spec §1.2.5 / §1.2.6).</summary>
public sealed record ReportMeta(
    Guid CompanyId, DateTimeOffset GeneratedAt, DateTimeOffset? DataAsOf, long PendingPostings, long LagSeconds, bool Stale, DateTimeOffset? EngineCheckedAt,
    string ReconciliationStatus, DateTimeOffset? LastReconciledAt, DeadLetterSummary? DeadLetters, bool ReferenceDataPending, bool BranchFiltered,
    IReadOnlyList<Guid> UnitIds);

/// <summary>An open report: company, scope and the snapshot session (dispose to end it).</summary>
public sealed class ReportContext(ReportingCompany company, ReportingOrganization organization, ReportScope scope, IReportSession session) : IAsyncDisposable
{
    public ReportingCompany Company { get; } = company;

    public ReportingOrganization Organization { get; } = organization;

    public Guid CompanyId => Company.OrganizationId;

    public ReportScope Scope { get; } = scope;

    public ValueTask DisposeAsync() => session.DisposeAsync();
}

/// <summary>
/// The report gate (spec §1.2.1): active company (lazy load, D9), ready status, branch scope (D2 / D7) and the snapshot
/// session (D1), in this order; the permission is checked by the endpoint attribute before.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReportGate(
    ReportingCompanyGuard guard, IDataScope dataScope, IReportSessionFactory sessions, IReportReader reader, IFreshnessSettings freshness, TimeProvider time)
{
    public async Task<ReportContext> OpenAsync(IReadOnlyCollection<Guid>? unitIds, CancellationToken cancellationToken)
    {
        // Tracks a company the store does not know yet: the sync worker starts its initial load (D9).
        var (organization, company) = await guard.ActiveCompanyAsync(cancellationToken);
        if (company.Status is not (CompanyStatuses.Live or CompanyStatuses.Rebuilding))
        {
            throw new ReportNotReadyException();
        }

        var scope = ReportScope.Resolve(dataScope, company.OrganizationId, unitIds);
        var session = await sessions.BeginAsync(cancellationToken);
        return new ReportContext(company, organization, scope, session);
    }

    /// <summary>The answer metadata, read inside the snapshot (company columns, dead letters) plus the settings (outside).</summary>
    public async Task<ReportMeta> MetaAsync(ReportContext report, bool referenceDataPending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        var state = await reader.CompanyStateAsync(report.CompanyId, cancellationToken);
        var deadLetters = await reader.DeadLettersAsync(report.CompanyId, cancellationToken);
        var warn = await freshness.WarnSecondsAsync(report.CompanyId, cancellationToken);
        var now = time.GetUtcNow();
        var pending = state.EngineLineCount is { } engine ? Math.Max(0, engine - state.LedgerLineCount) : 0;
        var lag = pending > 0 && state.PendingSince is { } since ? Math.Max(0, (long)(now - since).TotalSeconds) : 0;
        return new ReportMeta(report.CompanyId, now, state.LastPostedAt, pending, lag, lag > warn, state.EngineCheckedAt, state.ReconciliationStatus,
            state.LastReconciledAt, deadLetters, referenceDataPending, !report.Scope.CompanyWide, report.Scope.UnitIds);
    }
}
