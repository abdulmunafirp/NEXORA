using Nexora.AccountingConfig.Domain.Calendar;

namespace Nexora.AccountingConfig.Application.Calendar;

/// <summary>Persistence of financial years and periods. Every read is limited to one company.</summary>
public interface ICalendarRepository
{
    /// <summary>Years with their periods, oldest first.</summary>
    Task<IReadOnlyList<FinancialYear>> ListYearsAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<FinancialYear?> GetYearAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<FinancialYear?> GetLatestYearAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<bool> YearCodeExistsAsync(Guid organizationId, string code, CancellationToken cancellationToken);

    Task<FinancialPeriod?> GetPeriodAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<FinancialPeriod?> GetPeriodForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken);

    /// <summary>Periods overlapping the range (all when both ends are null), ordered by start date.</summary>
    Task<IReadOnlyList<FinancialPeriod>> ListPeriodsAsync(Guid organizationId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    /// <summary>Whether a period of the company starting before <paramref name="start"/> is not Closed.</summary>
    Task<bool> AnyEarlierNotClosedAsync(Guid organizationId, DateOnly start, CancellationToken cancellationToken);

    /// <summary>Whether a period of the company starting after <paramref name="start"/> is Closed.</summary>
    Task<bool> AnyLaterClosedAsync(Guid organizationId, DateOnly start, CancellationToken cancellationToken);

    Task<IReadOnlyList<FinancialPeriodStatusChange>> ListHistoryAsync(Guid periodId, CancellationToken cancellationToken);

    /// <summary>Codes of the given years (for period DTOs).</summary>
    Task<IReadOnlyDictionary<Guid, string>> YearCodesAsync(IReadOnlyCollection<Guid> yearIds, CancellationToken cancellationToken);

    /// <summary>Serialises calendar changes of one company (year creation, period transitions) until the unit of work has committed.</summary>
    Task<IAsyncDisposable> LockCalendarAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(FinancialYear year);

    void Add(FinancialPeriodStatusChange change);

    void ExpectVersion(object entity, uint rowVersion);
}

/// <summary>Journals still waiting in a period (Engine <c>PostingStatus.GetPendingForPeriod</c>).</summary>
/// <param name="Submitted">Submitted journals.</param>
/// <param name="UnderApproval">Journals under approval.</param>
/// <param name="Approved">Approved journals not posted yet.</param>
/// <param name="OpenExceptions">Open posting exceptions with a document date in the period (P2B-Q10).</param>
public sealed record PendingJournals(int Submitted, int UnderApproval, int Approved, int OpenExceptions = 0)
{
    public int Total => Submitted + UnderApproval + Approved + OpenExceptions;
}

/// <summary>
/// Asks the Accounting Engine for pending journals of a period before it may close (D3). Any pending journal
/// blocks the close (409 <c>period.pending_journals</c>).
/// </summary>
public interface IPendingJournalChecker
{
    /// <exception cref="Nexora.BuildingBlocks.Application.Exceptions.DependencyUnavailableException">The Engine could not answer.</exception>
    Task<PendingJournals> GetPendingAsync(Guid organizationId, Guid periodId, CancellationToken cancellationToken);
}

public sealed record FinancialYearDto(
    Guid Id,
    string Code,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    int FuturePeriods,
    int OpenPeriods,
    int SoftClosedPeriods,
    int ClosedPeriods,
    uint RowVersion,
    Guid? ClosingJournalId = null,
    string? ClosingJournalNumber = null,
    DateTimeOffset? ClosedAt = null,
    string? ClosedBy = null,
    string? ReopenReason = null,
    string? PendingRequestKind = null);

public sealed record FinancialPeriodDto(
    Guid Id,
    Guid YearId,
    string YearCode,
    int Number,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    DateTimeOffset StatusChangedAt,
    string StatusChangedBy,
    uint RowVersion,
    string? StatusChangedByName = null,
    DateOnly? YearStartDate = null,
    DateOnly? YearEndDate = null);

/// <summary>A period status change; <c>ChangedByName</c> is the display name of <c>ChangedBy</c> (user id or <c>system</c>).</summary>
public sealed record PeriodStatusChangeDto(string FromStatus, string ToStatus, string? Reason, DateTimeOffset ChangedAt, string ChangedBy, string? ChangedByName);

/// <summary>Error codes of the financial calendar (FinancialPeriods.md).</summary>
public static class CalendarErrors
{
    public const string YearCodeInvalid = "year.code_invalid";
    public const string YearCodeExists = "year.code_exists";
    public const string YearStartInvalid = "year.start_not_first_day";
    public const string YearNotContiguous = "year.not_contiguous";
    public const string InvalidTransition = "period.invalid_transition";
    public const string EarlierNotClosed = "period.earlier_not_closed";
    public const string LaterClosed = "period.later_closed";
    public const string PendingJournals = "period.pending_journals";
    public const string CloseUnavailable = "period.close_unavailable";
    public const string ReasonRequired = "period.reason_required";
}

/// <summary>Mapping of calendar entities to DTOs.</summary>
public static class CalendarMapping
{
    public static FinancialYearDto ToDto(FinancialYear year) => new(
        year.Id, year.Code, year.StartDate, year.EndDate, year.Status,
        year.Periods.Count(p => p.Status == PeriodStatuses.Future),
        year.Periods.Count(p => p.Status == PeriodStatuses.Open),
        year.Periods.Count(p => p.Status == PeriodStatuses.SoftClosed),
        year.Periods.Count(p => p.Status == PeriodStatuses.Closed),
        year.RowVersion,
        year.ClosingJournalId,
        year.ClosingJournalNumber,
        year.ClosedAt,
        year.ClosedBy,
        year.ReopenReason,
        year.PendingRequestKind);

    public static FinancialPeriodDto ToDto(FinancialPeriod period, string yearCode) => new(
        period.Id, period.YearId, yearCode, period.Number, period.Name, period.StartDate, period.EndDate, period.Status,
        period.StatusChangedAt, period.StatusChangedBy, period.RowVersion);
}
