using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Inventory;
using Nexora.Contracts.IntegrationEvents.Purchasing;
using Nexora.Contracts.IntegrationEvents.Reporting;
using Nexora.Contracts.IntegrationEvents.Sales;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.OperationalData;
using Nexora.Reporting.Domain.Operational;
using Nexora.Reporting.Domain.Runs;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Projections;

/// <summary>
/// C12a operational load, rebuild and re-read (OperationalReports.md §1.5, task plan §2.2 step 3, R8):
/// <list type="number">
/// <item>Every feed is read page by page; each page is written in its own transaction under the company's <b>exclusive</b> operational
/// lock, every record stamped with the run (mark). Reports keep answering from the live rows; consumers wait for the page.</item>
/// <item>In one final transaction under the exclusive lock the rows the run did not see and that were written before it started are
/// deleted (sweep), the run completes and the company becomes (or stays) operational <c>Live</c>.</item>
/// <item>An owner that does not answer fails the run: nothing is swept, a load stays <c>Loading</c> (retried after
/// <c>Reporting:Operational:LoadRetrySeconds</c>), a rebuild returns to <c>Live</c>.</item>
/// </list>
/// The re-read requested by a reconciliation reads the requested feeds the same way with the shared lock and without a sweep.
/// </summary>
public sealed partial class OperationalLoader(
    ReportingDbContext context, IOperationalProjectionWriter writer, IOperationalFeeds feeds, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider time,
    IOptions<ReportingOptions> options, IOptions<OperationalProjectionOptions> operational, ILogger<OperationalLoader> logger)
{
    /// <summary>Executes a claimed <c>Running</c> operational run (<see cref="RebuildKinds.OperationalLoad"/> or <see cref="RebuildKinds.OperationalRebuild"/>).</summary>
    public async Task ExecuteAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await context.RebuildRuns.AsNoTracking().FirstAsync(r => r.Id == runId, cancellationToken);
        if (run.Status != RunStatuses.Running || !RebuildKinds.IsOperational(run.Kind))
        {
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(operational.Value.MaxRebuildMinutes));
        try
        {
            var started = run.ClaimedAt ?? time.GetUtcNow();
            var records = 0;
            foreach (var kind in OperationalRecordKinds.Records)
            {
                records += await ReadKindAsync(run.OrganizationId, kind, runId, limit.Token);
            }

            await RefreshTaxRegionsAsync(run.OrganizationId, limit.Token);
            if (options.Value.Testing.OperationalLoadPauseSeconds > 0)
            {
                // Development-only test seam (E-C12-11): a load keeps the company Loading (OR-01 observes the 503); a rebuild
                // stays Running (OR-09 observes the 409 and reports answering meanwhile).
                LogPause(logger, runId, options.Value.Testing.OperationalLoadPauseSeconds);
                await Task.Delay(TimeSpan.FromSeconds(options.Value.Testing.OperationalLoadPauseSeconds), limit.Token);
            }

            await CompleteAsync(runId, records, started, limit.Token);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var message = ex switch
            {
                DependencyUnavailableException => ex.Message,
                OperationCanceledException => $"The operational run took longer than {operational.Value.MaxRebuildMinutes} minute(s); nothing was removed.",
                _ => $"The operational run failed ({ex.GetType().Name}); nothing was removed.",
            };
            LogFailed(logger, ex, run.OrganizationId, run.Kind);
            await FailAsync(runId, message, cancellationToken);
        }
    }

    /// <summary>Marks a run failed: a rebuild returns the company to <c>Live</c> (audited), a load leaves it <c>Loading</c> for the retry.</summary>
    public async Task FailAsync(Guid runId, string message, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        if (context.Database.CurrentTransaction is not null)
        {
            await context.Database.RollbackTransactionAsync(cancellationToken);
        }

        var run = await context.RebuildRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        if (run.Status != RunStatuses.Running)
        {
            return;
        }

        run.Fail(message, time.GetUtcNow());
        if (run.Kind == RebuildKinds.OperationalRebuild)
        {
            (await context.Companies.FirstAsync(c => c.OrganizationId == run.OrganizationId, cancellationToken)).EndOperationalRebuild();
            await audit.RecordAsync(RebuildRunner.Audit(run, "reports.projection.operational-rebuild-failed", $"Operational data rebuild failed: {run.Message}", AuditOutcomes.Failed),
                cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Re-reads the requested record kinds of a live company (reconciliation drift – upsert only, no sweep) and clears the request
    /// unless a newer one arrived meanwhile.
    /// </summary>
    /// <exception cref="DependencyUnavailableException">An owner did not answer; the request stays pending.</exception>
    public async Task ResyncAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var company = await context.Companies.AsNoTracking().FirstAsync(c => c.OrganizationId == organizationId, cancellationToken);
        var startedAt = time.GetUtcNow();
        foreach (var kind in company.OperationalResyncKinds())
        {
            if (kind == OperationalRecordKinds.TaxRegions)
            {
                await RefreshTaxRegionsAsync(organizationId, cancellationToken);
                continue;
            }

            // C12b: InventoryReference expands to the four Inventory reference feeds.
            foreach (var feed in OperationalRecordKinds.Expand(kind))
            {
                await ReadKindAsync(organizationId, feed, null, cancellationToken);
            }
        }

        context.ChangeTracker.Clear();
        var tracked = await context.Companies.FirstAsync(c => c.OrganizationId == organizationId, cancellationToken);
        tracked.CompleteOperationalResync(startedAt);
        await context.SaveChangesAsync(cancellationToken);
        LogResynced(logger, organizationId, company.OperationalResyncRequested ?? string.Empty);
    }

    /// <summary>Re-reads the tax-region names (GST summary place-of-supply names) from Accounting Configuration.</summary>
    public async Task RefreshTaxRegionsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var regions = await feeds.TaxRegionsAsync(cancellationToken);
        await using var scope = await writer.BeginAsync(organizationId, false, cancellationToken);
        await scope.ReplaceTaxRegionsAsync(organizationId, regions, cancellationToken);
        await scope.CommitAsync(cancellationToken);
    }

    /// <summary>Reads one feed to the end; with a run each page is written under the exclusive lock and marked, otherwise under the shared lock.</summary>
    private async Task<int> ReadKindAsync(Guid organizationId, string kind, Guid? runId, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(options.Value.FeedPageSize, 1, 5000);
        var count = 0;
        Guid? after = null;
        while (true)
        {
            var page = await feeds.ListAsync(kind, organizationId, after, pageSize, cancellationToken);
            await using (var scope = await writer.BeginAsync(organizationId, runId is not null, cancellationToken))
            {
                foreach (var record in page.Records)
                {
                    await WriteAsync(scope, organizationId, kind, record.Json, runId, cancellationToken);
                }

                await scope.CommitAsync(cancellationToken);
            }

            count += page.Records.Count;
            if (!page.HasMore || page.LastId is null)
            {
                return count;
            }

            after = page.LastId;
        }
    }

    private static Task WriteAsync(IOperationalWriteScope scope, Guid organizationId, string kind, string json, Guid? runId, CancellationToken cancellationToken) => kind switch
    {
        OperationalRecordKinds.SalesDocuments => scope.UpsertSalesDocumentAsync(organizationId, ReportingFeedJson.Read<SalesDocumentRecordedV1>(json), runId, cancellationToken),
        OperationalRecordKinds.PurchaseDocuments => scope.UpsertPurchaseDocumentAsync(organizationId, ReportingFeedJson.Read<PurchaseDocumentRecordedV1>(json), runId, cancellationToken),
        OperationalRecordKinds.SalesOrders => scope.UpsertSalesOrderAsync(organizationId, ReportingFeedJson.Read<SalesOrderSnapshotV1>(json), runId, true, cancellationToken),
        OperationalRecordKinds.KarigarEntries => scope.UpsertKarigarEntriesAsync(organizationId, ReportingFeedJson.Read<KarigarMetalEntriesRecordedV1>(json), runId, cancellationToken),
        OperationalRecordKinds.StockMovements => scope.UpsertStockMovementsAsync(organizationId, ReportingFeedJson.Read<StockMovementRecordedV1>(json), runId, cancellationToken),
        OperationalRecordKinds.BoardRates => scope.UpsertBoardRateAsync(organizationId, ReportingFeedJson.Read<BoardRateChangedV1>(json), runId, cancellationToken),
        OperationalRecordKinds.Metals => scope.UpsertMetalAsync(organizationId, ReportingFeedJson.Read<InventoryMetalRecordV1>(json), runId, cancellationToken),
        OperationalRecordKinds.Purities => scope.UpsertPurityAsync(organizationId, ReportingFeedJson.Read<InventoryPurityRecordV1>(json), runId, cancellationToken),
        OperationalRecordKinds.Categories => scope.UpsertCategoryAsync(organizationId, ReportingFeedJson.Read<InventoryCategoryRecordV1>(json), runId, cancellationToken),
        OperationalRecordKinds.Locations => scope.UpsertLocationAsync(organizationId, ReportingFeedJson.Read<InventoryLocationRecordV1>(json), runId, cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown operational record kind."),
    };

    /// <summary>Sweep, run completed and company status in one transaction under the exclusive lock.</summary>
    private async Task CompleteAsync(Guid runId, int records, DateTimeOffset started, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        var run = await context.RebuildRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        await using var scope = await writer.BeginAsync(run.OrganizationId, true, cancellationToken);
        var removed = await scope.SweepAsync(run.OrganizationId, runId, started, cancellationToken);
        var now = time.GetUtcNow();
        run.CompleteOperational(records, removed, now);
        var company = await context.Companies.FirstAsync(c => c.OrganizationId == run.OrganizationId, cancellationToken);
        if (run.Kind == RebuildKinds.OperationalLoad)
        {
            company.CompleteOperationalLoad(now);
        }
        else
        {
            company.EndOperationalRebuild();
            await audit.RecordAsync(RebuildRunner.Audit(run, "reports.projection.operational-rebuilt",
                $"Operational data rebuilt: {records} record(s) read, {removed} removed.", AuditOutcomes.Succeeded), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        LogCompleted(logger, run.OrganizationId, run.Kind, records, removed);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Reporting {Kind} of company {CompanyId}: {Records} operational record(s) read, {Removed} removed.")]
    private static partial void LogCompleted(ILogger logger, Guid companyId, string kind, int records, int removed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting {Kind} of company {CompanyId} failed; nothing was removed.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid companyId, string kind);

    [LoggerMessage(Level = LogLevel.Information, Message = "Operational run {RunId}: Development test pause of {Seconds} s before completing the run.")]
    private static partial void LogPause(ILogger logger, Guid runId, int seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reporting operational re-read of company {CompanyId} completed ({Kinds}).")]
    private static partial void LogResynced(ILogger logger, Guid companyId, string kinds);
}
