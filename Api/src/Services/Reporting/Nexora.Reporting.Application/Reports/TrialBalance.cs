using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.Reporting.Application.Reports;

/// <summary>Error codes of the report parameters (FinancialReports.md §1.8).</summary>
public static class ReportErrors
{
    public const string ModeInvalid = "report.mode_invalid";
    public const string RangeInvalid = "report.range_invalid";
    public const string LevelInvalid = "report.level_invalid";
    public const string ColumnsInvalid = "report.columns_invalid";
    public const string DateOutsideCalendar = "report.date_outside_calendar";
    public const string AccountRequired = "ledger.account_required";

    public static ValidationException Invalid(string property, string code, string message) =>
        new([new ValidationFailure(property, message) { ErrorCode = code }]);
}

/// <summary>Trial Balance (FinancialReports.md §1.3): as of a date, or for a range of whole periods.</summary>
public sealed record GetReportTrialBalance(
    DateOnly? AsOf, Guid? PeriodFrom, Guid? PeriodTo, string? Level, IReadOnlyList<Guid>? UnitIds, bool IncludeZero, string? Columns, string? Comparative = null);

/// <summary>Closing debit / credit of one branch (<c>columns=branch</c>).</summary>
public sealed record TrialBalanceBranchDto(Guid UnitId, string? UnitCode, decimal ClosingDebit, decimal ClosingCredit);

/// <summary>An account or group row; the debit / credit columns hold the positive side of each net amount (as the Engine).</summary>
public sealed record ReportTrialBalanceRowDto(
    Guid Id, string Code, string Name, string AccountTypeCode, string? NormalBalance, bool IsGroup, bool Active, bool IsOpeningDifference, bool IsUnsynchronised,
    decimal OpeningDebit, decimal OpeningCredit, decimal PeriodDebit, decimal PeriodCredit, decimal ClosingDebit, decimal ClosingCredit,
    IReadOnlyList<TrialBalanceBranchDto>? Branches);

public sealed record ReportTrialBalanceDto(
    string Mode, DateOnly? AsOf, Guid? PeriodFrom, Guid? PeriodTo, DateOnly? From, DateOnly? To, string Level, string Columns,
    IReadOnlyList<ReportTrialBalanceRowDto> Rows, ReportTrialBalanceRowDto Totals, bool Balanced, bool BranchFiltered, ReportMeta Meta);

public sealed class GetReportTrialBalanceValidator : AbstractValidator<GetReportTrialBalance>
{
    public GetReportTrialBalanceValidator()
    {
        RuleFor(q => q).Must(q => q.AsOf.HasValue != (q.PeriodFrom.HasValue || q.PeriodTo.HasValue) && q.PeriodFrom.HasValue == q.PeriodTo.HasValue)
            .WithName("asOf").WithErrorCode(ReportErrors.ModeInvalid).WithMessage("Give either an as-of date or a period range (periodFrom and periodTo).");
        RuleFor(q => q.Level).Must(l => TrialBalanceLevel.TryParse(l, out _))
            .WithErrorCode(ReportErrors.LevelInvalid).WithMessage("Level is 'account' or 'group:{depth}' with depth 1 or more.");
        RuleFor(q => q.Columns).Must(c => c is null or "total" or "branch")
            .WithErrorCode(ReportErrors.ColumnsInvalid).WithMessage("Columns is 'total' or 'branch'.");
        RuleFor(q => q.Comparative).Null().WithErrorCode(StatementErrors.ParameterUnsupported).WithMessage("The Trial Balance has no comparatives (C4 Y9).");
    }
}

/// <summary><c>account</c> (null depth) or <c>group:{depth}</c>.</summary>
public static class TrialBalanceLevel
{
    public static bool TryParse(string? level, out int? depth)
    {
        depth = null;
        if (string.IsNullOrWhiteSpace(level) || level == "account")
        {
            return true;
        }

        if (level.StartsWith("group:", StringComparison.Ordinal) && int.TryParse(level[6..], NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d >= 1)
        {
            depth = d;
            return true;
        }

        return false;
    }
}

/// <summary>Shared period checks of the reports.</summary>
public static class ReportPeriods
{
    /// <summary>The two periods of a range (404 when unknown, 400 when reversed).</summary>
    public static (ReportPeriod From, ReportPeriod To) Range(IReadOnlyList<ReportPeriod> periods, Guid fromId, Guid toId)
    {
        var from = periods.FirstOrDefault(p => p.Id == fromId) ?? throw new NotFoundException("Financial period", fromId);
        var to = periods.FirstOrDefault(p => p.Id == toId) ?? throw new NotFoundException("Financial period", toId);
        if (from.StartDate > to.StartDate)
        {
            throw ReportErrors.Invalid("periodTo", ReportErrors.RangeInvalid, "The last period must not be before the first period.");
        }

        return (from, to);
    }

    /// <summary>The date lies in a financial year or a known period (a period not yet synchronised does not refuse its dates – R2).</summary>
    public static void RequireInCalendar(IReadOnlyList<ReportPeriod> periods, IReadOnlyList<(DateOnly Start, DateOnly End)> years, DateOnly date, string property)
    {
        if (!periods.Any(p => p.StartDate <= date && date <= p.EndDate) && !years.Any(y => y.Start <= date && date <= y.End))
        {
            throw ReportErrors.Invalid(property, ReportErrors.DateOutsideCalendar, "The date is outside every financial year of the company.");
        }
    }
}

/// <summary>Builds the Trial Balance – the same rules as the Engine trial balance (PostingEngine.md §1.5) on the reporting store.</summary>
public static class GetReportTrialBalanceHandler
{
    private static readonly string[] TypeOrder = ["ASSET", "LIABILITY", "EQUITY", "INCOME", "EXPENSE"];

    public static async Task<ReportTrialBalanceDto> Handle(GetReportTrialBalance query, ReportGate gate, IReportReader reader, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var periods = await reader.PeriodsAsync(company, cancellationToken);
        TrialBalanceLevel.TryParse(query.Level, out var depth);

        IReadOnlyList<AccountUnitTotal> opening = [];
        IReadOnlyList<AccountUnitTotal> movement;
        DateOnly? from = null;
        DateOnly? to = null;
        if (query.AsOf is { } asOf)
        {
            ReportPeriods.RequireInCalendar(periods, await reader.YearSpansAsync(company, cancellationToken), asOf, "asOf");
            movement = await reader.CumulativeAsync(company, report.Scope, asOf, null, cancellationToken);
        }
        else
        {
            var range = ReportPeriods.Range(periods, query.PeriodFrom!.Value, query.PeriodTo!.Value);
            from = range.From.StartDate;
            to = range.To.EndDate;
            opening = await reader.CumulativeAsync(company, report.Scope, range.From.StartDate.AddDays(-1), null, cancellationToken);
            movement = await reader.MovementAsync(company, report.Scope, range.From.StartDate, range.To.EndDate, null, cancellationToken);
        }

        var accounts = await reader.AccountsAsync(company, cancellationToken);
        var byBranch = query.Columns == "branch";
        var units = byBranch ? await reader.UnitNamesAsync(opening.Concat(movement).Select(t => t.UnitId).Distinct().ToList(), cancellationToken) : null;
        var rows = AccountRows(accounts, opening, movement, units, query.IncludeZero);
        if (depth is { } d)
        {
            rows = RollUp(await reader.GroupsAsync(company, cancellationToken), accounts, rows, d);
        }

        rows = rows.OrderBy(r => Array.IndexOf(TypeOrder, r.AccountTypeCode) is var i and >= 0 ? i : TypeOrder.Length)
            .ThenBy(r => r.IsUnsynchronised).ThenBy(r => r.Code, StringComparer.OrdinalIgnoreCase).ToList();
        var totals = Total(rows);
        var meta = await gate.MetaAsync(report, rows.Any(r => r.IsUnsynchronised), cancellationToken);
        return new ReportTrialBalanceDto(query.AsOf is null ? "range" : "asOf", query.AsOf, query.PeriodFrom, query.PeriodTo, from, to,
            depth is null ? "account" : $"group:{depth}", byBranch ? "branch" : "total", rows, totals, totals.ClosingDebit == totals.ClosingCredit, !report.Scope.CompanyWide, meta);
    }

    /// <summary>One row per account of the chart, plus accounts that have rows but are not synchronised yet (R2).</summary>
    private static List<ReportTrialBalanceRowDto> AccountRows(
        IReadOnlyList<ReportAccount> accounts, IReadOnlyList<AccountUnitTotal> opening, IReadOnlyList<AccountUnitTotal> movement,
        IReadOnlyDictionary<Guid, ReportName>? units, bool includeZero)
    {
        var open = opening.GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var move = movement.GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.ToList());
        var known = accounts.ToDictionary(a => a.Id);
        var ids = known.Keys.Union(open.Keys).Union(move.Keys).ToList();
        var rows = new List<ReportTrialBalanceRowDto>();
        foreach (var id in ids)
        {
            var o = open.GetValueOrDefault(id) ?? [];
            var m = move.GetValueOrDefault(id) ?? [];
            var openNet = o.Sum(t => t.Debit - t.Credit);
            var debit = m.Sum(t => t.Debit);
            var credit = m.Sum(t => t.Credit);
            var closeNet = openNet + debit - credit;
            IReadOnlyList<TrialBalanceBranchDto>? branches = units is null ? null : o.Select(t => (t.UnitId, Net: t.Debit - t.Credit)).Concat(m.Select(t => (t.UnitId, Net: t.Debit - t.Credit)))
                .GroupBy(t => t.UnitId).Select(g => (Unit: g.Key, Net: g.Sum(t => t.Net)))
                .Select(b => new TrialBalanceBranchDto(b.Unit, units.TryGetValue(b.Unit, out var n) ? n.Code : null, Math.Max(b.Net, 0), Math.Max(-b.Net, 0)))
                .OrderBy(b => b.UnitCode, StringComparer.OrdinalIgnoreCase).ToList();
            var row = known.TryGetValue(id, out var a)
                ? new ReportTrialBalanceRowDto(a.Id, a.Code, a.Name, a.AccountTypeCode, a.NormalBalance, false, a.Active, a.IsOpeningDifference, false,
                    Math.Max(openNet, 0), Math.Max(-openNet, 0), debit, credit, Math.Max(closeNet, 0), Math.Max(-closeNet, 0), branches)
                : new ReportTrialBalanceRowDto(id, "?", "Account not yet synchronised", string.Empty, null, false, true, false, true,
                    Math.Max(openNet, 0), Math.Max(-openNet, 0), debit, credit, Math.Max(closeNet, 0), Math.Max(-closeNet, 0), branches);
            if (includeZero || row.OpeningDebit + row.OpeningCredit + row.PeriodDebit + row.PeriodCredit + row.ClosingDebit + row.ClosingCredit != 0 || row.IsUnsynchronised)
            {
                rows.Add(row);
            }
        }

        return rows;
    }

    /// <summary>Accounts summed into their ancestor group at the depth (or their own group when shallower), as the Engine; unsynchronised accounts stay rows.</summary>
    private static List<ReportTrialBalanceRowDto> RollUp(IReadOnlyList<ReportGroup> groups, IReadOnlyList<ReportAccount> accounts, List<ReportTrialBalanceRowDto> rows, int depth)
    {
        var byId = groups.ToDictionary(g => g.Id);
        var accountGroup = accounts.ToDictionary(a => a.Id, a => a.GroupId);
        ReportGroup? Target(Guid accountId)
        {
            if (!accountGroup.TryGetValue(accountId, out var groupId) || !byId.TryGetValue(groupId, out var group))
            {
                return null;
            }

            var ids = group.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty).Where(byId.ContainsKey).ToList();
            return ids.Count == 0 ? group : byId[ids[Math.Min(depth, ids.Count) - 1]];
        }

        var result = new List<ReportTrialBalanceRowDto>();
        foreach (var g in rows.GroupBy(r => r.IsUnsynchronised ? null : Target(r.Id)))
        {
            if (g.Key is null)
            {
                result.AddRange(g);
                continue;
            }

            var openNet = g.Sum(r => r.OpeningDebit - r.OpeningCredit);
            var closeNet = g.Sum(r => r.ClosingDebit - r.ClosingCredit);
            var branches = g.Any(r => r.Branches is not null)
                ? g.SelectMany(r => r.Branches ?? []).GroupBy(b => (b.UnitId, b.UnitCode)).Select(b => (b.Key, Net: b.Sum(x => x.ClosingDebit - x.ClosingCredit)))
                    .Select(b => new TrialBalanceBranchDto(b.Key.UnitId, b.Key.UnitCode, Math.Max(b.Net, 0), Math.Max(-b.Net, 0))).OrderBy(b => b.UnitCode, StringComparer.OrdinalIgnoreCase).ToList()
                : null;
            result.Add(new ReportTrialBalanceRowDto(g.Key.Id, g.Key.Code, g.Key.Name, g.Key.AccountTypeCode, null, true, g.Key.Active, false, false,
                Math.Max(openNet, 0), Math.Max(-openNet, 0), g.Sum(r => r.PeriodDebit), g.Sum(r => r.PeriodCredit), Math.Max(closeNet, 0), Math.Max(-closeNet, 0), branches));
        }

        return result;
    }

    private static ReportTrialBalanceRowDto Total(IReadOnlyList<ReportTrialBalanceRowDto> rows) => new(
        Guid.Empty, string.Empty, "Total", string.Empty, null, false, true, false, false,
        rows.Sum(r => r.OpeningDebit), rows.Sum(r => r.OpeningCredit), rows.Sum(r => r.PeriodDebit), rows.Sum(r => r.PeriodCredit),
        rows.Sum(r => r.ClosingDebit), rows.Sum(r => r.ClosingCredit), null);
}
