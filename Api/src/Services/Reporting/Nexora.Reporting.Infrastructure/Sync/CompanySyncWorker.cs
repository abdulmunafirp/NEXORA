using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;
using Microsoft.EntityFrameworkCore;
using Nexora.Reporting.Application.Sync;
using Nexora.Reporting.Domain.Runs;
using Nexora.Reporting.Infrastructure.Persistence;
using Nexora.Reporting.Infrastructure.Projections;

namespace Nexora.Reporting.Infrastructure.Sync;

/// <summary>
/// Loads new companies and serves sync requests (ReportingProjections.md §1.1 steps 6–7). Each company is handled in its own
/// scope and transaction while its row is locked (<c>FOR UPDATE SKIP LOCKED</c>), so several instances never work on the same
/// company and a consumer that changes the row meanwhile waits and retries. Nothing half-loaded is committed: a dependency
/// outage rolls the attempt back, the company stays <c>Loading</c> (or keeps its sync request) and is retried after
/// <see cref="ReportingOptions.LoadRetrySeconds"/>.
/// </summary>
public sealed partial class CompanySyncWorker(IServiceScopeFactory scopes, IOptions<ReportingOptions> options, TimeProvider time, ILogger<CompanySyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(options.Value.SyncIntervalSeconds, 1)));
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogTickFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One pass over every company that needs work now.</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<IReportingStore>().ListCompaniesNeedingSyncAsync(time.GetUtcNow(), cancellationToken);
        }

        foreach (var companyId in due)
        {
            await SyncCompanyAsync(companyId, cancellationToken);
        }
    }

    private async Task SyncCompanyAsync(Guid companyId, CancellationToken cancellationToken)
    {
        string? failure = null;
        var load = false;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IReportingStore>();
            if (await store.TryLockCompanyAsync(companyId, cancellationToken) is not { } locked)
            {
                return; // another instance is working on it
            }

            await using var transaction = locked.Transaction;
            var company = locked.Company;
            load = company.NeedsLoad;
            var synchronizer = scope.ServiceProvider.GetRequiredService<CompanySynchronizer>();
            try
            {
                var now = time.GetUtcNow();
                if (load)
                {
                    await synchronizer.LoadAsync(company, now, cancellationToken);
                }
                else if (company.HasSyncRequest)
                {
                    await synchronizer.SyncAsync(company, now, cancellationToken);
                    if (options.Value.Testing.SyncPauseSeconds > 0)
                    {
                        // Development-only test seam (C2 follow-up X13, RS-02): the source has been read, the row lock is held.
                        LogSyncPause(logger, companyId, options.Value.Testing.SyncPauseSeconds);
                        await Task.Delay(TimeSpan.FromSeconds(options.Value.Testing.SyncPauseSeconds), cancellationToken);
                    }
                }
                else
                {
                    return;
                }

                await transaction.CommitAsync(cancellationToken);
                if (!load)
                {
                    LogSynced(logger, companyId, "synchronised");
                }
            }
            catch (DependencyUnavailableException ex)
            {
                failure = ex.Message; // the transaction is rolled back on dispose
            }
        }

        // C2: after the reference data, the ledger is loaded by the shared shadow-and-swap run (D3); only then is the company Live.
        if (load && failure is null)
        {
            failure = await LoadLedgerAsync(companyId, cancellationToken);
        }

        if (failure is not null)
        {
            await RecordFailureAsync(companyId, load, failure, cancellationToken);
        }
    }

    /// <summary>Initial ledger load: an <c>InitialLoad</c> run executed here; the company becomes <c>Live</c> when it completes.</summary>
    private async Task<string?> LoadLedgerAsync(Guid companyId, CancellationToken cancellationToken)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var run = RebuildRun.Request(companyId, RebuildKinds.InitialLoad, reason: null, userId: null, time.GetUtcNow());
            run.Claim(time.GetUtcNow());
            context.RebuildRuns.Add(run);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                return "Another reporting run of this company is still running; the load is retried.";
            }

            var failure = await scope.ServiceProvider.GetRequiredService<RebuildRunner>().ExecuteAsync(run.Id, cancellationToken);
            if (failure is not null)
            {
                return failure;
            }
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IReportingStore>();
            if (await store.TryLockCompanyAsync(companyId, cancellationToken) is { } locked)
            {
                await using var transaction = locked.Transaction;
                locked.Company.CompleteLoad(time.GetUtcNow());
                await transaction.CommitAsync(cancellationToken);
                LogSynced(logger, companyId, "loaded (reference data and ledger)");
            }
        }

        return null;
    }

    /// <summary>In a fresh scope (the failed attempt's tracked changes are discarded): retry time and message on the company.</summary>
    private async Task RecordFailureAsync(Guid companyId, bool load, string message, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IReportingStore>();
        if (await store.TryLockCompanyAsync(companyId, cancellationToken) is not { } locked)
        {
            return;
        }

        await using var transaction = locked.Transaction;
        var retryAt = time.GetUtcNow().AddSeconds(options.Value.LoadRetrySeconds);
        if (load)
        {
            locked.Company.StartLoad(time.GetUtcNow());
            locked.Company.FailLoad(message, retryAt);
        }
        else
        {
            locked.Company.FailSync(message, retryAt);
        }

        await transaction.CommitAsync(cancellationToken);
        LogFailed(logger, companyId, message, retryAt);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Reporting company {CompanyId} {Outcome}.")]
    private static partial void LogSynced(ILogger logger, Guid companyId, string outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting company {CompanyId} could not be synchronised: {Reason}. Next attempt at {RetryAt}.")]
    private static partial void LogFailed(ILogger logger, Guid companyId, string reason, DateTimeOffset retryAt);

    [LoggerMessage(Level = LogLevel.Error, Message = "The reporting sync pass failed; it runs again at the next interval.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reporting company {CompanyId}: Development test pause of {Seconds} s before the re-read commits.")]
    private static partial void LogSyncPause(ILogger logger, Guid companyId, int seconds);
}
