using FluentValidation;
using Nexora.Reporting.Application.Layouts;
using Nexora.Reporting.Domain.Layouts;
using Nexora.Reporting.Domain.Ledger;

namespace Nexora.Reporting.Application.Reports;

/// <summary>Cash Flow statement, indirect method, over a range of whole periods (FinancialReports.md §1.5, C4).</summary>
public sealed record GetCashFlow(Guid? PeriodFrom, Guid? PeriodTo, string? Level, IReadOnlyList<Guid>? UnitIds, bool IncludeZero, string? Columns, string? Comparative);

/// <summary>
/// The cash flow answer. <see cref="Check"/> is the layout's check line (net change − cash movement; never plugged).
/// <see cref="OpeningCash"/> includes the Opening-class cash rows inside the range (Y3), so
/// <see cref="CashReconciles"/> = opening + cash movement = closing. <see cref="NotInCashFlow"/> lists moved accounts of the
/// <c>None</c> category (Y5): they are on no line, so a cash effect of theirs shows as a check difference.
/// </summary>
public sealed record CashFlowDto(
    Guid PeriodFrom, Guid PeriodTo, DateOnly From, DateOnly To, string Level, string Columns, StatementLayoutRefDto Layout, IReadOnlyList<StatementLineDto> Lines,
    decimal NetProfit, decimal CashMovement, decimal Check, bool CheckPassed, decimal OpeningCash, decimal ClosingCash, bool CashReconciles,
    IReadOnlyList<StatementAccountDto> Unclassified, IReadOnlyList<StatementAccountDto> NotInCashFlow, StatementComparativeDto? Comparative, bool BranchFiltered, ReportMeta Meta);

public sealed class GetCashFlowValidator : AbstractValidator<GetCashFlow>
{
    public GetCashFlowValidator()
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

public static class GetCashFlowHandler
{
    private static readonly string[] Regular = [JournalClasses.Regular];
    private static readonly string[] Opening = [JournalClasses.Opening];

    /// <summary>
    /// Cash Flow (§2.1 of the C4 plan): every movement is the Regular class of the range (Opening and Closing excluded, Y4);
    /// opening cash = cash balances before the range plus Opening-class cash rows inside it; closing cash = cash balances
    /// at the range end. All reads in one snapshot (D1), comparative included.
    /// </summary>
    public static async Task<CashFlowDto> Handle(GetCashFlow query, ReportGate gate, IReportReader reader, StatementLayouts layouts, CancellationToken cancellationToken)
    {
        await using var report = await gate.OpenAsync(query.UnitIds, cancellationToken);
        var company = report.CompanyId;
        var periods = await reader.PeriodsAsync(company, cancellationToken);
        var range = ReportPeriods.Range(periods, query.PeriodFrom!.Value, query.PeriodTo!.Value);
        var layout = await layouts.EffectiveAsync(company, LayoutKinds.CashFlow, cancellationToken);
        var specs = layout.Specs();
        var accounts = await reader.AccountsAsync(company, cancellationToken);
        var groups = await reader.GroupsAsync(company, cancellationToken);
        var known = accounts.ToDictionary(a => a.Id);
        var cashIds = accounts.Where(a => a.CashFlowCategory == LayoutRules.CashCategory).Select(a => a.Id).ToList();
        var byBranch = query.Columns == "branch";
        var byAccount = query.Level == StatementLevel.Account;
        var compare = query.Comparative is not null;
        var checkCode = specs.FirstOrDefault(s => s.LineKind == LineKinds.Check)?.Code;

        async Task<Figures> BuildAsync(DateOnly from, DateOnly to, bool withUnits, bool includeZero)
        {
            var movement = await reader.MovementAsync(company, report.Scope, from, to, Regular, cancellationToken);
            var units = withUnits ? await reader.UnitNamesAsync(movement.Select(t => t.UnitId).Distinct().ToList(), cancellationToken) : null;
            var result = StatementEvaluator.Evaluate(LayoutKinds.CashFlow, specs, accounts, groups, movement, units, byAccount, includeZero);
            decimal opening = 0, closing = 0;
            if (cashIds.Count > 0)
            {
                opening = Net(await reader.CumulativeAsync(company, report.Scope, from.AddDays(-1), cashIds, cancellationToken))
                          + Net((await reader.MovementAsync(company, report.Scope, from, to, Opening, cancellationToken)).Where(t => cashIds.Contains(t.AccountId)));
                closing = Net(await reader.CumulativeAsync(company, report.Scope, to, cashIds, cancellationToken));
            }

            // Without a check line (an invalid company copy): every non-cash movement against the cash movement (zero when all rows balance).
            var check = checkCode is not null ? result.Values[checkCode] : -Net(movement);
            return new Figures(result, movement, check, opening, closing);
        }

        var current = await BuildAsync(range.From.StartDate, range.To.EndDate, byBranch, query.IncludeZero || compare);
        var lines = current.Result.Lines;
        StatementComparativeDto? comparative = null;
        if (compare)
        {
            var kind = query.Comparative!;
            StatementResult? before = null;
            if (StatementComparison.Range(periods, range.From, range.To, kind, out var reason) is { } previous)
            {
                var p = await BuildAsync(previous.From.StartDate, previous.To.EndDate, withUnits: false, includeZero: true);
                before = p.Result;
                comparative = new StatementComparativeDto(kind, true, null, previous.From.Id, previous.To.Id, previous.From.StartDate, previous.To.EndDate, null,
                    NetProfit: p.Result.Profit, Check: p.Check, CashMovement: p.Result.Cash, OpeningCash: p.Opening, ClosingCash: p.Closing);
            }
            else
            {
                comparative = new StatementComparativeDto(kind, false, reason, null, null, null, null, null);
            }

            lines = StatementComparison.Merge(current.Result, before, specs, query.IncludeZero);
        }

        var meta = await gate.MetaAsync(report, current.Movement.Any(t => !known.ContainsKey(t.AccountId)), cancellationToken);
        return new CashFlowDto(range.From.Id, range.To.Id, range.From.StartDate, range.To.EndDate, query.Level ?? StatementLevel.Line, byBranch ? "branch" : "total",
            StatementLayouts.Ref(layout), lines, current.Result.Profit, current.Result.Cash, current.Check, current.Check == 0, current.Opening, current.Closing,
            current.Opening + current.Result.Cash == current.Closing, current.Result.Unclassified, current.Result.NotInCashFlow, comparative, !report.Scope.CompanyWide, meta);
    }

    private static decimal Net(IEnumerable<AccountUnitTotal> totals) => totals.Sum(t => t.Debit - t.Credit);

    private sealed record Figures(StatementResult Result, IReadOnlyList<AccountUnitTotal> Movement, decimal Check, decimal Opening, decimal Closing);
}
