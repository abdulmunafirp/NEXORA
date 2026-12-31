using Microsoft.Extensions.Options;
using Nexora.Reporting.Domain.Ledger;

namespace Nexora.Reporting.Application.Reports;

// ---- Query and answer (ManagementDashboard.md §2) ---------------------------------------------------------------------

/// <summary>
/// The management dashboard of the active company for [<paramref name="From"/>, <paramref name="To"/>]. The visibility flags
/// are set by the endpoint from the caller's report permissions (K3): a widget the caller may not open as a report is not
/// computed and is listed in <see cref="DashboardDto.HiddenWidgets"/>.
/// </summary>
public sealed record GetDashboard(
    DateOnly? From, DateOnly? To, IReadOnlyList<Guid>? UnitIds, bool Statements, bool Registers, bool Receivables, bool Payables, bool Sales = false, bool Stock = false,
    bool Purchases = false, bool CostView = false);

public sealed record CashAccountDto(Guid Id, string Code, string Name, string Kind, decimal Balance, decimal Change);

public sealed record CashPositionDto(IReadOnlyList<CashAccountDto> Accounts, decimal CashTotal, decimal BankTotal, decimal Total, decimal Change);

public sealed record DashboardPartyDto(Guid Id, string Label, decimal Balance);

public sealed record AgeingSummaryDto(
    string Ledger, DateOnly AsOf, IReadOnlyList<string> BucketLabels, IReadOnlyList<decimal> Buckets, decimal Unallocated, decimal Balance,
    IReadOnlyList<DashboardPartyDto> TopParties, bool ReconciliationFlagged);

public sealed record ProfitPointDto(string Label, DateOnly From, DateOnly To, Guid? PeriodId, bool WholePeriod, decimal Income, decimal Expense, decimal NetProfit);

public sealed record ProfitTrendDto(IReadOnlyList<ProfitPointDto> Points, decimal Income, decimal Expense, decimal NetProfit);

public sealed record CashFlowPointDto(
    string Label, DateOnly From, DateOnly To, Guid? PeriodId, bool WholePeriod, decimal OpeningCash, decimal CashIn, decimal CashOut, decimal NetChange, decimal ClosingCash);

public sealed record CashFlowTrendDto(IReadOnlyList<CashFlowPointDto> Points, decimal OpeningCash, decimal CashIn, decimal CashOut, decimal NetChange, decimal ClosingCash);

public sealed record RecentPostingDto(
    Guid JournalId, string Number, DateOnly Date, string Type, Guid UnitId, string? UnitName, string? Narration, decimal Amount, bool Reversed);

public sealed record DashboardDto(
    DateOnly From, DateOnly To, string Granularity, CashPositionDto? Cash, AgeingSummaryDto? Receivables, AgeingSummaryDto? Payables, ProfitTrendDto? ProfitTrend,
    CashFlowTrendDto? CashFlowTrend, IReadOnlyList<RecentPostingDto>? RecentPostings, IReadOnlyList<string> HiddenWidgets, ReportMeta Meta,
    SalesWidgetDto? Sales = null, BoardRatesWidgetDto? BoardRates = null, OverdueOrdersWidgetDto? OverdueOrders = null,
    IReadOnlyList<StockByKaratDto>? StockByKarat = null, IReadOnlyList<MetalWithKarigarsDto>? MetalWithKarigars = null, bool OperationalDataPending = false,
    bool CostHidden = false);

/// <summary>Widget names of <see cref="DashboardDto.HiddenWidgets"/>.</summary>
public static class DashboardWidgets
{
    public const string Cash = "cash";
    public const string Receivables = "receivables";
    public const string Payables = "payables";
    public const string ProfitTrend = "profitTrend";
    public const string CashFlowTrend = "cashFlowTrend";
    public const string RecentPostings = "recentPostings";

    /// <summary>C12b operational widgets (OperationalReports.md §3).</summary>
    public const string Sales = "sales";
    public const string BoardRates = "boardRates";
    public const string OverdueOrders = "overdueOrders";
    public const string StockByKarat = "stockByKarat";
    public const string MetalWithKarigars = "metalWithKarigars";
}

public static class DashboardErrors
{
    public const string RangeInvalid = "dashboard.range_invalid";

    /// <summary>
    /// <c>from ≤ to ≤ today</c>. "Today" is the UTC date plus one day: a browser east of UTC may already be on the next
    /// calendar day (its "Today" preset must not be refused).
    /// </summary>
    public static (DateOnly From, DateOnly To) Range(GetDashboard query, DateOnly utcToday)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.From is not { } from || query.To is not { } to)
        {
            throw ReportErrors.Invalid("from", RangeInvalid, "Give the date range (from and to).");
        }

        if (from > to)
        {
            throw ReportErrors.Invalid("to", RangeInvalid, "The end date must not be before the start date.");
        }

        if (to > utcToday.AddDays(1))
        {
            throw ReportErrors.Invalid("to", RangeInvalid, "The end date must not be after today.");
        }

        return (from, to);
    }
}

// ---- Handler ----------------------------------------------------------------------------------------------------------

/// <summary>Shared services of the dashboard.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class DashboardWorkspace(
    ReportGate gate, IReportReader reports, ISubledgerReader subledger, IAgeingSettings ageing, IOptions<DashboardOptions> options, TimeProvider time,
    IOperationalReportReader operational)
{
    /// <summary>C12b: the operational report SQL (the five operational widgets).</summary>
    public IOperationalReportReader Operational => operational;

    public ReportGate Gate => gate;

    public IReportReader Reports => reports;

    public ISubledgerReader Subledger => subledger;

    public IAgeingSettings Ageing => ageing;

    public DashboardOptions Options => options.Value;

    public DateOnly UtcToday => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
}

public static class GetDashboardHandler
{
    /// <summary>
    /// One snapshot (ManagementDashboard.md §2): every widget with the rules of the report it summarises – cash / bank as the
    /// Trial Balance, ageing as the ageing report, P&amp;L and cash flow per chart point as the statements (whole periods) or the
    /// General Ledger (days, weeks, cut periods), recent postings as the journal register.
    /// </summary>
    public static async Task<DashboardDto> Handle(GetDashboard query, DashboardWorkspace ws, CancellationToken cancellationToken)
    {
        var (from, to) = DashboardErrors.Range(query, ws.UtcToday);
        await using var report = await ws.Gate.OpenAsync(query.UnitIds, cancellationToken);
        if (query.Registers || query.Receivables || query.Payables)
        {
            RegistersGate.EnsureReady(report);
        }

        var company = report.CompanyId;
        var granularity = DashboardPoints.GranularityOf(from, to, ws.Options);
        var points = DashboardPoints.Build(from, to, granularity, await ws.Reports.PeriodsAsync(company, cancellationToken), ws.Options);
        var accounts = await ws.Reports.AccountsAsync(company, cancellationToken);
        var hidden = new List<string>();
        var pending = false;

        CashPositionDto? cash = null;
        ProfitTrendDto? profit = null;
        CashFlowTrendDto? cashFlow = null;
        if (query.Statements)
        {
            cash = await DashboardCash.PositionAsync(ws, report, accounts, from, to, cancellationToken);
            var movement = await ws.Reports.MovementByPointAsync(company, report.Scope, points, null, null, cancellationToken);
            (profit, var unknown) = DashboardTrends.Profit(points, movement, accounts);
            cashFlow = await DashboardTrends.CashFlowAsync(ws, report, points, movement, accounts, from, cancellationToken);
            pending |= unknown;
        }
        else
        {
            hidden.AddRange([DashboardWidgets.Cash, DashboardWidgets.ProfitTrend, DashboardWidgets.CashFlowTrend]);
        }

        var receivables = query.Receivables ? await DashboardAgeing.SummaryAsync(ws, report, SubledgerLedgers.Receivable, to, cancellationToken) : null;
        var payables = query.Payables ? await DashboardAgeing.SummaryAsync(ws, report, SubledgerLedgers.Payable, to, cancellationToken) : null;
        var recent = query.Registers ? await DashboardRecent.PostingsAsync(ws, report, from, to, cancellationToken) : null;
        AddHidden(hidden, query.Receivables, DashboardWidgets.Receivables);
        AddHidden(hidden, query.Payables, DashboardWidgets.Payables);
        AddHidden(hidden, query.Registers, DashboardWidgets.RecentPostings);

        var operations = await DashboardOperations.BuildAsync(ws, report, query, points, from, to, hidden, cancellationToken);
        var meta = await ws.Gate.MetaAsync(report, pending, cancellationToken);
        return new DashboardDto(from, to, granularity, cash, receivables, payables, profit, cashFlow, recent, hidden, meta, operations.Sales, operations.BoardRates,
            operations.OverdueOrders, operations.StockByKarat, operations.MetalWithKarigars, operations.Pending, !query.CostView);
    }

    private static void AddHidden(List<string> hidden, bool visible, string widget)
    {
        if (!visible)
        {
            hidden.Add(widget);
        }
    }
}

// ---- Widgets ----------------------------------------------------------------------------------------------------------

/// <summary>Cash and bank position: Trial Balance arithmetic on the accounts with control kind Cash or Bank.</summary>
public static class DashboardCash
{
    public static readonly string[] Kinds = ["Cash", "Bank"];

    public static async Task<CashPositionDto> PositionAsync(
        DashboardWorkspace ws, ReportContext report, IReadOnlyList<ReportAccount> accounts, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ws);
        ArgumentNullException.ThrowIfNull(report);
        var cashAccounts = accounts.Where(a => a.ControlKind is not null && Kinds.Contains(a.ControlKind)).OrderBy(a => a.Code, StringComparer.OrdinalIgnoreCase).ToList();
        if (cashAccounts.Count == 0)
        {
            return new CashPositionDto([], 0, 0, 0, 0);
        }

        var ids = cashAccounts.Select(a => a.Id).ToList();
        var closing = Net(await ws.Reports.CumulativeAsync(report.CompanyId, report.Scope, to, ids, cancellationToken));
        var opening = Net(await ws.Reports.CumulativeAsync(report.CompanyId, report.Scope, from.AddDays(-1), ids, cancellationToken));
        var rows = cashAccounts.Select(a => new CashAccountDto(a.Id, a.Code, a.Name, a.ControlKind!, closing.GetValueOrDefault(a.Id),
            closing.GetValueOrDefault(a.Id) - opening.GetValueOrDefault(a.Id))).ToList();
        var cash = rows.Where(r => r.Kind == "Cash").Sum(r => r.Balance);
        var bank = rows.Where(r => r.Kind == "Bank").Sum(r => r.Balance);
        return new CashPositionDto(rows, cash, bank, cash + bank, rows.Sum(r => r.Change));
    }

    private static Dictionary<Guid, decimal> Net(IReadOnlyList<AccountUnitTotal> totals) =>
        totals.GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.Sum(t => t.Debit - t.Credit));
}

/// <summary>Profit and loss and cash flow per chart point (the statements' rules).</summary>
public static class DashboardTrends
{
    private static readonly string[] ProfitClasses = [JournalClasses.Regular, JournalClasses.Opening];

    /// <summary>
    /// P&amp;L rule: Regular + Opening classes; income = −Σ(debit − credit) of INCOME accounts, expense = Σ(debit − credit) of
    /// EXPENSE accounts. Rows of accounts not yet synchronised count in the net profit (as the P&amp;L) and flag the answer.
    /// </summary>
    public static (ProfitTrendDto Trend, bool UnknownAccounts) Profit(IReadOnlyList<DashboardPoint> points, IReadOnlyList<PointTotal> movement, IReadOnlyList<ReportAccount> accounts)
    {
        ArgumentNullException.ThrowIfNull(points);
        var types = accounts.ToDictionary(a => a.Id, a => a.AccountTypeCode);
        var rows = movement.Where(m => ProfitClasses.Contains(m.JournalClass)).ToList();
        var unknown = false;
        var result = new List<ProfitPointDto>();
        for (var i = 0; i < points.Count; i++)
        {
            decimal income = 0, expense = 0, other = 0;
            foreach (var row in rows.Where(r => r.Point == i))
            {
                var net = row.Debit - row.Credit;
                switch (types.GetValueOrDefault(row.AccountId))
                {
                    case "INCOME": income -= net; break;
                    case "EXPENSE": expense += net; break;
                    case null: other -= net; unknown = true; break;
                }
            }

            var p = points[i];
            result.Add(new ProfitPointDto(p.Label, p.From, p.To, p.WholePeriodId, p.WholePeriodId is not null, income, expense, income - expense + other));
        }

        return (new ProfitTrendDto(result, result.Sum(r => r.Income), result.Sum(r => r.Expense), result.Sum(r => r.NetProfit)), unknown);
    }

    /// <summary>
    /// Cash Flow rule on the accounts of cash-flow category Cash: cash in / out = Regular debits / credits; a point's opening =
    /// the previous closing + Opening-class cash rows in the point; closing = opening + net change + Closing-class cash rows
    /// (so every closing equals the cumulative balance at the point's end).
    /// </summary>
    public static async Task<CashFlowTrendDto> CashFlowAsync(
        DashboardWorkspace ws, ReportContext report, IReadOnlyList<DashboardPoint> points, IReadOnlyList<PointTotal> movement, IReadOnlyList<ReportAccount> accounts,
        DateOnly from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ws);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(points);
        var cashIds = accounts.Where(a => a.CashFlowCategory == "Cash").Select(a => a.Id).ToHashSet();
        var before = cashIds.Count == 0 ? 0m
            : (await ws.Reports.CumulativeAsync(report.CompanyId, report.Scope, from.AddDays(-1), [.. cashIds], cancellationToken)).Sum(t => t.Debit - t.Credit);
        var rows = movement.Where(m => cashIds.Contains(m.AccountId)).ToList();
        var result = new List<CashFlowPointDto>();
        var balance = before;
        for (var i = 0; i < points.Count; i++)
        {
            var mine = rows.Where(r => r.Point == i).ToList();
            var regular = mine.Where(r => r.JournalClass == JournalClasses.Regular).ToList();
            var cashIn = regular.Sum(r => r.Debit);
            var cashOut = regular.Sum(r => r.Credit);
            var opening = balance + mine.Where(r => r.JournalClass == JournalClasses.Opening).Sum(r => r.Debit - r.Credit);
            var closing = opening + (cashIn - cashOut) + mine.Where(r => r.JournalClass == JournalClasses.Closing).Sum(r => r.Debit - r.Credit);
            var p = points[i];
            result.Add(new CashFlowPointDto(p.Label, p.From, p.To, p.WholePeriodId, p.WholePeriodId is not null, opening, cashIn, cashOut, cashIn - cashOut, closing));
            balance = closing;
        }

        var first = result.Count > 0 ? result[0].OpeningCash : before;
        return new CashFlowTrendDto(result, first, result.Sum(r => r.CashIn), result.Sum(r => r.CashOut), result.Sum(r => r.NetChange), balance);
    }
}

/// <summary>Receivable / payable summary: the ageing report's arithmetic (AgeingCalculator) at the end date.</summary>
public static class DashboardAgeing
{
    public static async Task<AgeingSummaryDto> SummaryAsync(DashboardWorkspace ws, ReportContext report, string ledger, DateOnly asOf, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ws);
        ArgumentNullException.ThrowIfNull(report);
        var company = report.CompanyId;
        var settings = await ws.Ageing.GetAsync(company, cancellationToken);
        var labels = AgeingBuckets.Labels(settings.Buckets);
        var controlKind = SubledgerLedgers.ControlKind(ledger);
        var items = (await ws.Subledger.OpenItemsAtAsync(company, report.Scope, controlKind, asOf, null, cancellationToken)).Where(i => i.OpenAtDate != 0).ToList();
        var buckets = new decimal[labels.Count];
        var unallocated = 0m;
        foreach (var item in items)
        {
            if (item.Side == SubledgerLedgers.NaturalSide(ledger))
            {
                buckets[AgeingCalculator.Age(item, asOf, settings.Basis, settings.Buckets).Bucket] += item.OpenAtDate;
            }
            else
            {
                unallocated += item.OpenAtDate;
            }
        }

        var parties = await ws.Subledger.PartiesAsync(company, cancellationToken);
        var top = items.GroupBy(i => i.PartyId).Select(g => (Id: g.Key, Balance: g.Sum(i => AgeingCalculator.Signed(i, ledger))))
            .Where(p => p.Balance != 0).OrderByDescending(p => p.Balance).Take(ws.Options.TopParties)
            .Select(p => new DashboardPartyDto(p.Id, parties.TryGetValue(p.Id, out var party) ? $"{party.Code} {party.Name}" : "Party not yet synchronised", p.Balance)).ToList();
        var flagged = await FlaggedAsync(ws, report, ledger, controlKind, asOf, items, cancellationToken);
        return new AgeingSummaryDto(ledger, asOf, labels, buckets, unallocated, buckets.Sum() - unallocated, top, flagged);
    }

    /// <summary>The ageing report's reconciliation (Z7): open items per control account against the ledger balance.</summary>
    private static async Task<bool> FlaggedAsync(
        DashboardWorkspace ws, ReportContext report, string ledger, string controlKind, DateOnly asOf, List<AgeingItemRow> items, CancellationToken cancellationToken)
    {
        var balances = await ws.Subledger.ControlBalancesAsync(report.CompanyId, report.Scope, controlKind, asOf, cancellationToken);
        var sign = SubledgerLedgers.Sign(ledger);
        var open = items.GroupBy(i => i.LedgerAccountId).ToDictionary(g => g.Key, g => g.Sum(i => AgeingCalculator.Signed(i, ledger)));
        return balances.Keys.Union(open.Keys).Any(id => balances.GetValueOrDefault(id) * sign != open.GetValueOrDefault(id));
    }
}

/// <summary>Recent postings: the last rows of the journal register in the range, newest first.</summary>
public static class DashboardRecent
{
    public static async Task<IReadOnlyList<RecentPostingDto>> PostingsAsync(DashboardWorkspace ws, ReportContext report, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ws);
        ArgumentNullException.ThrowIfNull(report);
        var filter = new RegisterFilter(from, to, false, null, null, null, null, null, null, null);
        var count = ws.Options.RecentPostings;
        var head = await ws.Subledger.RegisterAsync(report.CompanyId, report.Scope, filter, 0, 1, cancellationToken);
        if (head.Total == 0)
        {
            return [];
        }

        var offset = (int)Math.Max(0, head.Total - count);
        var page = await ws.Subledger.RegisterAsync(report.CompanyId, report.Scope, filter, offset, count, cancellationToken);
        var units = await ws.Reports.UnitNamesAsync(page.Rows.Select(r => r.HeaderUnitId).Distinct().ToList(), cancellationToken);
        return page.Rows.Reverse().Select(r => new RecentPostingDto(r.JournalId, r.Number, r.Date, r.Type, r.HeaderUnitId,
            units.TryGetValue(r.HeaderUnitId, out var u) ? $"{u.Code} {u.Name}" : null, r.Narration, r.Debit, r.ReversedByJournalId is not null)).ToList();
    }
}
