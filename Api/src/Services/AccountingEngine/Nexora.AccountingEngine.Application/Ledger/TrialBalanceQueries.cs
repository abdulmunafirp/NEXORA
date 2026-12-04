using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingEngine.Application.Ledger;

/// <summary>Trial balance as of a date or for one period (PostingEngine.md §1.5). <c>Level</c>: <c>account</c> or <c>group:{depth}</c>.</summary>
public sealed record GetTrialBalance(DateOnly? AsOf, Guid? PeriodId, Guid? UnitId, string? Level, bool IncludeZero);

/// <summary>The same rows for CSV / PDF (audited).</summary>
public sealed record ExportTrialBalance(GetTrialBalance Criteria);

/// <summary>Balances compared with Σ GL rows per account, period and branch.</summary>
public sealed record VerifyTrialBalance;

/// <summary>Periods, branches and the deepest group level for the trial balance screen.</summary>
public sealed record GetTrialBalanceForm;

/// <summary>A row: an account, or a group at the requested depth. Debit / credit columns hold the positive side of a balance.</summary>
public sealed record TrialBalanceRowDto(Guid Id, string Code, string Name, string AccountTypeCode, string NormalBalance, bool IsGroup, bool Active,
    decimal OpeningDebit, decimal OpeningCredit, decimal PeriodDebit, decimal PeriodCredit, decimal ClosingDebit, decimal ClosingCredit, bool IsOpeningDifference = false);

/// <summary>
/// A trial balance. <c>Mode</c> is <c>asOf</c> or <c>period</c>; <c>Balanced</c> = Σ closing debit equals Σ closing credit (a branch-filtered trial
/// balance may not balance: journals span branches); <c>BranchFiltered</c> when a branch filter or a branch data scope limits the rows.
/// </summary>
public sealed record TrialBalanceDto(string Mode, DateOnly? AsOf, Guid? PeriodId, string? PeriodName, Guid? UnitId, string Level, IReadOnlyList<TrialBalanceRowDto> Rows,
    TrialBalanceRowDto Totals, bool Balanced, bool BranchFiltered);

public sealed record VerifyDto(bool Consistent, int CheckedRows, IReadOnlyList<BalanceDifference> Differences);

public sealed record TrialBalanceFormDto(IReadOnlyList<LedgerPeriod> Periods, IReadOnlyList<JournalBranchDto> Branches, int MaxGroupDepth);

public sealed class GetTrialBalanceValidator : AbstractValidator<GetTrialBalance>
{
    public GetTrialBalanceValidator() =>
        RuleFor(q => q).Must(q => q.AsOf.HasValue != q.PeriodId.HasValue).WithName("asOf").WithErrorCode("trial_balance.mode_invalid")
            .WithMessage("Give either an as-of date or a period.");
}

public sealed class ExportTrialBalanceValidator : AbstractValidator<ExportTrialBalance>
{
    public ExportTrialBalanceValidator() => RuleFor(q => q.Criteria).NotNull().SetValidator(new GetTrialBalanceValidator());
}

/// <summary>Builds trial balance rows from account totals and the chart.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class TrialBalanceBuilder(
    FinancialEntityGuard guard, ILedgerReader reader, IChartReader chart, IPeriodReader periods, IDataScope dataScope, ILogger<TrialBalanceBuilder> logger)
{
    private static readonly string[] TypeOrder = ["ASSET", "LIABILITY", "EQUITY", "INCOME", "EXPENSE"];

    public FinancialEntityGuard Guard => guard;

    public async Task<TrialBalanceDto> BuildAsync(Guid companyId, GetTrialBalance query, CancellationToken cancellationToken)
    {
        var depth = ParseLevel(query.Level);
        var snapshot = await chart.GetChartAsync(companyId, cancellationToken);
        var (opening, movement, period) = await TotalsAsync(companyId, query, cancellationToken);
        var rows = Rows(snapshot, opening, movement, depth, query.IncludeZero);
        var totals = Total(rows);
        var branchFiltered = query.UnitId is not null || dataScope.IsIgnored is false && dataScope.Current is { AllUnits: false };
        var balanced = totals.ClosingDebit == totals.ClosingCredit;
        if (!balanced && !branchFiltered)
        {
            LogUnbalanced(logger, companyId, totals.ClosingDebit, totals.ClosingCredit);
        }

        return new TrialBalanceDto(period is null ? "asOf" : "period", query.AsOf, period?.Id, period?.Name, query.UnitId, depth is null ? "account" : $"group:{depth}",
            rows, totals, balanced, branchFiltered);
    }

    private async Task<(IReadOnlyList<AccountTotal> Opening, IReadOnlyList<AccountTotal> Movement, LedgerPeriod? Period)> TotalsAsync(
        Guid companyId, GetTrialBalance query, CancellationToken cancellationToken)
    {
        if (query.AsOf is { } asOf)
        {
            return ([], await reader.TotalsThroughAsync(companyId, null, query.UnitId, asOf, cancellationToken), null);
        }

        var period = await periods.GetAsync(companyId, query.PeriodId!.Value, cancellationToken) ?? throw new NotFoundException("Financial period", query.PeriodId.Value);
        var opening = await reader.TotalsThroughAsync(companyId, null, query.UnitId, period.StartDate.AddDays(-1), cancellationToken);
        return (opening, await reader.PeriodTotalsAsync(companyId, period.Id, query.UnitId, cancellationToken), period);
    }

    private static List<TrialBalanceRowDto> Rows(ChartSnapshot chart, IReadOnlyList<AccountTotal> opening, IReadOnlyList<AccountTotal> movement, int? depth, bool includeZero)
    {
        var open = opening.ToDictionary(t => t.AccountId);
        var move = movement.ToDictionary(t => t.AccountId);
        var accountRows = chart.Accounts
            .Select(a => AccountRow(a, open.GetValueOrDefault(a.Id), move.GetValueOrDefault(a.Id)))
            .Where(r => includeZero || r.OpeningDebit + r.OpeningCredit + r.PeriodDebit + r.PeriodCredit + r.ClosingDebit + r.ClosingCredit != 0)
            .ToList();
        var rows = depth is { } d ? RollUp(chart, accountRows, d) : accountRows;
        return rows.OrderBy(r => Array.IndexOf(TypeOrder, r.AccountTypeCode) is var i and >= 0 ? i : TypeOrder.Length)
            .ThenBy(r => r.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static TrialBalanceRowDto AccountRow(ChartAccountFacts account, AccountTotal? opening, AccountTotal? movement)
    {
        var openNet = opening?.Net ?? 0m;
        var closeNet = openNet + (movement?.Net ?? 0m);
        return new TrialBalanceRowDto(account.Id, account.Code, account.Name, account.AccountTypeCode, account.NormalBalance, false, account.Active,
            Math.Max(openNet, 0), Math.Max(-openNet, 0), movement?.Debit ?? 0, movement?.Credit ?? 0, Math.Max(closeNet, 0), Math.Max(-closeNet, 0), account.IsOpeningDifference);
    }

    /// <summary>Accounts summed into their ancestor group at <paramref name="depth"/> (or their own group when it is shallower).</summary>
    private static List<TrialBalanceRowDto> RollUp(ChartSnapshot chart, IReadOnlyList<TrialBalanceRowDto> accountRows, int depth)
    {
        var groups = chart.Groups.ToDictionary(g => g.Id);
        var accountGroup = chart.Accounts.ToDictionary(a => a.Id, a => a.GroupId);
        ChartGroupFacts Target(Guid accountId)
        {
            var group = groups[accountGroup[accountId]];
            var ids = group.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToList();
            return groups[ids[Math.Min(depth, ids.Count) - 1]];
        }

        return accountRows.GroupBy(r => Target(r.Id)).Select(g =>
        {
            var openNet = g.Sum(r => r.OpeningDebit - r.OpeningCredit);
            var closeNet = g.Sum(r => r.ClosingDebit - r.ClosingCredit);
            return new TrialBalanceRowDto(g.Key.Id, g.Key.Code, g.Key.Name, g.Key.AccountTypeCode, string.Empty, true, g.Key.Active, Math.Max(openNet, 0), Math.Max(-openNet, 0),
                g.Sum(r => r.PeriodDebit), g.Sum(r => r.PeriodCredit), Math.Max(closeNet, 0), Math.Max(-closeNet, 0));
        }).ToList();
    }

    private static TrialBalanceRowDto Total(IReadOnlyList<TrialBalanceRowDto> rows) => new(Guid.Empty, string.Empty, "Total", string.Empty, string.Empty, false, true,
        rows.Sum(r => r.OpeningDebit), rows.Sum(r => r.OpeningCredit), rows.Sum(r => r.PeriodDebit), rows.Sum(r => r.PeriodCredit),
        rows.Sum(r => r.ClosingDebit), rows.Sum(r => r.ClosingCredit));

    private static int? ParseLevel(string? level)
    {
        if (string.IsNullOrWhiteSpace(level) || level == "account")
        {
            return null;
        }

        return level.StartsWith("group:", StringComparison.Ordinal) && int.TryParse(level[6..], NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d >= 1
            ? d
            : throw new ValidationException([new ValidationFailure("level", "Level is 'account' or 'group:{depth}' with depth 1 or more.") { ErrorCode = "trial_balance.level_invalid" }]);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The company trial balance of {CompanyId} does not balance: debit {Debit}, credit {Credit}. Run /trial-balance/verify.")]
    private static partial void LogUnbalanced(ILogger logger, Guid companyId, decimal debit, decimal credit);
}

public static class GetTrialBalanceHandler
{
    public static async Task<TrialBalanceDto> Handle(GetTrialBalance query, TrialBalanceBuilder builder, CancellationToken cancellationToken)
    {
        var company = await builder.Guard.RequireCompanyAsync(cancellationToken);
        return await builder.BuildAsync(company.Id, query, cancellationToken);
    }
}

public static class ExportTrialBalanceHandler
{
    public static async Task<ExportResult<TrialBalanceRowDto>> Handle(
        ExportTrialBalance query, TrialBalanceBuilder builder, IOptions<ExportOptions> options, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await builder.Guard.RequireCompanyAsync(cancellationToken);
        var tb = await builder.BuildAsync(company.Id, query.Criteria, cancellationToken);
        var result = ExportResult<TrialBalanceRowDto>.FromList(tb.Rows, options.Value.MaxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "accounts.trial-balance.exported", "TrialBalance", result, new Dictionary<string, object?>
        {
            ["asOf"] = query.Criteria.AsOf?.ToString("yyyy-MM-dd"), ["periodId"] = query.Criteria.PeriodId, ["unitId"] = query.Criteria.UnitId, ["level"] = tb.Level,
            ["includeZero"] = query.Criteria.IncludeZero, ["balanced"] = tb.Balanced,
        }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class VerifyTrialBalanceHandler
{
    public static async Task<VerifyDto> Handle(VerifyTrialBalance query, FinancialEntityGuard guard, ILedgerReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var (differences, checkedRows) = await reader.VerifyAsync(company.Id, cancellationToken);
        return new VerifyDto(differences.Count == 0, checkedRows, differences);
    }
}

public static class GetTrialBalanceFormHandler
{
    public static async Task<TrialBalanceFormDto> Handle(
        GetTrialBalanceForm query, FinancialEntityGuard guard, IChartReader chart, IPeriodReader periods, IDataScope dataScope, IAccountingOrganizationRepository organizations,
        IOrganizationDirectory directory, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var list = await periods.ListAsync(company.Id, today.AddYears(-3), today.AddYears(1), cancellationToken);
        var branches = await GetJournalFormBranchesHandler.Handle(new GetJournalFormBranches(), guard, dataScope, organizations, directory, timeProvider, cancellationToken);
        var groups = (await chart.GetChartAsync(company.Id, cancellationToken)).Groups;
        return new TrialBalanceFormDto(list, branches, groups.Count == 0 ? 1 : groups.Max(g => g.Depth));
    }
}
