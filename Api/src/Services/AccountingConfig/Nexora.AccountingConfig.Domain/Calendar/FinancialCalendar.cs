using System.Globalization;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Calendar;

/// <summary>Statuses of a financial period (FinancialPeriods.md §1.2, D3).</summary>
public static class PeriodStatuses
{
    public const string Future = "Future";
    public const string Open = "Open";
    public const string SoftClosed = "SoftClosed";
    public const string Closed = "Closed";
}

/// <summary>Statuses of a financial year (YearEndClosing.md §1.1): Open → Closing (saga running) → Closed.</summary>
public static class YearStatuses
{
    public const string Open = "Open";
    public const string Closing = "Closing";
    public const string Closed = "Closed";
}

/// <summary>The four period actions and the transitions they allow.</summary>
public static class PeriodActions
{
    public const string OpenAction = "open";
    public const string SoftClose = "soft-close";
    public const string Close = "close";
    public const string Reopen = "reopen";

    /// <summary>The status an action leads to from <paramref name="from"/>, or null when the action is not allowed there.</summary>
    public static string? Target(string action, string from) => (action, from) switch
    {
        (OpenAction, PeriodStatuses.Future) => PeriodStatuses.Open,
        (OpenAction, PeriodStatuses.SoftClosed) => PeriodStatuses.Open,
        (SoftClose, PeriodStatuses.Open) => PeriodStatuses.SoftClosed,
        (Close, PeriodStatuses.SoftClosed) => PeriodStatuses.Closed,
        (Reopen, PeriodStatuses.Closed) => PeriodStatuses.Open,
        _ => null,
    };
}

/// <summary>
/// A financial year of a company: twelve consecutive months starting on the first day of any month (P2A-Q4). Created with
/// its twelve periods; period 1 opens, the others are Future (P2A-Q5). Contiguity with other years is checked by the use case.
/// </summary>
public sealed class FinancialYear : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int PeriodCount = 12;
    public const int ReopenReasonMinLength = 10;
    public const int ReopenReasonMaxLength = 500;

    private readonly List<FinancialPeriod> periods = [];

    private FinancialYear()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public string Status { get; private set; } = YearStatuses.Open;

    /// <summary>The Engine's closing journal once Closed (null when nothing had to be closed or after a re-open).</summary>
    public Guid? ClosingJournalId { get; private set; }

    /// <summary>Its number (<c>CL-…</c>) for the years list.</summary>
    public string? ClosingJournalNumber { get; private set; }

    /// <summary>The running close or re-open request (the saga's idempotency key); null when none runs.</summary>
    public Guid? PendingRequestId { get; private set; }

    /// <summary><c>Close</c> or <c>Reopen</c> while <see cref="PendingRequestId"/> is set.</summary>
    public string? PendingRequestKind { get; private set; }

    public DateTimeOffset? CloseRequestedAt { get; private set; }

    public string? CloseRequestedBy { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    public string? ReopenReason { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<FinancialPeriod> Periods => periods;

    public FinancialPeriod LastPeriod => periods.OrderBy(p => p.Number).Last();

    public static FinancialYear Create(Guid organizationId, string code, DateOnly startDate, DateTimeOffset at, string? by)
    {
        if (startDate.Day != 1)
        {
            throw new ArgumentException("A financial year starts on the first day of a month.", nameof(startDate));
        }

        var year = new FinancialYear
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = organizationId,
            Code = code.Trim(),
            StartDate = startDate,
            EndDate = startDate.AddMonths(PeriodCount).AddDays(-1),
        };
        for (var number = 1; number <= PeriodCount; number++)
        {
            year.periods.Add(FinancialPeriod.Create(year, number, at, by));
        }

        return year;
    }

    /// <summary>Open → Closing: the close saga starts with <paramref name="requestId"/>.</summary>
    public void RequestClose(Guid requestId, DateTimeOffset at, string by)
    {
        Expect(YearStatuses.Open);
        Status = YearStatuses.Closing;
        PendingRequestId = requestId;
        PendingRequestKind = YearRequestKinds.Close;
        CloseRequestedAt = at;
        CloseRequestedBy = by;
    }

    /// <summary>Closing → Closed with the Engine's answer; the last period is closed by the caller.</summary>
    public void CompleteClose(Guid? journalId, string? journalNumber, DateTimeOffset at, string by)
    {
        Expect(YearStatuses.Closing);
        Status = YearStatuses.Closed;
        ClosingJournalId = journalId;
        ClosingJournalNumber = journalNumber;
        ClosedAt = at;
        ClosedBy = by;
        ClearRequest();
    }

    /// <summary>Closed → Closing: the re-open saga starts (the last period goes back to SoftClosed through the caller).</summary>
    public void RequestReopen(Guid requestId, string reason)
    {
        Expect(YearStatuses.Closed);
        Status = YearStatuses.Closing;
        PendingRequestId = requestId;
        PendingRequestKind = YearRequestKinds.Reopen;
        ReopenReason = reason.Trim();
        ClosedAt = null;
        ClosedBy = null;
    }

    /// <summary>Closing → Open: a failed close, or a completed re-open (the closing journal is reversed then).</summary>
    public void ReturnToOpen()
    {
        Expect(YearStatuses.Closing);
        Status = YearStatuses.Open;
        ClosingJournalId = null;
        ClosingJournalNumber = null;
        ClearRequest();
    }

    /// <summary>Closing → Closed again after a failed re-open (closing journal and close data unchanged).</summary>
    public void CancelReopen(DateTimeOffset at, string by)
    {
        Expect(YearStatuses.Closing);
        Status = YearStatuses.Closed;
        ClosedAt = at;
        ClosedBy = by;
        ClearRequest();
    }

    /// <summary>Whether <paramref name="requestId"/> is the running request of <paramref name="kind"/> (late or duplicate answers are ignored).</summary>
    public bool IsPending(Guid requestId, string kind) => Status == YearStatuses.Closing && PendingRequestId == requestId && PendingRequestKind == kind;

    private void ClearRequest()
    {
        PendingRequestId = null;
        PendingRequestKind = null;
    }

    private void Expect(string status)
    {
        if (Status != status)
        {
            throw new DomainException("year.invalid_status", $"The year {Code} is {Status}; this needs {status}.");
        }
    }
}

/// <summary>The two kinds of year requests sent to the Engine.</summary>
public static class YearRequestKinds
{
    public const string Close = "Close";
    public const string Reopen = "Reopen";
}

/// <summary>One calendar month of a financial year with its status; changes go through <see cref="Apply"/>.</summary>
public sealed class FinancialPeriod : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int NameMaxLength = 50;

    private FinancialPeriod()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid YearId { get; private set; }

    public short Number { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public string Status { get; private set; } = PeriodStatuses.Future;

    public DateTimeOffset StatusChangedAt { get; private set; }

    public string StatusChangedBy { get; private set; } = string.Empty;

    public uint RowVersion { get; private set; }

    internal static FinancialPeriod Create(FinancialYear year, int number, DateTimeOffset at, string? by)
    {
        var start = year.StartDate.AddMonths(number - 1);
        return new FinancialPeriod
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = year.OrganizationId,
            YearId = year.Id,
            Number = (short)number,
            Name = start.ToString("MMM yyyy", CultureInfo.InvariantCulture),
            StartDate = start,
            EndDate = start.AddMonths(1).AddDays(-1),
            Status = number == 1 ? PeriodStatuses.Open : PeriodStatuses.Future,
            StatusChangedAt = at,
            StatusChangedBy = by ?? "system",
        };
    }

    /// <summary>Applies an allowed action (<see cref="PeriodActions.Target"/>) and returns the history row; null when not allowed.</summary>
    public FinancialPeriodStatusChange? Apply(string action, string? reason, DateTimeOffset at, string by)
    {
        if (PeriodActions.Target(action, Status) is not { } target)
        {
            return null;
        }

        var change = FinancialPeriodStatusChange.Create(Id, Status, target, reason, at, by);
        Status = target;
        StatusChangedAt = at;
        StatusChangedBy = by;
        return change;
    }

    /// <summary>
    /// Status changes made by the year-end saga, outside the four user actions: SoftClosed → Closed when the year closes,
    /// Closed → SoftClosed when it is re-opened (YearEndClosing.md §1.2 step 5, §1.4 step 2).
    /// </summary>
    public FinancialPeriodStatusChange ChangeForYear(string target, string? reason, DateTimeOffset at, string by)
    {
        var allowed = (Status, target) is (PeriodStatuses.SoftClosed, PeriodStatuses.Closed) or (PeriodStatuses.Closed, PeriodStatuses.SoftClosed);
        if (!allowed)
        {
            throw new DomainException("period.invalid_transition", $"The year-end close cannot change period {Name} from {Status} to {target}.");
        }

        var change = FinancialPeriodStatusChange.Create(Id, Status, target, reason, at, by);
        Status = target;
        StatusChangedAt = at;
        StatusChangedBy = by;
        return change;
    }

    public bool Contains(DateOnly date) => date >= StartDate && date <= EndDate;
}

/// <summary>An append-only record of one status change of a period (table <c>financial_period_status_history</c>).</summary>
public sealed class FinancialPeriodStatusChange
{
    public const int ReasonMaxLength = 500;

    private FinancialPeriodStatusChange()
    {
    }

    public Guid Id { get; private set; }

    public Guid PeriodId { get; private set; }

    public string FromStatus { get; private set; } = string.Empty;

    public string ToStatus { get; private set; } = string.Empty;

    public string? Reason { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public string ChangedBy { get; private set; } = string.Empty;

    internal static FinancialPeriodStatusChange Create(Guid periodId, string from, string to, string? reason, DateTimeOffset at, string by) => new()
    {
        Id = Guid.CreateVersion7(),
        PeriodId = periodId,
        FromStatus = from,
        ToStatus = to,
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
        ChangedAt = at,
        ChangedBy = by,
    };
}
