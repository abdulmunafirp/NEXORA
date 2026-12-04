using FluentValidation;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Layouts;
using Nexora.Reporting.Domain.Layouts;
using Nexora.Reporting.Domain.Ledger;

namespace Nexora.Reporting.Application.Reports;

/// <summary>Statement-specific parameter errors (FinancialReports.md §1.4, §1.8).</summary>
public static class StatementErrors
{
    /// <summary>A parameter or combination not offered (Trial Balance comparatives, comparatives with branch columns – C4 Y8 / Y9).</summary>
    public const string ParameterUnsupported = "report.parameter_unsupported";

    public const string ComparativeInvalid = "report.comparative_invalid";
}

/// <summary>Profit and Loss over a range of whole periods (FinancialReports.md §1.4); the range may span financial years (X9).</summary>
public sealed record GetProfitAndLoss(Guid? PeriodFrom, Guid? PeriodTo, string? Level, IReadOnlyList<Guid>? UnitIds, bool IncludeZero, string? Columns, string? Comparative);

/// <summary>Balance Sheet as of a date (FinancialReports.md §1.4).</summary>
public sealed record GetBalanceSheet(DateOnly? AsOf, string? Level, IReadOnlyList<Guid>? UnitIds, bool IncludeZero, string? Comparative);

/// <summary>An amount of one branch (<c>columns=branch</c>).</summary>
public sealed record StatementAmountDto(Guid UnitId, string? UnitCode, decimal Amount);

/// <summary>An account under a statement line (<c>level=account</c>, and the unclassified list), signed as its line.</summary>
public sealed record StatementAccountDto(
    Guid Id, string Code, string Name, bool IsUnsynchronised, decimal Amount, IReadOnlyList<StatementAmountDto>? Branches, decimal? ComparativeAmount = null, decimal? Variance = null);

/// <summary>
/// One statement line in layout order. <see cref="Amount"/> is null for a <c>Heading</c> (caption only, X1); a <c>Check</c>
/// line that is not zero is <see cref="Flagged"/> (never plugged). <see cref="LayoutRules.Unclassified"/> is the automatic line.
/// With a comparative (C4) every line carries the comparative amount and the variance (current − comparative).
/// </summary>
public sealed record StatementLineDto(
    string Code, string? ParentCode, int Depth, string Kind, string Label, decimal? Amount, bool Flagged, IReadOnlyList<StatementAmountDto>? Branches,
    IReadOnlyList<StatementAccountDto>? Accounts, decimal? ComparativeAmount = null, decimal? Variance = null);

/// <summary>The layout a statement was built from.</summary>
public sealed record StatementLayoutRefDto(Guid Id, string Standard, string Name, int Version, bool IsCompanyLayout);

/// <summary>
/// The comparative of a statement (C4, §2.5): which range / date was compared, whether it exists (<see cref="Available"/>
/// false with a <see cref="Reason"/> answers 200 with null comparative amounts – Y7) and its key figures.
/// </summary>
public sealed record StatementComparativeDto(
    string Kind, bool Available, string? Reason, Guid? PeriodFrom, Guid? PeriodTo, DateOnly? From, DateOnly? To, DateOnly? AsOf, decimal? NetProfit = null,
    decimal? CurrentProfit = null, decimal? Check = null, decimal? CashMovement = null, decimal? OpeningCash = null, decimal? ClosingCash = null);

public sealed record ProfitAndLossDto(
    Guid PeriodFrom, Guid PeriodTo, DateOnly From, DateOnly To, string Level, string Columns, StatementLayoutRefDto Layout, IReadOnlyList<StatementLineDto> Lines,
    decimal NetProfit, IReadOnlyList<StatementAccountDto> Unclassified, StatementComparativeDto? Comparative, bool BranchFiltered, ReportMeta Meta);

public sealed record BalanceSheetDto(
    DateOnly AsOf, string Level, StatementLayoutRefDto Layout, IReadOnlyList<StatementLineDto> Lines, decimal CurrentProfit, decimal Check, bool CheckPassed,
    IReadOnlyList<StatementAccountDto> Unclassified, StatementComparativeDto? Comparative, bool BranchFiltered, ReportMeta Meta);

/// <summary><c>line</c> (default) or <c>account</c> (X7).</summary>
public static class StatementLevel
{
    public const string Line = "line";
    public const string Account = "account";

    public static bool IsValid(string? level) => level is null or Line or Account;
}

/// <summary>Comparative kinds (C4, Y6).</summary>
public static class ComparativeKinds
{
    public const string PreviousPeriod = "previousPeriod";
    public const string PreviousYear = "previousYear";

    public static bool IsValid(string? kind) => kind is null or PreviousPeriod or PreviousYear;
}

public sealed class GetProfitAndLossValidator : AbstractValidator<GetProfitAndLoss>
{
    public GetProfitAndLossValidator()
    {
        RuleFor(q => q).Must(q => q.PeriodFrom.HasValue && q.PeriodTo.HasValue)
            .WithName("periodFrom").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give the period range (periodFrom and periodTo).");
        RuleFor(q => q.Level).Must(StatementLevel.IsValid).WithErrorCode(ReportErrors.LevelInvalid).WithMessage("Level is 'line' or 'account'.");
        RuleFor(q => q.Columns).Must(c => c is null or "total" or "branch").WithErrorCode(ReportErrors.ColumnsInvalid).WithMessage("Columns is 'total' or 'branch'.");
        RuleFor(q => q.Comparative).Must(ComparativeKinds.IsValid).WithErrorCode(StatementErrors.ComparativeInvalid).WithMessage("Comparative is 'previousPeriod' or 'previousYear'.");
        RuleFor(q => q).Must(q => q.Comparative is null || q.Columns != "branch")
            .WithName("comparative").WithErrorCode(StatementErrors.ParameterUnsupported).WithMessage("Comparatives cannot be combined with branch columns.");
    }
}

public sealed class GetBalanceSheetValidator : AbstractValidator<GetBalanceSheet>
{
    public GetBalanceSheetValidator()
    {
        RuleFor(q => q.AsOf).NotNull().WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give the as-of date.");
        RuleFor(q => q.Level).Must(StatementLevel.IsValid).WithErrorCode(ReportErrors.LevelInvalid).WithMessage("Level is 'line' or 'account'.");
        RuleFor(q => q.Comparative).Must(ComparativeKinds.IsValid).WithErrorCode(StatementErrors.ComparativeInvalid).WithMessage("Comparative is 'previousPeriod' or 'previousYear'.");
    }
}

/// <summary>
/// The statement built from a layout: its lines, the unclassified accounts, the per-line values, the profit of the totals
/// (−Σ income and expense), the cash movement (Σ of <c>Cash</c>-category accounts) and, for a cash flow, the moved
/// <c>None</c>-category accounts (<see cref="NotInCashFlow"/>, signed as a cash effect).
/// </summary>
public sealed record StatementResult(
    IReadOnlyList<StatementLineDto> Lines, IReadOnlyList<StatementAccountDto> Unclassified, IReadOnlyDictionary<string, decimal> Values, decimal Profit, decimal Cash,
    IReadOnlyList<StatementAccountDto> NotInCashFlow);

/// <summary>
/// Evaluates a statement layout over account totals (FinancialReports.md §1.1.4, §1.1.5, §1.5). Every account of the
/// statement lands on exactly one place: the first <c>Accounts</c> line (layout order) whose selector picks it, otherwise
/// <c>UNCLASSIFIED</c>. Accounts with rows but no reference data yet are on <c>UNCLASSIFIED</c> (R2).
/// <list type="bullet">
/// <item>BS / PL: the accounts of the statement's types; <c>UNCLASSIFIED</c> = debit − credit; <c>CurrentProfit</c> = −Σ income and expense.</item>
/// <item>CF (C4): balance-sheet accounts except the <c>Cash</c> and <c>None</c> categories; income / expense accounts only when a
/// non-cash line picks them (else they are part of the profit); <c>UNCLASSIFIED</c> = credit − debit (cash effect);
/// <c>NetProfit</c> = −Σ income and expense; <c>CashMovement</c> = Σ (debit − credit) of <c>Cash</c> accounts.</item>
/// </list>
/// Totals and checks are the signed sums of the lines they reference, evaluated once each (cycles are refused when saving).
/// </summary>
public static class StatementEvaluator
{
    private static readonly string[] ProfitTypes = ["INCOME", "EXPENSE"];

    public static StatementResult Evaluate(
        string kind, IReadOnlyList<LayoutLineSpec> specs, IReadOnlyList<ReportAccount> accounts, IReadOnlyList<ReportGroup> groups, IReadOnlyList<AccountUnitTotal> totals,
        IReadOnlyDictionary<Guid, ReportName>? units, bool byAccount, bool includeZero)
    {
        ArgumentNullException.ThrowIfNull(specs);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(totals);
        var cashFlow = kind == LayoutKinds.CashFlow;
        var types = LayoutKinds.AccountTypes(kind);
        var known = accounts.ToDictionary(a => a.Id);
        var groupMap = groups.ToDictionary(g => g.Id);
        var net = totals.GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.GroupBy(t => t.UnitId).ToDictionary(u => u.Key, u => u.Sum(t => t.Debit - t.Credit)));
        var accountLines = specs.Where(s => s.LineKind == LineKinds.Accounts).ToList();

        // Placement: line code per account of the statement (known accounts, unknown accounts with rows).
        var placed = new Dictionary<string, List<(Guid Id, ReportAccount? Account)>>(StringComparer.Ordinal);
        var candidates = cashFlow
            ? known.Values.Where(a => LayoutRules.CashFlowPlaced(a) || ProfitTypes.Contains(a.AccountTypeCode))
            : known.Values.Where(a => types.Contains(a.AccountTypeCode));
        foreach (var id in candidates.Select(a => a.Id).Union(net.Keys.Where(id => !known.ContainsKey(id))))
        {
            var account = known.GetValueOrDefault(id);
            var profitAccount = cashFlow && account is not null && ProfitTypes.Contains(account.AccountTypeCode);
            var line = account is null ? null : accountLines.FirstOrDefault(l => (!profitAccount || l.NonCash) && LayoutSelector.Picks(l, account, groupMap))?.Code;
            if (profitAccount && line is null)
            {
                continue; // part of the profit, not an adjustment
            }

            var code = line ?? LayoutRules.Unclassified;
            if (!placed.TryGetValue(code, out var list))
            {
                placed[code] = list = [];
            }

            list.Add((id, account));
        }

        var sign = specs.ToDictionary(s => s.Code, s => s.LineKind == LineKinds.Accounts && s.Sign == LineSigns.Reverse ? -1m : 1m, StringComparer.Ordinal);
        sign[LayoutRules.Unclassified] = cashFlow ? -1m : 1m;
        Amounts AccountAmount(Guid id, decimal factor) =>
            net.TryGetValue(id, out var byUnit) ? new Amounts(byUnit.Values.Sum() * factor, byUnit.ToDictionary(u => u.Key, u => u.Value * factor)) : Amounts.Zero;

        var values = new Dictionary<string, Amounts>(StringComparer.Ordinal);
        foreach (var (code, list) in placed)
        {
            values[code] = Amounts.Sum(list.Select(a => AccountAmount(a.Id, sign.GetValueOrDefault(code, 1m))));
        }

        values.TryAdd(LayoutRules.Unclassified, Amounts.Zero);
        var profit = Amounts.Sum(known.Values.Where(a => ProfitTypes.Contains(a.AccountTypeCode)).Select(a => AccountAmount(a.Id, -1m)));
        var cash = Amounts.Sum(known.Values.Where(a => a.CashFlowCategory == LayoutRules.CashCategory).Select(a => AccountAmount(a.Id, 1m)));
        var bySpec = specs.ToDictionary(s => s.Code, StringComparer.Ordinal);
        Amounts Value(string code, HashSet<string> visiting)
        {
            if (values.TryGetValue(code, out var v))
            {
                return v;
            }

            if (!bySpec.TryGetValue(code, out var spec) || !visiting.Add(code))
            {
                return Amounts.Zero;
            }

            v = spec.LineKind switch
            {
                LineKinds.CurrentProfit or LineKinds.NetProfit => profit,
                LineKinds.CashMovement => cash,
                LineKinds.Total or LineKinds.Check => Amounts.Sum(FormulaTerms(spec.Formula).Select(t => Value(t.Code, visiting).Times(t.Sign))),
                _ => Amounts.Zero,
            };
            visiting.Remove(code);
            return values[code] = v;
        }

        foreach (var s in specs)
        {
            Value(s.Code, []);
        }

        // Lines in tree order (children by sort order under their parent).
        var children = specs.ToLookup(s => s.ParentCode is { } p && bySpec.ContainsKey(p) ? p : null);
        var lines = new List<StatementLineDto>();
        void Walk(string? parent, int depth)
        {
            foreach (var s in children[parent])
            {
                var amount = s.LineKind == LineKinds.Heading ? (decimal?)null : values[s.Code].Total;
                if (s.LineKind == LineKinds.Heading || amount != 0 || s.ShowWhenZero || includeZero)
                {
                    var listed = byAccount && s.LineKind == LineKinds.Accounts ? Listed(placed.GetValueOrDefault(s.Code), sign[s.Code]) : null;
                    lines.Add(new StatementLineDto(s.Code, s.ParentCode, depth, s.LineKind, s.Label, amount, s.LineKind == LineKinds.Check && amount != 0,
                        s.LineKind == LineKinds.Heading ? null : Branches(values[s.Code]), listed));
                }

                Walk(s.Code, depth + 1);
            }
        }

        Walk(null, 1);
        var unclassified = Listed(placed.GetValueOrDefault(LayoutRules.Unclassified), sign[LayoutRules.Unclassified], keepActive: true) ?? [];
        var unclassifiedValue = values[LayoutRules.Unclassified];
        if (unclassifiedValue.Total != 0 || unclassified.Count > 0 || includeZero)
        {
            lines.Add(new StatementLineDto(LayoutRules.Unclassified, null, 1, LayoutRules.Unclassified, "Unclassified accounts", unclassifiedValue.Total, unclassifiedValue.Total != 0,
                Branches(unclassifiedValue), byAccount ? unclassified : null));
        }

        // Cash flow note: None-category balance-sheet accounts that moved (signed as a cash effect, credit − debit).
        var notInCashFlow = cashFlow
            ? Listed(known.Values.Where(a => types.Contains(a.AccountTypeCode) && a.CashFlowCategory == LayoutRules.NoneCategory).Select(a => (a.Id, (ReportAccount?)a)).ToList(), -1m)!
                .Where(a => a.Amount != 0).ToList()
            : [];
        return new StatementResult(lines, unclassified, values.ToDictionary(v => v.Key, v => v.Value.Total, StringComparer.Ordinal), profit.Total, cash.Total, notInCashFlow);

        IReadOnlyList<StatementAmountDto>? Branches(Amounts a) => units is null
            ? null
            : a.ByUnit.Select(u => new StatementAmountDto(u.Key, units.TryGetValue(u.Key, out var n) ? n.Code : null, u.Value)).OrderBy(b => b.UnitCode, StringComparer.OrdinalIgnoreCase).ToList();

        // Accounts of a line, signed as the line; zero amounts only with includeZero (the unclassified list also keeps active accounts).
        List<StatementAccountDto>? Listed(List<(Guid Id, ReportAccount? Account)>? list, decimal factor, bool keepActive = false) => list?
            .Select(a => (a.Account, Amount: AccountAmount(a.Id, factor), a.Id))
            .Where(a => a.Amount.Total != 0 || includeZero || a.Account is null || (keepActive && a.Account.Active))
            .Select(a => new StatementAccountDto(a.Id, a.Account?.Code ?? "?", a.Account?.Name ?? "Account not yet synchronised", a.Account is null, a.Amount.Total, Branches(a.Amount)))
            .OrderBy(a => a.IsUnsynchronised).ThenBy(a => a.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The signed terms of a formula (<c>+CODE -CODE …</c>; validated when saved).</summary>
    public static IEnumerable<(int Sign, string Code)> FormulaTerms(string? formula)
    {
        var text = (formula ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
        var i = 0;
        while (i < text.Length)
        {
            var sign = text[i] == '-' ? -1 : 1;
            var start = text[i] is '+' or '-' ? i + 1 : i;
            var end = start;
            while (end < text.Length && text[end] is not ('+' or '-'))
            {
                end++;
            }

            if (end > start)
            {
                yield return (sign, text[start..end]);
            }

            i = end;
        }
    }

    /// <summary>A company-wide amount and its split by branch.</summary>
    private sealed record Amounts(decimal Total, IReadOnlyDictionary<Guid, decimal> ByUnit)
    {
        public static Amounts Zero { get; } = new(0m, new Dictionary<Guid, decimal>());

        public Amounts Times(int factor) => new(Total * factor, ByUnit.ToDictionary(u => u.Key, u => u.Value * factor));

        public static Amounts Sum(IEnumerable<Amounts> parts)
        {
            var total = 0m;
            var byUnit = new Dictionary<Guid, decimal>();
            foreach (var p in parts)
            {
                total += p.Total;
                foreach (var (unit, amount) in p.ByUnit)
                {
                    byUnit[unit] = byUnit.GetValueOrDefault(unit) + amount;
                }
            }

            return new Amounts(total, byUnit);
        }
    }
}

/// <summary>
/// Comparatives (C4, §2.5, Y6–Y8): the compared range or date, and the merge of a comparative result into the current
/// statement (lines by code, accounts by id). Both results are evaluated with every line and account; zero rows are dropped
/// afterwards only when they are zero in both columns.
/// </summary>
public static class StatementComparison
{
    /// <summary>The comparative range of a period range; null with a reason when it does not exist.</summary>
    public static (ReportPeriod From, ReportPeriod To)? Range(IReadOnlyList<ReportPeriod> periods, ReportPeriod from, ReportPeriod to, string kind, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(periods);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        reason = null;
        var ordered = periods.OrderBy(p => p.StartDate).ToList();
        if (kind == ComparativeKinds.PreviousPeriod)
        {
            var first = ordered.FindIndex(p => p.Id == from.Id);
            var count = ordered.FindIndex(p => p.Id == to.Id) - first + 1;
            if (first - count >= 0)
            {
                return (ordered[first - count], ordered[first - 1]);
            }

            reason = $"The {count} period(s) before the range are not in the calendar.";
            return null;
        }

        // previousYear: the period with the same number in the previous financial year, for each end of the range.
        var years = ordered.GroupBy(p => p.YearId).Select(g => (Id: g.Key, Start: g.Min(p => p.StartDate))).OrderBy(y => y.Start).Select(y => y.Id).ToList();
        ReportPeriod? Shift(ReportPeriod p)
        {
            var index = years.IndexOf(p.YearId);
            return index > 0 ? ordered.FirstOrDefault(x => x.YearId == years[index - 1] && x.Number == p.Number) : null;
        }

        if (Shift(from) is { } a && Shift(to) is { } b)
        {
            return (a, b);
        }

        reason = "The previous financial year (or a period with the same number in it) is not in the calendar.";
        return null;
    }

    /// <summary>The comparative date of a balance sheet; null with a reason when it is outside the calendar.</summary>
    public static DateOnly? AsOf(IReadOnlyList<ReportPeriod> periods, IReadOnlyList<(DateOnly Start, DateOnly End)> years, DateOnly asOf, string kind, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(periods);
        ArgumentNullException.ThrowIfNull(years);
        reason = null;
        if (kind == ComparativeKinds.PreviousPeriod)
        {
            var ordered = periods.OrderBy(p => p.StartDate).ToList();
            var index = ordered.FindIndex(p => p.StartDate <= asOf && asOf <= p.EndDate);
            if (index > 0)
            {
                return ordered[index - 1].EndDate;
            }

            reason = "There is no period before the period of the date in the calendar.";
            return null;
        }

        var date = asOf.AddYears(-1); // 29 Feb -> 28 Feb
        if (periods.Any(p => p.StartDate <= date && date <= p.EndDate) || years.Any(y => y.Start <= date && date <= y.End))
        {
            return date;
        }

        reason = "The date one year earlier is outside every financial year of the company.";
        return null;
    }

    /// <summary>Lines of <paramref name="current"/> with the comparative amounts of <paramref name="comparative"/> (null = not available).</summary>
    public static IReadOnlyList<StatementLineDto> Merge(
        StatementResult current, StatementResult? comparative, IReadOnlyList<LayoutLineSpec> specs, bool includeZero)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(specs);
        var showWhenZero = specs.ToDictionary(s => s.Code, s => s.ShowWhenZero, StringComparer.Ordinal);
        var other = comparative?.Lines.ToDictionary(l => l.Code, StringComparer.Ordinal);
        var lines = new List<StatementLineDto>();
        foreach (var line in current.Lines)
        {
            var before = other?.GetValueOrDefault(line.Code);
            decimal? comparativeAmount = line.Amount is null || comparative is null ? null : before?.Amount ?? 0m;
            var accounts = line.Accounts is null ? null : MergeAccounts(line.Accounts, before?.Accounts, comparative is not null, includeZero);
            var keep = line.Kind == LineKinds.Heading || includeZero || line.Amount != 0 || (comparativeAmount ?? 0) != 0
                       || (line.Code == LayoutRules.Unclassified ? accounts is { Count: > 0 } : showWhenZero.GetValueOrDefault(line.Code, true));
            if (keep)
            {
                lines.Add(line with { Accounts = accounts, ComparativeAmount = comparativeAmount, Variance = line.Amount - comparativeAmount });
            }
        }

        return lines;
    }

    private static List<StatementAccountDto> MergeAccounts(IReadOnlyList<StatementAccountDto> current, IReadOnlyList<StatementAccountDto>? before, bool available, bool includeZero)
    {
        var previous = (before ?? []).ToDictionary(a => a.Id);
        var merged = current.Select(a => (Account: a, Before: previous.GetValueOrDefault(a.Id)?.Amount ?? 0m))
            .Concat((before ?? []).Where(b => current.All(a => a.Id != b.Id)).Select(b => (Account: b with { Amount = 0m, Branches = null }, Before: b.Amount)))
            .Select(x => x.Account with { ComparativeAmount = available ? x.Before : null, Variance = available ? x.Account.Amount - x.Before : null });
        return merged.Where(a => includeZero || a.IsUnsynchronised || a.Amount != 0 || (a.ComparativeAmount ?? 0) != 0)
            .OrderBy(a => a.IsUnsynchronised).ThenBy(a => a.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>The effective layout of the active company for a report: its own copy, else the standard of its setting (X4).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StatementLayouts(ILayoutStore layouts, IStatementStandardSettings standards)
{
    public async Task<StatementLayout> EffectiveAsync(Guid companyId, string kind, CancellationToken cancellationToken)
    {
        if (await layouts.CompanyCopyAsync(companyId, kind, cancellationToken) is { } copy)
        {
            return copy;
        }

        var standard = await standards.StandardAsync(companyId, cancellationToken);
        return await layouts.StandardAsync(standard, kind, cancellationToken)
               ?? throw new ConflictException(LayoutErrors.StandardMissing, $"No {standard} {kind} statement layout is installed.");
    }

    public static StatementLayoutRefDto Ref(StatementLayout layout) =>
        new(layout.Id, layout.StandardCode, layout.Name, layout.Version, !layout.IsStandard);
}

public static class GetProfitAndLossHandler
{
    private static readonly string[] Classes = [JournalClasses.Regular, JournalClasses.Opening];

    /// <summary>Profit and Loss: movement of the range, Regular and Opening journals (Closing excluded, so a closed year still shows its profit).</summary>
    public static async Task<ProfitAndLossDto> Handle(
        GetProfitAndLoss query, ReportGate gate, IReportReader reader, StatementLayouts layouts, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var periods = await reader.PeriodsAsync(company, cancellationToken);
        var range = ReportPeriods.Range(periods, query.PeriodFrom!.Value, query.PeriodTo!.Value);
        var layout = await layouts.EffectiveAsync(company, LayoutKinds.ProfitAndLoss, cancellationToken);
        var specs = layout.Specs();
        var accounts = await reader.AccountsAsync(company, cancellationToken);
        var groups = await reader.GroupsAsync(company, cancellationToken);
        var byBranch = query.Columns == "branch";
        var byAccount = query.Level == StatementLevel.Account;
        var compare = query.Comparative is not null;
        var known = accounts.ToDictionary(a => a.Id);
        var types = LayoutKinds.AccountTypes(LayoutKinds.ProfitAndLoss);

        // Net profit from the rows (layout-independent): every account of the statement, unsynchronised ones included.
        decimal NetProfit(IReadOnlyList<AccountUnitTotal> movement) =>
            -movement.Where(t => !known.TryGetValue(t.AccountId, out var a) || types.Contains(a.AccountTypeCode)).Sum(t => t.Debit - t.Credit);

        var movement = await reader.MovementAsync(company, report.Scope, range.From.StartDate, range.To.EndDate, Classes, cancellationToken);
        var units = byBranch ? await reader.UnitNamesAsync(movement.Select(t => t.UnitId).Distinct().ToList(), cancellationToken) : null;
        var result = StatementEvaluator.Evaluate(LayoutKinds.ProfitAndLoss, specs, accounts, groups, movement, units, byAccount, query.IncludeZero || compare);
        var lines = result.Lines;
        StatementComparativeDto? comparative = null;
        if (compare)
        {
            var kind = query.Comparative!;
            StatementResult? before = null;
            if (StatementComparison.Range(periods, range.From, range.To, kind, out var reason) is { } previous)
            {
                var previousMovement = await reader.MovementAsync(company, report.Scope, previous.From.StartDate, previous.To.EndDate, Classes, cancellationToken);
                before = StatementEvaluator.Evaluate(LayoutKinds.ProfitAndLoss, specs, accounts, groups, previousMovement, null, byAccount, includeZero: true);
                comparative = new StatementComparativeDto(kind, true, null, previous.From.Id, previous.To.Id, previous.From.StartDate, previous.To.EndDate, null, NetProfit(previousMovement));
            }
            else
            {
                comparative = new StatementComparativeDto(kind, false, reason, null, null, null, null, null);
            }

            lines = StatementComparison.Merge(result, before, specs, query.IncludeZero);
        }

        var meta = await gate.MetaAsync(report, movement.Any(t => !known.ContainsKey(t.AccountId)), cancellationToken);
        return new ProfitAndLossDto(range.From.Id, range.To.Id, range.From.StartDate, range.To.EndDate, query.Level ?? StatementLevel.Line, byBranch ? "branch" : "total",
            StatementLayouts.Ref(layout), lines, NetProfit(movement), result.Unclassified, comparative, !report.Scope.CompanyWide, meta);
    }
}

public static class GetBalanceSheetHandler
{
    /// <summary>Balance Sheet: cumulative balances as of the date, every journal class; the check is never plugged.</summary>
    public static async Task<BalanceSheetDto> Handle(GetBalanceSheet query, ReportGate gate, IReportReader reader, StatementLayouts layouts, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var asOf = query.AsOf!.Value;
        var periods = await reader.PeriodsAsync(company, cancellationToken);
        var years = await reader.YearSpansAsync(company, cancellationToken);
        ReportPeriods.RequireInCalendar(periods, years, asOf, "asOf");
        var layout = await layouts.EffectiveAsync(company, LayoutKinds.BalanceSheet, cancellationToken);
        var specs = layout.Specs();
        var accounts = await reader.AccountsAsync(company, cancellationToken);
        var groups = await reader.GroupsAsync(company, cancellationToken);
        var known = accounts.ToDictionary(a => a.Id);
        var byAccount = query.Level == StatementLevel.Account;
        var compare = query.Comparative is not null;
        var checkCode = specs.FirstOrDefault(s => s.LineKind == LineKinds.Check)?.Code;

        // Without a check line (an invalid company copy) the check is the sum of all rows: zero whenever the trial balance balances.
        (StatementResult Result, decimal CurrentProfit, decimal Check) Build(IReadOnlyList<AccountUnitTotal> balances, bool includeZero)
        {
            var result = StatementEvaluator.Evaluate(LayoutKinds.BalanceSheet, specs, accounts, groups, balances, null, byAccount, includeZero);
            var currentProfit = -balances.Where(t => known.TryGetValue(t.AccountId, out var a) && a.AccountTypeCode is "INCOME" or "EXPENSE").Sum(t => t.Debit - t.Credit);
            return (result, currentProfit, checkCode is not null ? result.Values[checkCode] : balances.Sum(t => t.Debit - t.Credit));
        }

        var balances = await reader.CumulativeAsync(company, report.Scope, asOf, null, cancellationToken);
        var current = Build(balances, query.IncludeZero || compare);
        var lines = current.Result.Lines;
        StatementComparativeDto? comparative = null;
        if (compare)
        {
            var kind = query.Comparative!;
            StatementResult? before = null;
            if (StatementComparison.AsOf(periods, years, asOf, kind, out var reason) is { } date)
            {
                var previous = Build(await reader.CumulativeAsync(company, report.Scope, date, null, cancellationToken), includeZero: true);
                before = previous.Result;
                comparative = new StatementComparativeDto(kind, true, null, null, null, null, null, date, CurrentProfit: previous.CurrentProfit, Check: previous.Check);
            }
            else
            {
                comparative = new StatementComparativeDto(kind, false, reason, null, null, null, null, null);
            }

            lines = StatementComparison.Merge(current.Result, before, specs, query.IncludeZero);
        }

        var meta = await gate.MetaAsync(report, balances.Any(t => !known.ContainsKey(t.AccountId)), cancellationToken);
        return new BalanceSheetDto(asOf, query.Level ?? StatementLevel.Line, StatementLayouts.Ref(layout), lines, current.CurrentProfit, current.Check, current.Check == 0,
            current.Result.Unclassified, comparative, !report.Scope.CompanyWide, meta);
    }
}
