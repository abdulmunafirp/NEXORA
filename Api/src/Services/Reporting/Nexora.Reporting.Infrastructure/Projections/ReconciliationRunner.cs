using System.Data.Common;
using System.Globalization;
using Nexora.BuildingBlocks.Application.Reporting;
using Nexora.Reporting.Application.OperationalData;
using Nexora.Reporting.Domain.Operational;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NpgsqlTypes;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Runs;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Projections;

/// <summary>
/// Engine ↔ Reporting reconciliation (C2 plan §4): balances per account × branch × period (Reporting summed over the three
/// journal classes), the GL row count, and every open item (id, version, open amount, status – D4). Differences are compared
/// again after the grace period; only persistent ones are drift. An Engine outage fails the run without claiming drift.
/// The ledger is never repaired automatically (Q2): the status screen shows the differences and an authorised user may
/// rebuild. X13 Plan 1: reference rows (chart, calendar, parties) are compared too; persistent reference drift requests the
/// matching re-read of the owning service (approved by the user; not a rebuild).
/// </summary>
public sealed partial class ReconciliationRunner(
    ReportingDbContext context, IAccountingSource source, IOrganizationSource organizationSource, IAuditPublisher audit, IUnitOfWork unitOfWork, TimeProvider time,
    IOptions<ReportingOptions> options, ILogger<ReconciliationRunner> logger, IOperationalFeeds operationalFeeds, OperationalLoader operationalLoader)
{
    /// <summary>Executes a claimed <c>Running</c> run.</summary>
    public async Task ExecuteAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await context.ReconciliationRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        if (run.Status != ReconciliationOutcomes.Running)
        {
            return;
        }

        try
        {
            await LedgerSql.EnsureOpenAsync(context, cancellationToken);
            var first = await CompareAsync(run.OrganizationId, cancellationToken);
            var final = first;
            if (first.Differences.Count > 0)
            {
                // Postings in flight are not drift: compare again after the grace period, keep what still differs.
                await Task.Delay(TimeSpan.FromSeconds(options.Value.ReconciliationGraceSeconds), cancellationToken);
                var second = await CompareAsync(run.OrganizationId, cancellationToken);
                var firstKeys = first.Differences.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
                final = second with { Differences = second.Differences.Where(d => firstKeys.Contains(d.Key)).ToList() };
            }

            var seq = 0;
            foreach (var difference in final.Differences.Take(options.Value.ReconciliationMaxDifferences))
            {
                context.ReconciliationDifferences.Add(difference.Create(run.Id, ++seq));
            }

            var now = time.GetUtcNow();
            run.Finish(final.KeysCompared, final.Differences.Count, final.EngineEntries, final.ReportingEntries, now);
            var company = await context.Companies.FirstAsync(c => c.OrganizationId == run.OrganizationId, cancellationToken);
            company.RecordReconciliation(run.Status == ReconciliationOutcomes.Matched ? ReconciliationStatuses.Matched : ReconciliationStatuses.Drift, now);

            // X13 Plan 1 (approved): persistent reference drift requests the matching re-read – a re-read of the owning
            // service's current state, not a ledger rebuild (Q2 unchanged). The next reconciliation confirms the repair.
            var resyncs = final.Differences.Select(d => d.Resync).OfType<string>().ToHashSet(StringComparer.Ordinal);
            if (resyncs.Contains(Resyncs.Chart))
            {
                company.RequestChartSync(now);
            }

            if (resyncs.Contains(Resyncs.Calendar))
            {
                company.RequestCalendarSync(now);
            }

            if (resyncs.Contains(Resyncs.Parties))
            {
                company.RequestPartySync(now);
            }

            if (resyncs.Contains(Resyncs.Organizations))
            {
                company.RequestOrganizationSync(now);
            }

            // C12a (R24): persistent operational drift requests the re-read of the affected record kinds (upsert only); rows held only in
            // Reporting stay reported until an operational rebuild removes them.
            var operationalKinds = resyncs.Where(r => r.StartsWith(Resyncs.OperationalPrefix, StringComparison.Ordinal)).Select(r => r[Resyncs.OperationalPrefix.Length..]).ToList();
            if (operationalKinds.Count > 0)
            {
                company.RequestOperationalResync(operationalKinds, now);
            }

            if (resyncs.Count > 0)
            {
                LogResync(logger, run.OrganizationId, string.Join(", ", resyncs.Order(StringComparer.Ordinal)), run.Id);
            }
            if (run.Status == ReconciliationOutcomes.Drift || run.Trigger == ReconciliationTriggers.Manual)
            {
                await audit.RecordAsync(Audit(run, run.Status == ReconciliationOutcomes.Drift
                    ? $"Reporting reconciliation found {run.Differences} persistent difference(s) with the Accounting Engine ({run.KeysCompared} keys compared)."
                    : $"Reporting reconciliation matched the Accounting Engine ({run.KeysCompared} keys compared).", AuditOutcomes.Succeeded), cancellationToken);
            }

            if (run.Status == ReconciliationOutcomes.Drift)
            {
                LogDrift(logger, run.OrganizationId, run.Differences, run.Id);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DependencyUnavailableException ex)
        {
            await FailAsync(runId, ex.Message, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // C13 (E-C13-3): any other failure ends the run Failed instead of leaving it Running until a restart (the one-Running index
            // would refuse every later run of the company). The reason names the exception type only, never data values.
            LogUnexpected(logger, ex, run.OrganizationId, runId);
            await FailAsync(runId, $"{UnexpectedFailure}: The reconciliation failed ({ex.GetType().Name}); no difference was recorded.", cancellationToken);
        }
    }

    /// <summary>Reason code of a run stopped by an error other than an unavailable dependency (C13).</summary>
    public const string UnexpectedFailure = "reconciliation.unexpected_error";

    /// <summary>The Engine could not answer (or the service restarted): the run fails, no drift is claimed, the company status stays.</summary>
    public async Task FailAsync(Guid runId, string message, CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();
        var run = await context.ReconciliationRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        if (run.Status != ReconciliationOutcomes.Running)
        {
            return;
        }

        run.Fail(message, time.GetUtcNow());
        if (run.Trigger == ReconciliationTriggers.Manual)
        {
            await audit.RecordAsync(Audit(run, $"Reporting reconciliation could not run: {run.Message}", AuditOutcomes.Failed), cancellationToken);
        }

        LogFailed(logger, run.OrganizationId, run.Message ?? string.Empty);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<Comparison> CompareAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var head = await source.GetHeadAsync(organizationId, cancellationToken);
        var engineBalances = await source.GetBalancesAsync(organizationId, cancellationToken);
        var engineItems = new List<Application.Ledger.OpenItemRow>();
        Guid? after = null;
        while (true)
        {
            var page = await source.GetOpenItemsAsync(organizationId, after, options.Value.FeedPageSize, cancellationToken);
            engineItems.AddRange(page.Rows);
            if (!page.HasMore || page.LastId is null)
            {
                break;
            }

            after = page.LastId;
        }

        var reportingBalances = await ReadAsync(organizationId, """
            SELECT ledger_account_id, organization_unit_id, period_id, sum(debit_total), sum(credit_total)
            FROM reporting.period_balances WHERE organization_id = @org
            GROUP BY ledger_account_id, organization_unit_id, period_id
            """, r => (Key: (r.GetGuid(0), r.GetGuid(1), r.GetGuid(2)), Debit: r.GetDecimal(3), Credit: r.GetDecimal(4)), cancellationToken);
        var reportingCount = (await ReadAsync(organizationId, "SELECT count(*) FROM reporting.ledger_lines WHERE organization_id = @org", r => r.GetInt64(0), cancellationToken))[0];
        var reportingItems = await ReadAsync(organizationId, """
            SELECT id, version, open_amount, status, party_id, ledger_account_id FROM reporting.open_items WHERE organization_id = @org
            """, r => (Id: r.GetGuid(0), Version: r.GetInt32(1), Open: r.GetDecimal(2), Status: r.GetString(3), Party: r.GetGuid(4), Account: r.GetGuid(5)), cancellationToken);

        var differences = new List<Difference>();
        var engine = engineBalances.ToDictionary(b => (b.LedgerAccountId, b.UnitId, b.PeriodId));
        var reporting = reportingBalances.ToDictionary(b => b.Key);
        foreach (var key in engine.Keys.Union(reporting.Keys).OrderBy(k => k.Item1).ThenBy(k => k.Item2).ThenBy(k => k.Item3))
        {
            var e = engine.TryGetValue(key, out var eb) ? (eb.DebitTotal, eb.CreditTotal) : (0m, 0m);
            var r = reporting.TryGetValue(key, out var rb) ? (rb.Debit, rb.Credit) : (0m, 0m);
            if (e != r)
            {
                differences.Add(new Difference($"B:{key.Item1}:{key.Item2}:{key.Item3}",
                    (run, seq) => ReconciliationDifference.Balance(run, seq, key.Item1, key.Item2, key.Item3, r.Item1, r.Item2, e.Item1, e.Item2)));
            }
        }

        if (head.EntryCount != reportingCount)
        {
            differences.Add(new Difference("C", (run, seq) => ReconciliationDifference.Count(run, seq, reportingCount, head.EntryCount)));
        }

        var reportingById = reportingItems.ToDictionary(i => i.Id);
        var engineById = engineItems.ToDictionary(i => i.Id);
        foreach (var item in engineItems)
        {
            if (!reportingById.TryGetValue(item.Id, out var mine))
            {
                differences.Add(new Difference($"O:{item.Id}", (run, seq) => ReconciliationDifference.OpenItem(run, seq, item.Id, item.PartyId, item.LedgerAccountId, 0m, item.OpenAmount,
                    $"Missing in Reporting (open item {item.JournalNumber}, version {item.Version}).")));
            }
            else if (mine.Version != item.Version || mine.Open != item.OpenAmount || !string.Equals(mine.Status, item.Status, StringComparison.Ordinal))
            {
                differences.Add(new Difference($"O:{item.Id}", (run, seq) => ReconciliationDifference.OpenItem(run, seq, item.Id, item.PartyId, item.LedgerAccountId, mine.Open, item.OpenAmount,
                    $"Open item {item.JournalNumber}: Reporting version {mine.Version} / {mine.Status}, Engine version {item.Version} / {item.Status}.")));
            }
        }

        foreach (var extra in reportingItems.Where(i => !engineById.ContainsKey(i.Id)))
        {
            differences.Add(new Difference($"O:{extra.Id}", (run, seq) => ReconciliationDifference.OpenItem(run, seq, extra.Id, extra.Party, extra.Account, extra.Open, 0m,
                "Present in Reporting but not in the Accounting Engine.")));
        }

        var allocationKeys = await CompareAllocationsAsync(organizationId, differences, cancellationToken);
        var referenceKeys = await CompareReferenceAsync(organizationId, differences, cancellationToken);
        var operationalKeys = await CompareOperationalAsync(organizationId, differences, cancellationToken);
        var keysCompared = engine.Keys.Union(reporting.Keys).Count() + engineById.Keys.Union(reportingById.Keys).Count() + 1 + referenceKeys + allocationKeys + operationalKeys;
        return new Comparison(keysCompared, differences, head.EntryCount, reportingCount);
    }

    /// <summary>
    /// C5 (E-C5-3): every allocation against the Engine – missing, extra, or another version (active / reversed) or amount.
    /// A difference is repaired by a rebuild (Q2: never automatically).
    /// </summary>
    private async Task<int> CompareAllocationsAsync(Guid organizationId, List<Difference> differences, CancellationToken cancellationToken)
    {
        var engine = new List<Application.Ledger.AllocationRow>();
        Guid? after = null;
        while (true)
        {
            var page = await source.GetAllocationsAsync(organizationId, after, options.Value.FeedPageSize, cancellationToken);
            engine.AddRange(page.Rows);
            if (!page.HasMore || page.LastId is null)
            {
                break;
            }

            after = page.LastId;
        }

        var mine = (await ReadAsync(organizationId, "SELECT id, version, amount, party_id, debit_open_item_id FROM reporting.allocations WHERE organization_id = @org",
            r => (Id: r.GetGuid(0), Version: r.GetInt32(1), Amount: r.GetDecimal(2), Party: r.GetGuid(3), Debit: r.GetGuid(4)), cancellationToken)).ToDictionary(a => a.Id);
        var engineIds = engine.Select(a => a.Id).ToHashSet();
        foreach (var a in engine)
        {
            if (!mine.TryGetValue(a.Id, out var m))
            {
                differences.Add(new Difference($"A:{a.Id}", (run, seq) => ReconciliationDifference.Allocation(run, seq, a.DebitOpenItemId, a.PartyId, 0m, a.Amount,
                    $"Allocation missing in Reporting (version {a.Version}).")));
            }
            else if (m.Version != a.Version || m.Amount != a.Amount)
            {
                differences.Add(new Difference($"A:{a.Id}", (run, seq) => ReconciliationDifference.Allocation(run, seq, a.DebitOpenItemId, a.PartyId, m.Amount, a.Amount,
                    $"Allocation: Reporting version {m.Version}, Engine version {a.Version}.")));
            }
        }

        foreach (var extra in mine.Values.Where(m => !engineIds.Contains(m.Id)))
        {
            differences.Add(new Difference($"A:{extra.Id}", (run, seq) => ReconciliationDifference.Allocation(run, seq, extra.Debit, extra.Party, extra.Amount, 0m,
                "Allocation present in Reporting but not in the Accounting Engine.")));
        }

        return engineIds.Union(mine.Keys).Count();
    }

    /// <summary>
    /// X13 Plan 1: the reference rows against their owning services, read with the calls the sync worker already uses –
    /// groups and accounts (<c>GetChart</c>), years and periods (<c>ListPeriods</c>; a year's dates are the span of its
    /// periods, its status comes from events only and is not compared), parties (<c>GetParties</c>). Values are compared
    /// after the same normalisation the re-read applies. Each difference names the re-read that repairs it.
    /// </summary>
    private async Task<int> CompareReferenceAsync(Guid organizationId, List<Difference> differences, CancellationToken cancellationToken)
    {
        var chart = await source.GetChartAsync(organizationId, cancellationToken);
        var periods = await source.ListPeriodsAsync(organizationId, cancellationToken);
        var parties = await source.GetPartiesAsync(organizationId, cancellationToken);

        var groups = await context.AccountGroups.AsNoTracking().Where(g => g.OrganizationId == organizationId).ToDictionaryAsync(g => g.Id, cancellationToken);
        var accounts = await context.Accounts.AsNoTracking().Where(a => a.OrganizationId == organizationId).ToDictionaryAsync(a => a.Id, cancellationToken);
        var years = await context.FinancialYears.AsNoTracking().Where(y => y.OrganizationId == organizationId).ToDictionaryAsync(y => y.Id, cancellationToken);
        var storedPeriods = await context.FinancialPeriods.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToDictionaryAsync(p => p.Id, cancellationToken);
        var storedParties = await context.Parties.AsNoTracking().Where(p => p.OrganizationId == organizationId).ToDictionaryAsync(p => p.Id, cancellationToken);

        void Add(string key, string resync, string detail, Guid? account = null, Guid? period = null, Guid? party = null) =>
            differences.Add(new Difference(key, (run, seq) => ReconciliationDifference.Reference(run, seq, account, period, party, detail), resync));

        foreach (var g in chart.Groups)
        {
            if (!groups.TryGetValue(g.Id, out var mine))
            {
                Add($"R:G:{g.Id}", Resyncs.Chart, $"Group {g.Code} ({g.Name}) missing in Reporting.");
                continue;
            }

            var fields = Changed(("parent", mine.ParentId, g.ParentId), ("code", mine.Code, g.Code), ("name", mine.Name, g.Name), ("type", mine.AccountTypeCode, g.AccountTypeCode),
                ("path", mine.Path, g.Path ?? string.Empty), ("depth", mine.Depth, g.Depth ?? 0), ("active", mine.Active, g.Active));
            if (fields.Count > 0)
            {
                Add($"R:G:{g.Id}", Resyncs.Chart, $"Group {g.Code} ({g.Name}) differs in {string.Join(", ", fields)}.");
            }
        }

        foreach (var a in chart.Accounts)
        {
            if (!accounts.TryGetValue(a.Id, out var mine))
            {
                Add($"R:A:{a.Id}", Resyncs.Chart, $"Account {a.Code} ({a.Name}) missing in Reporting.", account: a.Id);
                continue;
            }

            var fields = Changed(("group", mine.GroupId, a.GroupId), ("code", mine.Code, a.Code), ("name", mine.Name, a.Name), ("type", mine.AccountTypeCode, a.AccountTypeCode),
                ("normal balance", mine.NormalBalance, a.NormalBalance), ("classification", mine.StatementClassificationCode, a.StatementClassificationCode),
                ("cash-flow category", mine.CashFlowCategory, string.IsNullOrWhiteSpace(a.CashFlowCategory) ? "None" : a.CashFlowCategory),
                ("control kind", mine.ControlKind, string.IsNullOrWhiteSpace(a.ControlKind) ? null : a.ControlKind), ("contra", mine.IsContra, a.IsContra),
                ("posting allowed", mine.IsPostingAllowed, a.IsPostingAllowed), ("opening difference", mine.IsOpeningDifference, a.IsOpeningDifference),
                ("retained earnings", mine.IsRetainedEarnings, a.IsRetainedEarnings), ("active", mine.Active, a.Active));
            if (fields.Count > 0)
            {
                Add($"R:A:{a.Id}", Resyncs.Chart, $"Account {a.Code} ({a.Name}) differs in {string.Join(", ", fields)}.", account: a.Id);
            }
        }

        foreach (var y in periods.GroupBy(p => p.Period.YearId))
        {
            var code = y.First().YearCode;
            var start = y.Min(p => p.Period.StartDate);
            var end = y.Max(p => p.Period.EndDate);
            if (!years.TryGetValue(y.Key, out var mine))
            {
                Add($"R:Y:{y.Key}", Resyncs.Calendar, $"Financial year {code} missing in Reporting.");
            }
            else if (Changed(("code", mine.Code, code), ("start", mine.StartDate, start), ("end", mine.EndDate, end)) is { Count: > 0 } fields)
            {
                Add($"R:Y:{y.Key}", Resyncs.Calendar, $"Financial year {code} differs in {string.Join(", ", fields)}.");
            }
        }

        foreach (var listing in periods)
        {
            var p = listing.Period;
            if (!storedPeriods.TryGetValue(p.Id, out var mine))
            {
                Add($"R:P:{p.Id}", Resyncs.Calendar, $"Period {p.Name} ({listing.YearCode}) missing in Reporting.");
            }
            else if (Changed(("year", mine.YearId, p.YearId), ("number", mine.Number, p.Number), ("name", mine.Name, p.Name ?? mine.Name), ("start", mine.StartDate, p.StartDate),
                         ("end", mine.EndDate, p.EndDate), ("status", mine.Status, p.Status)) is { Count: > 0 } fields)
            {
                Add($"R:P:{p.Id}", Resyncs.Calendar, $"Period {p.Name} ({listing.YearCode}) differs in {string.Join(", ", fields)}.", period: p.Id);
            }
        }

        foreach (var p in parties)
        {
            if (!storedParties.TryGetValue(p.Id, out var mine))
            {
                Add($"R:T:{p.Id}", Resyncs.Parties, $"Party {p.Code} ({p.Name}) missing in Reporting.");
            }
            else if (Changed(("type", mine.PartyType, p.PartyType), ("code", mine.Code, p.Code), ("name", mine.Name, p.Name),
                         ("category", mine.Category, string.IsNullOrWhiteSpace(p.Category) ? null : p.Category), ("active", mine.Active, p.Active)) is { Count: > 0 } fields)
            {
                Add($"R:T:{p.Id}", Resyncs.Parties, $"Party {p.Code} ({p.Name}) differs in {string.Join(", ", fields)}.", party: p.Id);
            }
        }

        // Rows the owning service does not have (any more).
        var sourceGroups = chart.Groups.Select(g => g.Id).ToHashSet();
        var sourceAccounts = chart.Accounts.Select(a => a.Id).ToHashSet();
        var sourceYears = periods.Select(p => p.Period.YearId).ToHashSet();
        var sourcePeriods = periods.Select(p => p.Period.Id).ToHashSet();
        var sourceParties = parties.Select(p => p.Id).ToHashSet();
        foreach (var g in groups.Values.Where(g => !sourceGroups.Contains(g.Id)))
        {
            Add($"R:G:{g.Id}", Resyncs.Chart, $"Group {g.Code} ({g.Name}) present in Reporting but not in Accounting Configuration.");
        }

        foreach (var a in accounts.Values.Where(a => !sourceAccounts.Contains(a.Id)))
        {
            Add($"R:A:{a.Id}", Resyncs.Chart, $"Account {a.Code} ({a.Name}) present in Reporting but not in Accounting Configuration.", account: a.Id);
        }

        foreach (var y in years.Values.Where(y => !sourceYears.Contains(y.Id)))
        {
            Add($"R:Y:{y.Id}", Resyncs.Calendar, $"Financial year {y.Code} present in Reporting but not in Accounting Configuration.");
        }

        foreach (var p in storedPeriods.Values.Where(p => !sourcePeriods.Contains(p.Id)))
        {
            Add($"R:P:{p.Id}", Resyncs.Calendar, $"Period {p.Name} present in Reporting but not in Accounting Configuration.", period: p.Id);
        }

        foreach (var p in storedParties.Values.Where(p => !sourceParties.Contains(p.Id)))
        {
            Add($"R:T:{p.Id}", Resyncs.Parties, $"Party {p.Code} ({p.Name}) present in Reporting but not in the Accounting Engine.", party: p.Id);
        }

        return sourceGroups.Union(groups.Keys).Count() + sourceAccounts.Union(accounts.Keys).Count() + sourceYears.Union(years.Keys).Count()
            + sourcePeriods.Union(storedPeriods.Keys).Count() + sourceParties.Union(storedParties.Keys).Count()
            + await CompareOrganizationsAsync(organizationId, Add, cancellationToken);
    }

    /// <summary>
    /// X13 Plan 3: the company unit and its subtree against User Administration (service token): parent, type, code, name,
    /// financial entity, currency, path, active. Units only in Reporting below the company's path are reported too.
    /// </summary>
    private async Task<int> CompareOrganizationsAsync(Guid organizationId, Action<string, string, string, Guid?, Guid?, Guid?> add, CancellationToken cancellationToken)
    {
        var subtree = await organizationSource.GetSubtreeAsync(organizationId, cancellationToken);
        var ids = subtree.Select(u => u.Id).ToList();
        var companyPath = subtree.FirstOrDefault(u => u.Id == organizationId)?.Path;
        var stored = await context.Organizations.AsNoTracking()
            .Where(o => ids.Contains(o.Id) || (companyPath != null && o.Path != null && o.Path.StartsWith(companyPath)))
            .ToDictionaryAsync(o => o.Id, cancellationToken);
        foreach (var u in subtree)
        {
            if (!stored.TryGetValue(u.Id, out var mine))
            {
                add($"R:O:{u.Id}", Resyncs.Organizations, $"Organisation unit {u.Code} ({u.Name}) missing in Reporting.", null, null, null);
            }
            else if (Changed(("parent", mine.ParentId, u.ParentId), ("type", mine.TypeCode, u.TypeCode), ("code", mine.Code, u.Code), ("name", mine.Name, u.Name),
                         ("financial entity", mine.IsFinancialEntity, u.IsFinancialEntity),
                         ("currency", mine.BaseCurrencyCode, string.IsNullOrWhiteSpace(u.BaseCurrencyCode) ? null : u.BaseCurrencyCode.Trim().ToUpperInvariant()),
                         ("path", mine.Path, u.Path), ("active", mine.Active, u.Active)) is { Count: > 0 } fields)
            {
                add($"R:O:{u.Id}", Resyncs.Organizations, $"Organisation unit {u.Code} ({u.Name}) differs in {string.Join(", ", fields)}.", null, null, null);
            }
        }

        var sourceIds = ids.ToHashSet();
        foreach (var o in stored.Values.Where(o => !sourceIds.Contains(o.Id)))
        {
            add($"R:O:{o.Id}", Resyncs.Organizations, $"Organisation unit {o.Code} ({o.Name}) present in Reporting but not in User Administration.", null, null, null);
        }

        return sourceIds.Union(stored.Keys).Count();
    }

    /// <summary>
    /// C12a (OperationalReports.md §1.5, R24): for a company whose operational data is <c>Live</c>, the projection's aggregates against the
    /// owners' <c>ReportingFeed.GetTotals</c> – documents per type and branch (count, Σ taxable, Σ tax, Σ total), orders per status and branch
    /// (count, Σ advance held, Σ snapshot version). The tax-region names are re-read too. An owner outage fails the run (no drift claimed).
    /// </summary>
    private async Task<int> CompareOperationalAsync(Guid organizationId, List<Difference> differences, CancellationToken cancellationToken)
    {
        var status = await context.Companies.AsNoTracking().Where(c => c.OrganizationId == organizationId).Select(c => c.OperationalStatus).FirstOrDefaultAsync(cancellationToken);
        if (status != CompanyStatuses.Live)
        {
            return 0;
        }

        await operationalLoader.RefreshTaxRegionsAsync(organizationId, cancellationToken);
        var keys = 0;
        keys += await CompareKindAsync(organizationId, OperationalRecordKinds.SalesDocuments, DifferenceKinds.OperationalDocument, ["taxable", "tax", "total"], """
            SELECT document_type || '|' || unit_id, count(*), sum(taxable), sum(cgst + sgst + utgst + igst + cess), sum(total)
            FROM reporting.sales_documents WHERE organization_id = @org GROUP BY document_type, unit_id
            """, differences, cancellationToken);
        keys += await CompareKindAsync(organizationId, OperationalRecordKinds.PurchaseDocuments, DifferenceKinds.OperationalDocument, ["taxable", "tax", "total"], """
            SELECT document_type || '|' || unit_id, count(*), sum(taxable), sum(tax), sum(total)
            FROM reporting.purchase_documents WHERE organization_id = @org GROUP BY document_type, unit_id
            """, differences, cancellationToken);
        keys += await CompareKindAsync(organizationId, OperationalRecordKinds.SalesOrders, DifferenceKinds.OperationalOrder, ["advance held", "snapshot versions", null], """
            SELECT status || '|' || unit_id, count(*), sum(advance_held), sum(snapshot_version)::numeric, 0::numeric
            FROM reporting.sales_orders WHERE organization_id = @org GROUP BY status, unit_id
            """, differences, cancellationToken);

        // C12b: on-hand stock per branch, location, category and purity (pieces, gross, net, fine, value) as Inventory's Stock → Summary, plus the
        // movement count; karigar balances per branch, karigar and metal; active rates per purity.
        keys += await CompareKindAsync(organizationId, OperationalRecordKinds.StockMovements, DifferenceKinds.OperationalStock, ["gross", "net", "fine", "value"],
            Reports.StockOnHandSql.Reconciliation, differences, cancellationToken);
        keys += await CompareKindAsync(organizationId, OperationalRecordKinds.KarigarEntries, DifferenceKinds.KarigarMetal, ["fine balance", "owed fine", "owed value"], """
            SELECT unit_id::text || '|' || party_id::text || '|' || metal_id::text, count(*), sum(debit_weight - credit_weight),
                   GREATEST(-sum(debit_weight - credit_weight), 0), sum(owed_value_change)
            FROM reporting.karigar_metal_entries WHERE organization_id = @org GROUP BY unit_id, party_id, metal_id
            """, differences, cancellationToken);
        keys += await CompareKindAsync(organizationId, OperationalRecordKinds.BoardRates, DifferenceKinds.BoardRate, ["rates"], """
            SELECT purity_id::text, count(*), sum(rate_per_gram) FROM reporting.board_rates WHERE organization_id = @org GROUP BY purity_id
            """, differences, cancellationToken);
        return keys;
    }

    private async Task<int> CompareKindAsync(
        Guid organizationId, string kind, string differenceKind, string?[] fields, string sql, List<Difference> differences, CancellationToken cancellationToken)
    {
        var owner = IOperationalFeeds.OwnerOf(kind);
        var theirs = (await operationalFeeds.TotalsAsync(kind, organizationId, cancellationToken)).ToDictionary(t => t.Key, StringComparer.Ordinal);
        // The SQL answers key, count and one value per field (C12b: any number of fields).
        var mine = (await ReadAsync(organizationId, sql, r => new FeedTotalRow(r.GetString(0), r.GetInt64(1), [.. fields.Select((_, i) => r.GetDecimal(i + 2))]), cancellationToken))
            .ToDictionary(t => t.Key, StringComparer.Ordinal);
        foreach (var key in theirs.Keys.Union(mine.Keys).Order(StringComparer.Ordinal))
        {
            var t = theirs.GetValueOrDefault(key);
            var m = mine.GetValueOrDefault(key);
            var parts = key.Split('|');
            Guid? unit = parts.Length > 1 && Guid.TryParse(parts[1], out var u) ? u : null;
            var label = $"{kind} {parts[0]}";
            void Add(string field, decimal reporting, decimal ownerValue) =>
                differences.Add(new Difference($"OP:{kind}:{key}:{field}", (run, seq) => ReconciliationDifference.Operational(run, seq, differenceKind, unit, reporting, ownerValue,
                    $"{label}: {field} {reporting.ToString("0.####", CultureInfo.InvariantCulture)} in Reporting, {ownerValue.ToString("0.####", CultureInfo.InvariantCulture)} in {owner}."),
                    Resyncs.OperationalPrefix + kind));
            if ((m?.Count ?? 0) != (t?.Count ?? 0))
            {
                Add("count", m?.Count ?? 0, t?.Count ?? 0);
            }

            for (var i = 0; i < fields.Length; i++)
            {
                var (reporting, ownerValue) = (m?.Values.ElementAtOrDefault(i) ?? 0m, t?.Values.ElementAtOrDefault(i) ?? 0m);
                if (fields[i] is { } field && reporting != ownerValue)
                {
                    Add(field, reporting, ownerValue);
                }
            }
        }

        return theirs.Keys.Union(mine.Keys).Count();
    }

    /// <summary>Names of the fields whose stored value differs from the owning service's value.</summary>
    private static List<string> Changed(params (string Field, object? Mine, object? Theirs)[] fields) =>
        fields.Where(f => !Equals(f.Mine, f.Theirs)).Select(f => f.Field).ToList();

    /// <summary>The re-read that repairs a reference difference.</summary>
    private static class Resyncs
    {
        public const string Chart = "chart";
        public const string Calendar = "calendar";
        public const string Parties = "parties";
        public const string Organizations = "organizations";

        /// <summary>C12a: prefix of an operational re-read (followed by the record kind).</summary>
        public const string OperationalPrefix = "op:";
    }

    private async Task<List<T>> ReadAsync<T>(Guid organizationId, string sql, Func<DbDataReader, T> map, CancellationToken cancellationToken)
    {
        await using var command = LedgerSql.Command(context, sql);
        LedgerSql.Add(command, "org", NpgsqlDbType.Uuid, organizationId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static AuditEntry Audit(ReconciliationRun run, string summary, string outcome) => new()
    {
        Category = AuditCategories.Report,
        Action = "reports.projection.reconciled",
        Outcome = outcome,
        Summary = summary,
        EntityType = "ReportingReconciliationRun",
        EntityId = run.Id.ToString(),
        OrganizationId = run.OrganizationId,
        UserId = run.RequestedByUserId?.ToString(),
        Metadata = new Dictionary<string, object?> { ["trigger"] = run.Trigger, ["status"] = run.Status, ["differences"] = run.Differences },
    };

    /// <summary>A difference; <paramref name="Resync"/> names the re-read that repairs a reference difference (null for ledger differences).</summary>
    private sealed record Difference(string Key, Func<Guid, int, ReconciliationDifference> Create, string? Resync = null);

    private sealed record Comparison(int KeysCompared, List<Difference> Differences, long EngineEntries, long ReportingEntries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting drift for company {CompanyId}: {Differences} persistent difference(s) with the Accounting Engine (run {RunId}).")]
    private static partial void LogDrift(ILogger logger, Guid companyId, int differences, Guid runId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting reconciliation of company {CompanyId} could not run: {Reason}")]
    private static partial void LogFailed(ILogger logger, Guid companyId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reporting reconciliation of company {CompanyId} failed unexpectedly (run {RunId}).")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, Guid companyId, Guid runId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reporting reference drift for company {CompanyId}: re-read requested ({Resyncs}) by reconciliation run {RunId}.")]
    private static partial void LogResync(ILogger logger, Guid companyId, string resyncs, Guid runId);
}
