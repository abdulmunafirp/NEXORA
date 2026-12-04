using Nexora.AccountingEngine.Domain.Ledger;

namespace Nexora.AccountingEngine.Application.Ledger;

/// <summary>A group of the chart (from <c>AccountLookup.GetChart</c>); <see cref="Path"/> is <c>/rootId/.../id/</c>, depth 1 = root.</summary>
public sealed record ChartGroupFacts(Guid Id, Guid? ParentId, string Code, string Name, string AccountTypeCode, string Path, int Depth, bool Active);

/// <summary>An account of the chart (inactive ones included: they may carry balances).</summary>
public sealed record ChartAccountFacts(Guid Id, Guid GroupId, string Code, string Name, string AccountTypeCode, string NormalBalance, bool Active, bool IsOpeningDifference = false);

/// <summary>The company's chart (D4: read through gRPC, no local replica).</summary>
public sealed record ChartSnapshot(IReadOnlyList<ChartGroupFacts> Groups, IReadOnlyList<ChartAccountFacts> Accounts);

/// <summary>The full chart through <c>AccountLookup.GetChart</c>.</summary>
public interface IChartReader
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">Accounting Configuration did not answer.</exception>
    Task<ChartSnapshot> GetChartAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>A period from <c>PeriodService</c>.</summary>
public sealed record LedgerPeriod(Guid Id, Guid YearId, string YearCode, int Number, string Name, DateOnly StartDate, DateOnly EndDate, string Status);

/// <summary>Periods through <c>PeriodService</c>.</summary>
public interface IPeriodReader
{
    /// <summary>Periods overlapping the range, in date order.</summary>
    Task<IReadOnlyList<LedgerPeriod>> ListAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>A known period, or null.</summary>
    Task<LedgerPeriod?> GetAsync(Guid organizationId, Guid periodId, CancellationToken cancellationToken);
}

/// <summary>Σ base debit and credit of one account.</summary>
public sealed record AccountTotal(Guid AccountId, decimal Debit, decimal Credit)
{
    public decimal Net => Debit - Credit;
}

/// <summary>Filters of a ledger line page.</summary>
public sealed record LedgerLineQuery(Guid OrganizationId, Guid AccountId, Guid? UnitId, DateOnly From, DateOnly To, int PageNumber, int PageSize);

/// <summary>A page of ledger rows with what the running balance needs.</summary>
/// <param name="Rows">GL rows of the page in ledger order (date, number, line).</param>
/// <param name="Total">Rows in the whole range.</param>
/// <param name="BeforePage">Σ (debit − credit) of the range's rows before the page.</param>
/// <param name="RangeDebit">Σ base debit of the whole range.</param>
/// <param name="RangeCredit">Σ base credit of the whole range.</param>
public sealed record LedgerLinePage(IReadOnlyList<GlEntry> Rows, long Total, decimal BeforePage, decimal RangeDebit, decimal RangeCredit);

/// <summary>A balance row that differs from Σ of its GL rows (verify).</summary>
public sealed record BalanceDifference(Guid AccountId, Guid PeriodId, Guid UnitId, decimal BalanceDebit, decimal BalanceCredit, decimal GlDebit, decimal GlCredit);

/// <summary>
/// Reads of the general ledger and the balances, through the data-scope filters (company and branches of the caller).
/// "Through" dates are inclusive: whole periods ending on or before the date come from <c>account_balances</c>, the rest of
/// the period containing the date from <c>gl_entries</c>.
/// </summary>
public interface ILedgerReader
{
    /// <summary>Totals per account of everything posted up to and including <paramref name="through"/>.</summary>
    Task<IReadOnlyList<AccountTotal>> TotalsThroughAsync(Guid organizationId, Guid? accountId, Guid? unitId, DateOnly through, CancellationToken cancellationToken);

    /// <summary>Totals per account posted in one period.</summary>
    Task<IReadOnlyList<AccountTotal>> PeriodTotalsAsync(Guid organizationId, Guid periodId, Guid? unitId, CancellationToken cancellationToken);

    Task<LedgerLinePage> LinesAsync(LedgerLineQuery query, CancellationToken cancellationToken);

    /// <summary>Balance rows whose totals differ from Σ of their GL rows (also GL groups without a balance row).</summary>
    Task<(IReadOnlyList<BalanceDifference> Differences, int CheckedRows)> VerifyAsync(Guid organizationId, CancellationToken cancellationToken);
}
