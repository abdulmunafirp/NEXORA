namespace Nexora.Reporting.Application.Reports;

/// <summary>Debit / credit totals of one account in one branch.</summary>
public sealed record AccountUnitTotal(Guid AccountId, Guid UnitId, decimal Debit, decimal Credit);

/// <summary>A financial period of the company (reference projection).</summary>
public sealed record ReportPeriod(Guid Id, Guid YearId, int Number, string Name, DateOnly StartDate, DateOnly EndDate);

/// <summary>An account of the company (reference projection).</summary>
public sealed record ReportAccount(
    Guid Id, Guid GroupId, string Code, string Name, string AccountTypeCode, string NormalBalance, string StatementClassificationCode, bool Active, bool IsOpeningDifference,
    string CashFlowCategory = "None", bool IsContra = false, string? ControlKind = null);

/// <summary>An account group of the company (reference projection); <see cref="Path"/> = "/root id/…/own id/".</summary>
public sealed record ReportGroup(Guid Id, string Code, string Name, string AccountTypeCode, string Path, int Depth, bool Active);

/// <summary>A unit or party name for display.</summary>
public sealed record ReportName(Guid Id, string Code, string Name);

/// <summary>Range filter of the ledger reads.</summary>
public sealed record LedgerFilter(DateOnly From, DateOnly To, IReadOnlyCollection<Guid>? AccountIds, Guid? PartyId);

/// <summary>Range totals of one account in a ledger: Σ debit, Σ credit and line count.</summary>
public sealed record LedgerAccountTotal(Guid AccountId, decimal Debit, decimal Credit, long Lines);

/// <summary>
/// One ledger line in ledger order; <see cref="RunningInRange"/> = Σ (debit − credit) of the account's lines in the range up to
/// and including this one (the opening is added by the caller).
/// </summary>
public sealed record LedgerLineRow(
    Guid GlEntryId, Guid AccountId, DateOnly PostingDate, Guid JournalId, string JournalNumber, string JournalType, string JournalClass, int LineNo,
    string Description, Guid? PartyId, string? DocumentRef, Guid UnitId, decimal Debit, decimal Credit, decimal RunningInRange);

/// <summary>
/// Report SQL of the Reporting store (FinancialReports.md §1.2, task plan §3.2). Every ledger read takes the
/// <see cref="ReportScope"/>; all reads run inside the open report session (one snapshot). Amounts come from the ledger
/// tables; reference data is joined afterwards so no row is dropped (R2).
/// </summary>
public interface IReportReader
{
    Task<ReportCompanyState> CompanyStateAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Dead-lettered Reporting events of this company (X3 option A); null when the store format cannot be read.</summary>
    Task<DeadLetterSummary?> DeadLettersAsync(Guid companyId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportPeriod>> PeriodsAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Start and end of every financial year of the company (calendar check; a period missing from the store does not refuse a date, R2).</summary>
    Task<IReadOnlyList<(DateOnly Start, DateOnly End)>> YearSpansAsync(Guid companyId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportAccount>> AccountsAsync(Guid companyId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReportGroup>> GroupsAsync(Guid companyId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, ReportName>> UnitNamesAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, ReportName>> PartyNamesAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);

    /// <summary>Cumulative totals through <paramref name="through"/> (all journal classes): whole periods from the balances, the partial period and rows of unknown periods from the lines.</summary>
    Task<IReadOnlyList<AccountUnitTotal>> CumulativeAsync(Guid companyId, ReportScope scope, DateOnly through, IReadOnlyCollection<Guid>? accountIds, CancellationToken cancellationToken);

    /// <summary>
    /// Movement of the whole periods inside [<paramref name="from"/>, <paramref name="to"/>] plus rows of unknown periods by
    /// posting date; <paramref name="classes"/> null = every journal class.
    /// </summary>
    Task<IReadOnlyList<AccountUnitTotal>> MovementAsync(Guid companyId, ReportScope scope, DateOnly from, DateOnly to, IReadOnlyCollection<string>? classes, CancellationToken cancellationToken);

    /// <summary>Totals per account of the ledger lines in the range (scope, accounts, party).</summary>
    Task<IReadOnlyList<LedgerAccountTotal>> LedgerTotalsAsync(Guid companyId, ReportScope scope, LedgerFilter filter, CancellationToken cancellationToken);

    /// <summary>Σ (debit − credit) per account of the lines before the range (scope, accounts, party) – the opening with a party filter.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> LedgerOpeningFromLinesAsync(Guid companyId, ReportScope scope, LedgerFilter filter, CancellationToken cancellationToken);

    /// <summary>One page of lines in ledger order (account code, posting date, journal number, line, GL id).</summary>
    Task<IReadOnlyList<LedgerLineRow>> LedgerLinesAsync(Guid companyId, ReportScope scope, LedgerFilter filter, int offset, int limit, CancellationToken cancellationToken);

    /// <summary>X12: true when ledger lines with this account id exist within the scope (any date).</summary>
    Task<bool> AccountHasLinesAsync(Guid companyId, ReportScope scope, Guid accountId, CancellationToken cancellationToken);

    /// <summary>
    /// C11 (dashboard): movement per chart point in one query. A point with <see cref="DashboardPoint.WholePeriodId"/> reads that
    /// period's balances plus rows of unknown periods in its dates (exactly <see cref="MovementAsync"/> for one period); any other
    /// point reads the ledger lines by posting date (as the General Ledger). <paramref name="classes"/> / <paramref name="accountIds"/>
    /// null = all.
    /// </summary>
    Task<IReadOnlyList<PointTotal>> MovementByPointAsync(
        Guid companyId, ReportScope scope, IReadOnlyList<DashboardPoint> points, IReadOnlyCollection<string>? classes, IReadOnlyCollection<Guid>? accountIds,
        CancellationToken cancellationToken);
}

/// <summary>Debit / credit of one account and journal class in one chart point (index into the point list).</summary>
public sealed record PointTotal(int Point, Guid AccountId, string JournalClass, decimal Debit, decimal Credit);
