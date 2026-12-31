using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Application.Operational;

/// <summary>Error codes of the operational reconciliation (OperationalAccountingEvents.md §3.1, OR-R5, OR-R6).</summary>
public static class OperationalErrors
{
    public const string Running = "reconciliation.running";
    public const string AccountsMissing = "reconciliation.accounts_missing";
    public const string AccountsAmbiguous = "reconciliation.accounts_ambiguous";
    public const string DependencyUnavailable = "dependency_unavailable";
    public const string WindowInvalid = "reconciliation.window_invalid";
    public const string UnexpectedFailure = "reconciliation.unexpected_error";
}

/// <summary>The stock / payable configuration cannot be read: the run fails with the reason, no drift is claimed.</summary>
public sealed class OperationalConfigurationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Reads everything one pass compares (OperationalAccountingEvents.md §3.3 step 2): source events of the three services joined
/// with the Engine by event id (Engine rows looked up by id, so a document dated at the edge of the window is never claimed
/// missing), Engine journals of the modules the modules do not know, totals, balances, open items and stock legs.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OperationalPassReader(IOperationalSources sources, IOperationalRunStore store)
{
    /// <summary>Ids per by-id request (the contracts' server maximum).</summary>
    public const int IdBatch = 5000;

    public async Task<OperationalPassData> ReadAsync(Guid org, DateOnly from, DateOnly to, OperationalAccounts accounts, DateTimeOffset pendingBefore, CancellationToken ct)
    {
        var sets = new Dictionary<string, SourceEventSet>(StringComparer.Ordinal);
        foreach (var module in SourceModules.All)
        {
            sets[module] = await sources.SourceEventsAsync(module, org, from, to, ct);
        }

        var known = sets.Values.SelectMany(s => s.Events).Select(e => e.EventId).ToHashSet();
        var engineById = new Dictionary<Guid, EngineEventFact>();
        foreach (var batch in known.Chunk(IdBatch))
        {
            foreach (var row in await sources.EngineEventsByIdsAsync(org, batch, ct))
            {
                engineById[row.SourceEventId] = row;
            }
        }

        var window = await sources.EngineEventsAsync(org, SourceModules.All, from, to, ct);
        var orphans = await OrphansAsync(org, window.Events.Where(e => !known.Contains(e.SourceEventId) && e.Outcome == "Posted" && e.JournalId is not null && !e.JournalReversed).ToList(), ct);
        var legs = new Dictionary<string, IReadOnlyList<StockLegFact>>(StringComparer.Ordinal);
        foreach (var module in SourceModules.WithStockLegs)
        {
            legs[module] = await sources.StockLegsAsync(module, org, pendingBefore, ct);
        }

        var openItems = await sources.VerifyOpenItemsAsync(org, ct);
        return new OperationalPassData(sets, engineById, orphans, window.Duplicates, await sources.StockTotalsAsync(org, ct), await sources.JobWorkAsync(org, ct),
            await sources.AccountBalancesAsync(org, accounts.All, ct), openItems, await store.AccountsAsync(org, openItems.Select(o => o.LedgerAccountId).ToList(), ct), legs,
            await sources.CustomerMetalAsync(org, ct));
    }

    /// <summary>Engine journals of a module whose event the module does not know – asked by id, so an edge-of-window date is not an orphan.</summary>
    private async Task<List<EngineEventFact>> OrphansAsync(Guid org, List<EngineEventFact> candidates, CancellationToken ct)
    {
        var orphans = new List<EngineEventFact>();
        foreach (var module in candidates.GroupBy(c => c.SourceModule, StringComparer.Ordinal))
        {
            var knownByModule = new HashSet<Guid>();
            foreach (var batch in module.Select(c => c.SourceEventId).Chunk(IdBatch))
            {
                knownByModule.UnionWith((await sources.SourceEventsByIdsAsync(module.Key, org, batch, ct)).Select(e => e.EventId));
            }

            orphans.AddRange(module.Where(c => !knownByModule.Contains(c.SourceEventId)));
        }

        return orphans;
    }
}

/// <summary>
/// Executes a claimed operational reconciliation run (OperationalAccountingEvents.md §3.3): reads the stock / payable / accrual
/// accounts, compares twice <c>GraceSeconds</c> apart and keeps the differences present in both passes (information rows from
/// the second), stores at most <c>MaxDifferences</c> rows, sets the outcome and audits (OR-R7). A source outage or an unreadable
/// configuration fails the run without differences (OR-R5). Reporting reads only (OR-R9).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class OperationalReconciliationRunner(
    IOperationalSources sources, OperationalPassReader reader, IOperationalRunStore store, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider time,
    IOptions<OperationalReconciliationOptions> options, ILogger<OperationalReconciliationRunner> logger)
{
    public const string AuditAction = "reports.operational-reconciliation.completed";

    public async Task ExecuteAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await store.TrackAsync(runId, cancellationToken);
        if (run is null || run.Outcome != ReconciliationOutcomes.Running)
        {
            return;
        }

        try
        {
            var accounts = await AccountsAsync(run.OrganizationId, cancellationToken);
            var final = await PassAsync(run, accounts, cancellationToken);
            if (final.Findings.Any(f => !f.Information))
            {
                // In-flight work is not drift (OR-R3): compare again after the grace period, keep what still differs.
                await Task.Delay(TimeSpan.FromSeconds(options.Value.GraceSeconds), time, cancellationToken);
                var firstKeys = final.Findings.Where(f => !f.Information).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
                var second = await PassAsync(run, accounts, cancellationToken);
                final = second with { Findings = second.Findings.Where(f => f.Information || firstKeys.Contains(f.Key)).ToList() };
            }

            await FinishAsync(run, final, cancellationToken);
        }
        catch (DependencyUnavailableException ex)
        {
            await FailAsync(runId, $"{OperationalErrors.DependencyUnavailable}: {ex.Message}", cancellationToken);
        }
        catch (OperationalConfigurationException ex)
        {
            await FailAsync(runId, $"{ex.Code}: {ex.Message}", cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Any other failure ends the run Failed instead of leaving it Running until a restart (the one-Running rule would
            // refuse every later run of the company). The reason names the exception type only, never data values (as E-C13-3).
            LogUnexpected(logger, ex, run.OrganizationId, runId);
            await FailAsync(runId, $"{OperationalErrors.UnexpectedFailure}: The reconciliation failed ({ex.GetType().Name}); no difference was recorded.", cancellationToken);
        }
    }

    /// <summary>The run could not complete: no differences, no drift claimed; audited when manual and for every scheduled failure (OR-R7).</summary>
    public async Task FailAsync(Guid runId, string reason, CancellationToken cancellationToken)
    {
        store.Reset();
        var run = await store.TrackAsync(runId, cancellationToken);
        if (run is null || run.Outcome != ReconciliationOutcomes.Running)
        {
            return;
        }

        run.Fail(reason, time.GetUtcNow());
        await audit.RecordAsync(Audit(run, $"Operational reconciliation could not run: {run.FailureReason}", AuditOutcomes.Failed), cancellationToken);
        LogFailed(logger, run.OrganizationId, run.Id, run.FailureReason ?? string.Empty);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<OperationalAccounts> AccountsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var o = options.Value;
        var (stockSlots, payableSlots, accrualSlots) = (OperationalSlot.ParseAll(o.StockComponents), OperationalSlot.ParseAll(o.MetalPayableComponents), OperationalSlot.ParseAll(o.AccrualComponents));
        var (customerSlots, oldGoldStockSlots) = (OperationalSlot.ParseAll(o.CustomerMetalPayableComponents), OperationalSlot.ParseAll(o.OldGoldStockComponents));
        var targets = (await sources.TargetsAsync(organizationId,
                stockSlots.Concat(payableSlots).Concat(accrualSlots).Concat(customerSlots).Concat(oldGoldStockSlots).Distinct().ToList(), cancellationToken))
            .ToDictionary(t => t.Slot);
        var missing = stockSlots.Concat(payableSlots).Where(s => !targets.TryGetValue(s, out var t) || t.Accounts.Count == 0).ToList();
        if (missing.Count > 0)
        {
            throw new OperationalConfigurationException(OperationalErrors.AccountsMissing,
                $"{missing.Count} stock / metal payable component(s) have no fixed account in the company's mapping rules (e.g. {string.Join("; ", missing.Take(5))}).");
        }

        IReadOnlyCollection<Guid> Accounts(IEnumerable<OperationalSlot> slots) => slots.SelectMany(s => targets.TryGetValue(s, out var t) ? t.Accounts : []).Select(a => a.LedgerAccountId).Distinct().ToList();
        var codes = targets.Values.SelectMany(t => t.Accounts).GroupBy(a => a.LedgerAccountId).ToDictionary(g => g.Key, g => g.First().AccountCode);
        var (stock, payable) = (Accounts(stockSlots.Concat(oldGoldStockSlots)), Accounts(payableSlots));
        var both = stock.Intersect(payable).ToList();
        if (both.Count > 0)
        {
            throw new OperationalConfigurationException(OperationalErrors.AccountsAmbiguous,
                $"Account(s) {string.Join(", ", both.Select(b => codes.GetValueOrDefault(b) ?? b.ToString()))} are mapped both as stock and as metal payable.");
        }

        var customer = Accounts(customerSlots);
        var shared = customer.Intersect(stock.Concat(payable)).ToList();
        if (shared.Count > 0)
        {
            throw new OperationalConfigurationException(OperationalErrors.AccountsAmbiguous,
                $"Account(s) {string.Join(", ", shared.Select(b => codes.GetValueOrDefault(b) ?? b.ToString()))} are mapped both as old gold payable and as stock or metal payable.");
        }

        // G3-C14b item 2: an old-gold slot without an active rule is never Matched – check C reports it (the run itself goes on).
        var unmapped = customerSlots.Concat(oldGoldStockSlots).Where(s => !targets.TryGetValue(s, out var t) || !t.Accounts.Any(a => a.Active)).Select(s => s.ToString()).ToList();
        return new OperationalAccounts(stock, payable, Accounts(accrualSlots), codes, customer, unmapped, customerSlots.Concat(oldGoldStockSlots).Distinct().Count());
    }

    private async Task<PassResult> PassAsync(OperationalReconciliationRun run, OperationalAccounts accounts, CancellationToken cancellationToken)
    {
        var pendingBefore = time.GetUtcNow().AddSeconds(-options.Value.PendingAgeSeconds);
        var data = await reader.ReadAsync(run.OrganizationId, run.WindowFrom, run.WindowTo, accounts, pendingBefore, cancellationToken);
        var (documents, counts) = DocumentCheck.Run(data, pendingBefore);
        var (stock, stockExpected, stockGl) = StockCheck.Run(data, accounts);
        var (payable, payableExpected, payableGl) = PayableCheck.Run(data, accounts);
        var (accrual, unbilled, accrualGl) = AccrualCheck.Run(data, accounts);
        var (customer, customerExpected, customerGl, customerApplicable) = CustomerMetalCheck.Run(data, accounts);
        var findings = documents.Concat(stock).Concat(payable).Concat(customer).Concat(OpenItemCheck.Run(data)).Concat(StockLegCheck.Run(data)).Concat(accrual).ToList();
        return new PassResult(findings, counts, stockExpected, stockGl, payableExpected, payableGl, unbilled, accrualGl, customerExpected, customerGl, customerApplicable);
    }

    private async Task FinishAsync(OperationalReconciliationRun run, PassResult final, CancellationToken cancellationToken)
    {
        int Count(string check) => final.Findings.Count(f => !f.Information && f.Values.CheckCode == check);
        var ordered = final.Findings.OrderBy(f => f.Information).ThenBy(f => OperationalChecks.All.ToList().IndexOf(f.Values.CheckCode)).ToList();
        var max = options.Value.MaxDifferences;
        var seq = 0;
        foreach (var finding in ordered.Take(max))
        {
            store.Add(OperationalReconciliationDifference.Create(run.Id, ++seq, finding.Values));
        }

        run.Finish(new OperationalRunSummary(final.Counts.Checked, Count(OperationalChecks.Documents), Count(OperationalChecks.Stock), Count(OperationalChecks.Payable),
            Count(OperationalChecks.OpenItems), Count(OperationalChecks.StockLegs), final.StockExpected, final.StockGl, final.PayableExpected, final.PayableGl, final.Unbilled,
            final.AccrualGl, final.Counts.OpenExceptions, final.Counts.Pending, ordered.Count > max, Count(OperationalChecks.CustomerMetal), final.CustomerMetalExpected,
            final.CustomerMetalGl, final.CustomerMetalApplicable), time.GetUtcNow());
        if (run.Trigger == ReconciliationTriggers.Manual || run.Outcome != ReconciliationOutcomes.Matched)
        {
            await audit.RecordAsync(Audit(run, run.Outcome == ReconciliationOutcomes.Matched
                ? $"Operational reconciliation matched ({run.DocumentsChecked} source documents checked)."
                : $"Operational reconciliation found differences: documents {run.DifferencesDocuments}, stock {run.DifferencesStock}, metal payable {run.DifferencesPayable}, old gold payable {run.DifferencesCustomerMetal}, open items {run.DifferencesOpenItems}, stock legs {run.DifferencesStockLegs}.",
                AuditOutcomes.Succeeded), cancellationToken);
        }

        if (run.Outcome == ReconciliationOutcomes.Drift)
        {
            LogDrift(logger, run.OrganizationId, run.Id, run.DifferencesDocuments + run.DifferencesStock + run.DifferencesPayable + run.DifferencesCustomerMetal + run.DifferencesOpenItems
                + run.DifferencesStockLegs);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private static AuditEntry Audit(OperationalReconciliationRun run, string summary, string outcome) => new()
    {
        Category = AuditCategories.Report,
        Action = AuditAction,
        Outcome = outcome,
        Summary = summary,
        EntityType = "OperationalReconciliationRun",
        EntityId = run.Id.ToString(),
        OrganizationId = run.OrganizationId,
        UserId = run.RequestedBy,
        Metadata = new Dictionary<string, object?>
        {
            ["trigger"] = run.Trigger, ["outcome"] = run.Outcome, ["windowFrom"] = run.WindowFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["windowTo"] = run.WindowTo.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), ["documents"] = run.DifferencesDocuments,
            ["stock"] = run.DifferencesStock, ["payable"] = run.DifferencesPayable, ["customerMetal"] = run.DifferencesCustomerMetal, ["openItems"] = run.DifferencesOpenItems, ["stockLegs"] = run.DifferencesStockLegs,
            ["openExceptions"] = run.OpenExceptions, ["pendingEvents"] = run.PendingEvents, ["truncated"] = run.Truncated,
        },
    };

    private sealed record PassResult(
        List<OperationalFinding> Findings, DocumentCounts Counts, decimal StockExpected, decimal StockGl, decimal PayableExpected, decimal PayableGl, decimal Unbilled, decimal? AccrualGl,
        decimal CustomerMetalExpected, decimal CustomerMetalGl, bool CustomerMetalApplicable);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operational reconciliation drift for company {CompanyId} (run {RunId}): {Differences} difference(s).")]
    private static partial void LogDrift(ILogger logger, Guid companyId, Guid runId, int differences);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operational reconciliation for company {CompanyId} (run {RunId}) failed: {Reason}")]
    private static partial void LogFailed(ILogger logger, Guid companyId, Guid runId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Operational reconciliation of company {CompanyId} failed unexpectedly (run {RunId}).")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, Guid companyId, Guid runId);
}
