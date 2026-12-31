using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Operational;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Runs;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Projections;

/// <summary>
/// Executes requested rebuilds and reconciliations, the scheduled reconciliation (D5) and the history retention (Q5). At
/// start-up, runs left <c>Running</c> by a stopped service are failed and their shadow rows deleted (C2 plan §3.2). A run is
/// claimed with a conditional update, so it is executed exactly once.
/// </summary>
public sealed partial class ProjectionRunWorker(
    IServiceScopeFactory scopes, IOptions<ReportingOptions> options, IOptions<OperationalReconciliationOptions> operational,
    IOptions<OperationalProjectionOptions> projections, TimeProvider time, ILogger<ProjectionRunWorker> logger)
    : BackgroundService
{
    private readonly Dictionary<Guid, DateTimeOffset> _resyncRetry = [];
    private DateTimeOffset _nextRetention = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverInterruptedAsync(stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(options.Value.RunPollSeconds, 1)));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPassFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Claimed runs still <c>Running</c> at start-up were interrupted (C2 plan §3.2, §3.3 point 10).</summary>
    private async Task RecoverInterruptedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var rebuilds = await context.RebuildRuns.AsNoTracking().Where(r => r.Status == RunStatuses.Running && r.ClaimedAt != null && RebuildKinds.Ledger.Contains(r.Kind))
                .Select(r => r.Id).ToListAsync(cancellationToken);
            var operationalLoads = await context.RebuildRuns.AsNoTracking().Where(r => r.Status == RunStatuses.Running && r.ClaimedAt != null && RebuildKinds.Operational.Contains(r.Kind))
                .Select(r => r.Id).ToListAsync(cancellationToken);
            var reconciliations = await context.ReconciliationRuns.AsNoTracking().Where(r => r.Status == ReconciliationOutcomes.Running).Select(r => r.Id).ToListAsync(cancellationToken);
            foreach (var id in rebuilds)
            {
                await using var runScope = scopes.CreateAsyncScope();
                await runScope.ServiceProvider.GetRequiredService<RebuildRunner>().FailAsync(id, "The Reporting service restarted during the run; incomplete shadow data was removed and the previous reporting data is unchanged.", cancellationToken);
                LogRecovered(logger, id);
            }

            foreach (var id in reconciliations)
            {
                await using var runScope = scopes.CreateAsyncScope();
                await runScope.ServiceProvider.GetRequiredService<ReconciliationRunner>().FailAsync(id, "The Reporting service restarted during the run.", cancellationToken);
            }

            // C12a: operational load / rebuild runs left Running: nothing was swept; a rebuild returns to Live, a load is retried.
            foreach (var id in operationalLoads)
            {
                await using var runScope = scopes.CreateAsyncScope();
                await runScope.ServiceProvider.GetRequiredService<OperationalLoader>().FailAsync(id, "The Reporting service restarted during the run; nothing was removed.", cancellationToken);
                LogRecovered(logger, id);
            }

            // C11b: operational runs left Running are failed the same way (no differences, no drift claimed).
            var operationalRuns = await context.OperationalRuns.AsNoTracking().Where(r => r.Outcome == ReconciliationOutcomes.Running && r.ClaimedAt != null).Select(r => r.Id).ToListAsync(cancellationToken);
            foreach (var id in operationalRuns)
            {
                await using var runScope = scopes.CreateAsyncScope();
                await runScope.ServiceProvider.GetRequiredService<OperationalReconciliationRunner>().FailAsync(id, "The Reporting service restarted during the run.", cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPassFailed(logger, ex);
        }
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var rebuilds = await context.RebuildRuns.AsNoTracking()
                .Where(r => r.Status == RunStatuses.Running && r.ClaimedAt == null && r.Kind == RebuildKinds.Manual)
                .OrderBy(r => r.RequestedAt).Select(r => r.Id).ToListAsync(cancellationToken);
            foreach (var id in rebuilds)
            {
                if (await ClaimAsync(context, "rebuild_runs", id, cancellationToken))
                {
                    await using var runScope = scopes.CreateAsyncScope();
                    await runScope.ServiceProvider.GetRequiredService<RebuildRunner>().ExecuteAsync(id, cancellationToken);
                }
            }

            var reconciliations = await context.ReconciliationRuns.AsNoTracking()
                .Where(r => r.Status == ReconciliationOutcomes.Running && r.ClaimedAt == null)
                .OrderBy(r => r.StartedAt).Select(r => r.Id).ToListAsync(cancellationToken);
            foreach (var id in reconciliations)
            {
                await ReconcileAsync(context, id, cancellationToken);
            }

            var operationalRuns = await context.OperationalRuns.AsNoTracking()
                .Where(r => r.Outcome == ReconciliationOutcomes.Running && r.ClaimedAt == null)
                .OrderBy(r => r.StartedAt).Select(r => r.Id).ToListAsync(cancellationToken);
            foreach (var id in operationalRuns)
            {
                await ReconcileOperationalAsync(context, id, cancellationToken);
            }
        }

        await OperationalRunsAsync(cancellationToken);
        await UpgradeOneAsync(cancellationToken);
        await ScheduleReconciliationsAsync(cancellationToken);
        await ScheduleOperationalAsync(cancellationToken);
        if (time.GetUtcNow() >= _nextRetention)
        {
            await DeleteOldRunsAsync(cancellationToken);
            _nextRetention = time.GetUtcNow().AddHours(1);
        }
    }

    /// <summary>
    /// Live companies whose last reconciliation (or load) is older than the interval get a scheduled run – at most
    /// <see cref="ReportingOptions.ScheduledReconciliationsPerPass"/> per pass, the longest-unreconciled first, so manual
    /// rebuilds and reconciliations (claimed at the start of every pass) never wait behind a backlog (C3 follow-up).
    /// </summary>
    private async Task ScheduleReconciliationsAsync(CancellationToken cancellationToken)
    {
        var due = time.GetUtcNow().AddMinutes(-Math.Max(options.Value.ReconciliationIntervalMinutes, 1));
        List<Guid> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            companies = await context.Companies.AsNoTracking()
                .Where(c => c.Status == CompanyStatuses.Live && c.LoadedAt != null && c.LoadedAt < due
                            && !context.ReconciliationRuns.Any(r => r.OrganizationId == c.OrganizationId && r.StartedAt >= due))
                .OrderBy(c => c.LastReconciledAt ?? c.LoadedAt).ThenBy(c => c.OrganizationId)
                .Take(Math.Max(options.Value.ScheduledReconciliationsPerPass, 1))
                .Select(c => c.OrganizationId).ToListAsync(cancellationToken);
        }

        foreach (var companyId in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var run = ReconciliationRun.Start(companyId, ReconciliationTriggers.Scheduled, null, time.GetUtcNow());
            context.ReconciliationRuns.Add(run);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                continue; // a manual run is already running for the company (ux_reconciliation_runs_running)
            }

            await ReconcileAsync(context, run.Id, cancellationToken);
        }
    }

    /// <summary>
    /// C12a (OperationalReports.md OP-R7, §1.5): requested operational rebuilds are claimed and executed; companies whose operational data
    /// is <c>Loading</c> get a load run (unless one runs or a failed one is younger than <c>LoadRetrySeconds</c>); live companies with an
    /// operational re-read request are re-read (an owner outage leaves the request pending until the retry time).
    /// </summary>
    private async Task OperationalRunsAsync(CancellationToken cancellationToken)
    {
        List<Guid> rebuilds, loads, resyncs;
        var now = time.GetUtcNow();
        var retryAfter = now.AddSeconds(-projections.Value.LoadRetrySeconds);
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            rebuilds = await context.RebuildRuns.AsNoTracking()
                .Where(r => r.Status == RunStatuses.Running && r.ClaimedAt == null && r.Kind == RebuildKinds.OperationalRebuild)
                .OrderBy(r => r.RequestedAt).Select(r => r.Id).ToListAsync(cancellationToken);
            loads = await context.Companies.AsNoTracking()
                .Where(c => c.OperationalStatus == CompanyStatuses.Loading
                            && !context.RebuildRuns.Any(r => r.OrganizationId == c.OrganizationId && RebuildKinds.Operational.Contains(r.Kind)
                                                             && (r.Status == RunStatuses.Running || (r.Status == RunStatuses.Failed && r.CompletedAt > retryAfter))))
                .Select(c => c.OrganizationId).ToListAsync(cancellationToken);
            resyncs = await context.Companies.AsNoTracking()
                .Where(c => c.OperationalStatus == CompanyStatuses.Live && c.OperationalResyncRequested != null
                            && !context.RebuildRuns.Any(r => r.OrganizationId == c.OrganizationId && RebuildKinds.Operational.Contains(r.Kind) && r.Status == RunStatuses.Running))
                .Select(c => c.OrganizationId).ToListAsync(cancellationToken);
            foreach (var id in rebuilds)
            {
                if (await ClaimAsync(context, "rebuild_runs", id, cancellationToken))
                {
                    await using var runScope = scopes.CreateAsyncScope();
                    await runScope.ServiceProvider.GetRequiredService<OperationalLoader>().ExecuteAsync(id, cancellationToken);
                }
            }
        }

        foreach (var companyId in loads)
        {
            await LoadOperationalAsync(companyId, cancellationToken);
        }

        foreach (var companyId in resyncs.Where(c => !_resyncRetry.TryGetValue(c, out var at) || at <= now))
        {
            await using var scope = scopes.CreateAsyncScope();
            try
            {
                await scope.ServiceProvider.GetRequiredService<OperationalLoader>().ResyncAsync(companyId, cancellationToken);
                _resyncRetry.Remove(companyId);
            }
            catch (DependencyUnavailableException ex)
            {
                _resyncRetry[companyId] = now.AddSeconds(projections.Value.LoadRetrySeconds);
                LogResyncFailed(logger, companyId, ex.Message);
            }
        }
    }

    private async Task LoadOperationalAsync(Guid companyId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var run = RebuildRun.Request(companyId, RebuildKinds.OperationalLoad, null, null, time.GetUtcNow());
        context.RebuildRuns.Add(run);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return; // an operational run started for the company meanwhile (ux_rebuild_runs_operational_running)
        }

        if (await ClaimAsync(context, "rebuild_runs", run.Id, cancellationToken))
        {
            await using var runScope = scopes.CreateAsyncScope();
            await runScope.ServiceProvider.GetRequiredService<OperationalLoader>().ExecuteAsync(run.Id, cancellationToken);
        }
    }

    /// <summary>
    /// C5 (Z3): one upgrade rebuild per pass for a live company loaded before C5 (no registers data yet), the earliest loaded
    /// first; a company whose upgrade failed in the last 10 minutes waits, so one failing company never blocks the others.
    /// Reports other than the registers keep serving the live rows meanwhile.
    /// </summary>
    private async Task UpgradeOneAsync(CancellationToken cancellationToken)
    {
        Guid? companyId;
        var retryAfter = time.GetUtcNow().AddMinutes(-10);
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            companyId = await context.Companies.AsNoTracking()
                .Where(c => c.Status == CompanyStatuses.Live && c.LoadedAt != null && c.RegistersReadyAt == null
                            && !context.RebuildRuns.Any(r => r.OrganizationId == c.OrganizationId
                                                             && (r.Status == RunStatuses.Running
                                                                 || (r.Kind == RebuildKinds.Upgrade && r.Status == RunStatuses.Failed && r.CompletedAt > retryAfter))))
                .OrderBy(c => c.LoadedAt).ThenBy(c => c.OrganizationId)
                .Select(c => (Guid?)c.OrganizationId).FirstOrDefaultAsync(cancellationToken);
        }

        if (companyId is not { } id)
        {
            return;
        }

        await using var runScope = scopes.CreateAsyncScope();
        var runContext = runScope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var run = RebuildRun.Request(id, RebuildKinds.Upgrade, "C5 upgrade: journal header details and allocations for the registers", null, time.GetUtcNow());
        runContext.RebuildRuns.Add(run);
        try
        {
            await runContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return; // another run started for the company (ux_rebuild_runs_running)
        }

        if (await ClaimAsync(runContext, "rebuild_runs", run.Id, cancellationToken))
        {
            await using var executeScope = scopes.CreateAsyncScope();
            await executeScope.ServiceProvider.GetRequiredService<RebuildRunner>().ExecuteAsync(run.Id, cancellationToken);
        }
    }

    /// <summary>
    /// C11b scheduled operational reconciliation (OperationalAccountingEvents.md §3.4): live companies without an operational
    /// run in the last <c>IntervalMinutes</c> get one over the last <c>LookbackDays</c> – at most <c>CompaniesPerPass</c> per pass,
    /// the longest-unreconciled first. <c>IntervalMinutes = 0</c> turns scheduled runs off.
    /// </summary>
    private async Task ScheduleOperationalAsync(CancellationToken cancellationToken)
    {
        var o = operational.Value;
        if (o.IntervalMinutes <= 0)
        {
            return;
        }

        var now = time.GetUtcNow();
        var due = now.AddMinutes(-o.IntervalMinutes);
        List<Guid> companies;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            companies = await context.Companies.AsNoTracking()
                .Where(c => c.Status == CompanyStatuses.Live && c.LoadedAt != null && !context.OperationalRuns.Any(r => r.OrganizationId == c.OrganizationId && r.StartedAt >= due))
                .OrderBy(c => context.OperationalRuns.Where(r => r.OrganizationId == c.OrganizationId).Max(r => (DateTimeOffset?)r.StartedAt) ?? DateTimeOffset.MinValue)
                .ThenBy(c => c.OrganizationId)
                .Take(o.CompaniesPerPass).Select(c => c.OrganizationId).ToListAsync(cancellationToken);
        }

        var to = DateOnly.FromDateTime(now.UtcDateTime);
        foreach (var companyId in companies)
        {
            await using var scope = scopes.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var run = OperationalReconciliationRun.Start(companyId, ReconciliationTriggers.Scheduled, OperationalWindow.Lookback(to, o.LookbackDays), to, null, now);
            context.OperationalRuns.Add(run);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                continue; // a manual run is already running for the company (ux_operational_reconciliation_runs_running)
            }

            await ReconcileOperationalAsync(context, run.Id, cancellationToken);
        }
    }

    private async Task ReconcileOperationalAsync(ReportingDbContext context, Guid runId, CancellationToken cancellationToken)
    {
        if (await ClaimAsync(context, "operational_reconciliation_runs", runId, cancellationToken))
        {
            await using var runScope = scopes.CreateAsyncScope();
            await runScope.ServiceProvider.GetRequiredService<OperationalReconciliationRunner>().ExecuteAsync(runId, cancellationToken);
        }
    }

    private async Task ReconcileAsync(ReportingDbContext context, Guid runId, CancellationToken cancellationToken)
    {
        if (await ClaimAsync(context, "reconciliation_runs", runId, cancellationToken))
        {
            await using var runScope = scopes.CreateAsyncScope();
            await runScope.ServiceProvider.GetRequiredService<ReconciliationRunner>().ExecuteAsync(runId, cancellationToken);
        }
    }

    /// <summary>Conditional update: only one worker (instance) can claim a run.</summary>
    private static async Task<bool> ClaimAsync(ReportingDbContext context, string table, Guid id, CancellationToken cancellationToken) => table switch
    {
        "rebuild_runs" => await context.Database.ExecuteSqlAsync($"UPDATE reporting.rebuild_runs SET claimed_at = now() WHERE id = {id} AND claimed_at IS NULL", cancellationToken) == 1,
        "reconciliation_runs" => await context.Database.ExecuteSqlAsync($"UPDATE reporting.reconciliation_runs SET claimed_at = now() WHERE id = {id} AND claimed_at IS NULL", cancellationToken) == 1,
        "operational_reconciliation_runs" => await context.Database.ExecuteSqlAsync(
            $"UPDATE reporting.operational_reconciliation_runs SET claimed_at = now() WHERE id = {id} AND claimed_at IS NULL", cancellationToken) == 1,
        _ => throw new ArgumentOutOfRangeException(nameof(table), table, "Unknown run table."),
    };

    private async Task DeleteOldRunsAsync(CancellationToken cancellationToken)
    {
        var before = time.GetUtcNow().AddDays(-Math.Max(options.Value.RunRetentionDays, 1));
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var reconciliations = await context.ReconciliationRuns.Where(r => r.StartedAt < before && r.Status != ReconciliationOutcomes.Running).ExecuteDeleteAsync(cancellationToken);
        var rebuilds = await context.RebuildRuns.Where(r => r.RequestedAt < before && r.Status != RunStatuses.Running).ExecuteDeleteAsync(cancellationToken);
        if (reconciliations + rebuilds > 0)
        {
            LogRetention(logger, reconciliations, rebuilds);
        }

        // C11b: operational runs (their differences cascade) after Reporting:OperationalReconciliation:RunRetentionDays.
        var operationalBefore = time.GetUtcNow().AddDays(-operational.Value.RunRetentionDays);
        var operationalRuns = await context.OperationalRuns.Where(r => r.StartedAt < operationalBefore && r.Outcome != ReconciliationOutcomes.Running).ExecuteDeleteAsync(cancellationToken);
        if (operationalRuns > 0)
        {
            LogOperationalRetention(logger, operationalRuns);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A reporting run pass failed; it runs again at the next interval.")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rebuild run {RunId} was interrupted by a restart and marked failed.")]
    private static partial void LogRecovered(ILogger logger, Guid runId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reporting history retention: {Reconciliations} reconciliation run(s) and {Rebuilds} rebuild run(s) deleted.")]
    private static partial void LogRetention(ILogger logger, int reconciliations, int rebuilds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting operational re-read of company {CompanyId} could not run: {Reason}")]
    private static partial void LogResyncFailed(ILogger logger, Guid companyId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reporting history retention: {Runs} operational reconciliation run(s) deleted.")]
    private static partial void LogOperationalRetention(ILogger logger, int runs);
}

/// <summary>
/// Freshness probe (C2 D1): reads the Engine head of every live company and stores it with one atomic update, so reports
/// compute pending postings and lag without ever calling the Engine. An Engine outage leaves the last successful check
/// (<c>engine_checked_at</c>) unchanged – the screen shows how old it is, Reporting is never shown as current by default.
/// </summary>
public sealed partial class FreshnessWorker(IServiceScopeFactory scopes, IOptions<ReportingOptions> options, ILogger<FreshnessWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(options.Value.FreshnessProbeSeconds, 1)));
        do
        {
            try
            {
                await ProbeAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogProbeFailed(logger, ex.Message);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task ProbeAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var source = scope.ServiceProvider.GetRequiredService<IAccountingSource>();
        var companies = await context.Companies.AsNoTracking()
            .Where(c => c.Status == CompanyStatuses.Live || c.Status == CompanyStatuses.Rebuilding)
            .Select(c => c.OrganizationId).ToListAsync(cancellationToken);
        foreach (var companyId in companies)
        {
            EngineHead head;
            try
            {
                head = await source.GetHeadAsync(companyId, cancellationToken);
            }
            catch (DependencyUnavailableException ex)
            {
                LogProbeFailed(logger, ex.Message);
                return; // the Engine is down: every company keeps its last successful check
            }

            await context.Database.ExecuteSqlAsync($"""
                UPDATE reporting.reporting_companies
                SET engine_line_count = {head.EntryCount}, engine_last_posted_at = {head.LastPostedAt?.ToUniversalTime()}, engine_checked_at = now(),
                    pending_since = CASE WHEN {head.EntryCount} > ledger_line_count THEN COALESCE(pending_since, now()) ELSE NULL END
                WHERE organization_id = {companyId}
                """, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting freshness probe could not read the Accounting Engine: {Reason}")]
    private static partial void LogProbeFailed(ILogger logger, string reason);
}
