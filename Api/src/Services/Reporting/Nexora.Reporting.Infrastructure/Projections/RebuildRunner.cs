using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NpgsqlTypes;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Ledger;
using Nexora.Reporting.Application.Runs;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Runs;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Projections;

/// <summary>
/// Shadow-and-swap run (C2 plan §3, D3) for both the initial ledger load and a manual rebuild:
/// <list type="number">
/// <item>The Engine ledger is copied page by page into the run's shadow rows (one commit per page, no long transaction);
/// normal event processing continues meanwhile on the live tables.</item>
/// <item>The <b>swap</b> runs in one transaction under the company's <b>exclusive</b> advisory lock (no consumer transaction is
/// open, none starts): every live GL row the copy does not have is verified with the Engine (<c>GetEntriesByIds</c>) – the
/// Engine's canonical row enters the shadow, a candidate the Engine does not hold is discarded (no time window); the open items are read from the Engine now – its current state is at least as new as every event already
/// applied, so the latest version is kept and damaged live rows are repaired; checksums are taken, and the live lines,
/// balances and open items are replaced; balances are rebuilt set-based from the lines.</item>
/// <item>Events still waiting in the durable queue are applied after the swap through the normal consumers: a GL row already
/// present is skipped (<c>ON CONFLICT DO NOTHING</c>, so balances never double), an open item only takes a higher version.</item>
/// </list>
/// Any failure leaves the live projection untouched (the swap transaction rolls back) and records the run as failed.
/// </summary>
public sealed partial class RebuildRunner(
    ReportingDbContext context, IAccountingSource source, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider time,
    IOptions<ReportingOptions> options, IRebuildTestHold testHold, ILogger<RebuildRunner> logger)
{
    /// <summary>Executes a run that is <c>Running</c> and claimed; returns null on success, otherwise the failure message.</summary>
    public async Task<string?> ExecuteAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await context.RebuildRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        if (run.Status != RunStatuses.Running)
        {
            return null;
        }

        var organizationId = run.OrganizationId;
        try
        {
            await LedgerSql.EnsureOpenAsync(context, cancellationToken);
            await DeleteShadowAsync(runId, cancellationToken);
            var (entries, items) = await CopyAsync(run, cancellationToken);
            if (options.Value.Testing.RebuildPauseSeconds > 0 && run.Kind == RebuildKinds.Manual)
            {
                // Development-only test seam (Q4): postings made now must survive the swap (RB-02); a test may hold the run
                // until its set-up is done (R-C4-a).
                LogPause(logger, runId, options.Value.Testing.RebuildPauseSeconds);
                await testHold.PauseAsync(runId, cancellationToken);
            }

            await SwapAsync(run, entries, items, cancellationToken);
            LogCompleted(logger, organizationId, run.Kind, entries, run.LiveRowsMerged, run.Matched ?? false);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var message = ex is Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException
                ? ex.Message
                : $"The rebuild failed ({ex.GetType().Name}); the previous reporting data is unchanged.";
            LogFailed(logger, ex, organizationId, run.Kind);
            await FailAsync(runId, message, cancellationToken);
            return message;
        }
    }

    /// <summary>Marks a run failed in a clean state: shadow rows deleted, company back to serving its live rows, audited for manual runs.</summary>
    public async Task FailAsync(Guid runId, string message, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        if (context.Database.CurrentTransaction is not null)
        {
            await context.Database.RollbackTransactionAsync(cancellationToken);
        }

        await LedgerSql.EnsureOpenAsync(context, cancellationToken);
        await DeleteShadowAsync(runId, cancellationToken);
        var run = await context.RebuildRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        if (run.Status != RunStatuses.Running)
        {
            return;
        }

        run.Fail(message, time.GetUtcNow());
        if (run.Kind == RebuildKinds.Manual)
        {
            (await context.Companies.FirstAsync(c => c.OrganizationId == run.OrganizationId, cancellationToken)).EndRebuild();
            await audit.RecordAsync(Audit(run, "reports.projection.rebuild-failed", $"Reporting rebuild failed: {run.Message}", AuditOutcomes.Failed), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<(int Entries, int Items)> CopyAsync(RebuildRun run, CancellationToken cancellationToken)
    {
        var pageSize = options.Value.FeedPageSize;
        var entries = 0;
        Guid? after = null;
        while (true)
        {
            var page = await source.GetEntriesAsync(run.OrganizationId, after, pageSize, cancellationToken);
            await InsertShadowLinesAsync(run, page.Rows, cancellationToken);
            entries += page.Rows.Count;

            if (!page.HasMore || page.LastId is null)
            {
                break;
            }

            after = page.LastId;
        }

        run.Progress(entries, 0);
        await context.SaveChangesAsync(cancellationToken);
        return (entries, 0);
    }

    /// <summary>
    /// The Engine's open items, read <b>inside the swap</b> while the exclusive lock holds every consumer back: the Engine's
    /// current state is at least as new as any open-item event already applied, so no live row needs to be trusted (a damaged
    /// live row is repaired), and changes after this read are still queued and applied after the swap by version.
    /// </summary>
    private async Task<int> CopyOpenItemsAsync(RebuildRun run, CancellationToken cancellationToken)
    {
        var items = 0;
        Guid? after = null;
        while (true)
        {
            var page = await source.GetOpenItemsAsync(run.OrganizationId, after, options.Value.FeedPageSize, cancellationToken);
            if (page.Rows.Count > 0)
            {
                await using var command = LedgerSql.Command(context, $"""
                    INSERT INTO reporting.open_items_shadow (run_id, organization_id, {LedgerSql.OpenItemColumns})
                    SELECT @run, @org, * FROM unnest(@id, @unit, @party, @account, @journal, @jnum, @kind, @side, @docref, @docdate, @duedate,
                                                     @original, @open, @status, @version)
                    ON CONFLICT DO NOTHING
                    """);
                LedgerSql.Add(command, "run", NpgsqlDbType.Uuid, run.Id);
                LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, run.OrganizationId);
                LedgerSql.AddOpenItemArrays(command, page.Rows);
                await command.ExecuteNonQueryAsync(cancellationToken);
                items += page.Rows.Count;
            }

            if (!page.HasMore || page.LastId is null)
            {
                break;
            }

            after = page.LastId;
        }

        return items;
    }

    /// <summary>C5 (E-C5-3): the Engine's allocations into the live table, inside the swap transaction (rolled back with it).</summary>
    private async Task<int> CopyAllocationsAsync(RebuildRun run, CancellationToken cancellationToken)
    {
        var count = 0;
        Guid? after = null;
        while (true)
        {
            var page = await source.GetAllocationsAsync(run.OrganizationId, after, options.Value.FeedPageSize, cancellationToken);
            if (page.Rows.Count > 0)
            {
                await using var command = LedgerSql.Command(context, $"""
                    INSERT INTO reporting.allocations (organization_id, {LedgerSql.AllocationColumns})
                    SELECT @org, * FROM unnest(@id, @party, @debit, @credit, @amount, @source, @journal, @allocated, @reversed, @version)
                    """);
                LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, run.OrganizationId);
                LedgerSql.AddAllocationArrays(command, page.Rows);
                await command.ExecuteNonQueryAsync(cancellationToken);
                count += page.Rows.Count;
            }

            if (!page.HasMore || page.LastId is null)
            {
                break;
            }

            after = page.LastId;
        }

        return count;
    }

    /// <summary>The Engine's <c>GetEntriesByIds</c> accepts at most this many ids per request.</summary>
    private const int MaxVerifyBatch = 5000;

    private async Task SwapAsync(RebuildRun run, int entries, int _, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await CompanyLocks.ExclusiveAsync(context, run.OrganizationId, cancellationToken);

        var live = await ChecksumAsync("ledger_lines", "open_items", run.OrganizationId, null, cancellationToken);

        // (a) Engine-verified merge (C2 remediation; replaces the 5-minute posted_at window). Every live GL row that the copy
        // does not have is a candidate, whatever its timestamp: a row committed after its feed page was read and already
        // applied by its event, or damaged / foreign data. The candidates are looked up in the Engine while the exclusive
        // lock holds every consumer of this company back; only the Engine's canonical rows enter the shadow, candidates the
        // Engine does not hold are discarded. A failed lookup throws and rolls the whole swap back.
        var (merged, discarded) = await MergeVerifiedCandidatesAsync(run, cancellationToken);

        // (b) Open items straight from the Engine under the lock (see CopyOpenItemsAsync).
        var items = await CopyOpenItemsAsync(run, cancellationToken);

        var rebuilt = await ChecksumAsync("ledger_lines_shadow", "open_items_shadow", run.OrganizationId, run.Id, cancellationToken);

        // (c) Replace the live projection in this transaction; balances set-based from the new lines.
        await ExecuteAsync("DELETE FROM reporting.ledger_lines WHERE organization_id = @org", run, cancellationToken);
        await ExecuteAsync("DELETE FROM reporting.period_balances WHERE organization_id = @org", run, cancellationToken);
        await ExecuteAsync("DELETE FROM reporting.open_items WHERE organization_id = @org", run, cancellationToken);
        await ExecuteAsync($"""
            INSERT INTO reporting.ledger_lines (organization_id, {LedgerSql.LineColumns})
            SELECT organization_id, {LedgerSql.LineColumns} FROM reporting.ledger_lines_shadow WHERE run_id = @run
            """, run, cancellationToken);
        await ExecuteAsync("""
            INSERT INTO reporting.period_balances (organization_id, ledger_account_id, period_id, organization_unit_id, journal_class, year_id, debit_total, credit_total)
            SELECT organization_id, ledger_account_id, period_id, organization_unit_id, journal_class, year_id, sum(debit), sum(credit)
            FROM reporting.ledger_lines WHERE organization_id = @org
            GROUP BY organization_id, ledger_account_id, period_id, organization_unit_id, journal_class, year_id
            """, run, cancellationToken);
        await ExecuteAsync($"""
            INSERT INTO reporting.open_items (organization_id, {LedgerSql.OpenItemColumns})
            SELECT organization_id, {LedgerSql.OpenItemColumns} FROM reporting.open_items_shadow WHERE run_id = @run
            """, run, cancellationToken);
        // (b2) C5 (E-C5-3): the allocation history straight from the Engine under the same lock (as the open items);
        // allocation events still queued are applied afterwards by version.
        await ExecuteAsync("DELETE FROM reporting.allocations WHERE organization_id = @org", run, cancellationToken);
        var allocations = await CopyAllocationsAsync(run, cancellationToken);

        // C5 (Z3): the rows now carry the journal header details and the allocations are loaded – registers ready.
        await ExecuteAsync("""
            UPDATE reporting.reporting_companies
            SET ledger_line_count = (SELECT count(*) FROM reporting.ledger_lines WHERE organization_id = @org),
                last_posted_at = (SELECT max(posted_at) FROM reporting.ledger_lines WHERE organization_id = @org),
                registers_ready_at = now()
            WHERE organization_id = @org
            """, run, cancellationToken);
        await DeleteShadowAsync(run.Id, cancellationToken);

        // (d) Run outcome, company status and audit in the same transaction (outbox).
        run.Progress(entries, items);
        run.Complete(merged, live, rebuilt, string.Equals(live, rebuilt, StringComparison.Ordinal), time.GetUtcNow());
        if (run.Kind == RebuildKinds.Manual)
        {
            (await context.Companies.FirstAsync(c => c.OrganizationId == run.OrganizationId, cancellationToken)).EndRebuild();
            await audit.RecordAsync(Audit(run, "reports.projection.rebuilt",
                $"Reporting data rebuilt from the Accounting Engine: {entries} GL rows, {items} open items, {allocations} allocations, {merged} rows posted during the copy (verified with the Engine), {discarded} live rows not held by the Engine discarded; live and rebuilt checksums {(run.Matched == true ? "matched" : "differed")}.",
                AuditOutcomes.Succeeded), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        // The outbox unit of work commits the open transaction when it flushes (same as the Engine's posting transaction):
        // commit here only if it is still open.
        if (context.Database.CurrentTransaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Live GL rows missing from the shadow, verified with the Engine in batches of at most <see cref="MaxVerifyBatch"/> ids;
    /// returns the number of canonical rows added and the number of candidates the Engine does not hold.
    /// </summary>
    private async Task<(int Merged, int Discarded)> MergeVerifiedCandidatesAsync(RebuildRun run, CancellationToken cancellationToken)
    {
        var candidates = new List<Guid>();
        await using (var command = LedgerSql.Command(context, """
            SELECT l.gl_entry_id FROM reporting.ledger_lines l
            WHERE l.organization_id = @org
              AND NOT EXISTS (SELECT 1 FROM reporting.ledger_lines_shadow s WHERE s.run_id = @run AND s.gl_entry_id = l.gl_entry_id)
            ORDER BY l.gl_entry_id
            """))
        {
            LedgerSql.Add(command, "run", NpgsqlDbType.Uuid, run.Id);
            LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, run.OrganizationId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                candidates.Add(reader.GetGuid(0));
            }
        }

        var merged = 0;
        foreach (var batch in candidates.Chunk(Math.Min(MaxVerifyBatch, options.Value.FeedPageSize)))
        {
            var canonical = await source.GetEntriesByIdsAsync(run.OrganizationId, batch, cancellationToken);
            merged += await InsertShadowLinesAsync(run, canonical, cancellationToken);
        }

        if (candidates.Count > 0)
        {
            LogVerified(logger, run.Id, candidates.Count, merged, candidates.Count - merged);
        }

        return (merged, candidates.Count - merged);
    }

    private async Task<int> InsertShadowLinesAsync(RebuildRun run, IReadOnlyList<LedgerRow> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return 0;
        }

        await using var command = LedgerSql.Command(context, $"""
            INSERT INTO reporting.ledger_lines_shadow (run_id, organization_id, {LedgerSql.LineColumns})
            SELECT @run, @org, {LedgerSql.LineColumns} FROM ({LedgerSql.LineInput}) input
            ON CONFLICT DO NOTHING
            """);
        LedgerSql.Add(command, "run", NpgsqlDbType.Uuid, run.Id);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, run.OrganizationId);
        LedgerSql.AddLineArrays(command, rows);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Order-independent checksum per period (rows, Σ debit, Σ credit, XOR of the GL-id hashes) and of the open items (count,
    /// Σ open amount, Σ version), as canonical JSON text.
    /// </summary>
    private async Task<string> ChecksumAsync(string lines, string openItems, Guid organizationId, Guid? runId, CancellationToken cancellationToken)
    {
        var filter = runId is null ? "organization_id = @org" : "organization_id = @org AND run_id = @run";
        await using var command = LedgerSql.Command(context, $"""
            SELECT jsonb_build_object(
              'periods', COALESCE((SELECT jsonb_agg(jsonb_build_array(period_id, n, d, c, h) ORDER BY period_id)
                                   FROM (SELECT period_id, count(*) AS n, sum(debit) AS d, sum(credit) AS c, bit_xor(hashtextextended(gl_entry_id::text, 0)) AS h
                                         FROM reporting.{lines} WHERE {filter} GROUP BY period_id) p), '[]'::jsonb),
              'openItems', (SELECT jsonb_build_array(count(*), COALESCE(sum(open_amount), 0), COALESCE(sum(version), 0)) FROM reporting.{openItems} WHERE {filter})
            )::text
            """);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, organizationId);
        LedgerSql.Add(command, "run", NpgsqlDbType.Uuid, runId);
        return Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private async Task<int> ExecuteAsync(string sql, RebuildRun run, CancellationToken cancellationToken)
    {
        await using var command = LedgerSql.Command(context, sql);
        LedgerSql.Add(command, "run", NpgsqlDbType.Uuid, run.Id);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, run.OrganizationId);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task DeleteShadowAsync(Guid runId, CancellationToken cancellationToken)
    {
        await using var lines = LedgerSql.Command(context, "DELETE FROM reporting.ledger_lines_shadow WHERE run_id = @run");
        LedgerSql.Add(lines, "run", NpgsqlDbType.Uuid, runId);
        await lines.ExecuteNonQueryAsync(cancellationToken);
        await using var items = LedgerSql.Command(context, "DELETE FROM reporting.open_items_shadow WHERE run_id = @run");
        LedgerSql.Add(items, "run", NpgsqlDbType.Uuid, runId);
        await items.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static AuditEntry Audit(RebuildRun run, string action, string summary, string outcome) => new()
    {
        Category = AuditCategories.Report,
        Action = action,
        Outcome = outcome,
        Summary = summary,
        EntityType = "ReportingRebuildRun",
        EntityId = run.Id.ToString(),
        OrganizationId = run.OrganizationId,
        UserId = run.RequestedByUserId?.ToString(),
        Metadata = new Dictionary<string, object?> { ["kind"] = run.Kind, ["reason"] = run.Reason },
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Reporting {Kind} of company {CompanyId}: {Entries} GL rows, {Merged} posted during the copy, checksums matched: {Matched}.")]
    private static partial void LogCompleted(ILogger logger, Guid companyId, string kind, int entries, int merged, bool matched);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting {Kind} of company {CompanyId} failed; the live projection is unchanged.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid companyId, string kind);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rebuild run {RunId}: Development test pause of {Seconds} s before the swap.")]
    private static partial void LogPause(ILogger logger, Guid runId, int seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rebuild run {RunId}: {Candidates} live GL rows missing from the copy verified with the Engine: {Merged} kept (canonical Engine rows), {Discarded} discarded.")]
    private static partial void LogVerified(ILogger logger, Guid runId, int candidates, int merged, int discarded);
}
