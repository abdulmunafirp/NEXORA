using FluentValidation;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Calendar;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Calendar;

/// <summary>The close checklist of a year (YearEndClosing.md §1.1 step 1).</summary>
public sealed record GetYearCloseChecklist(Guid YearId);

/// <summary>Starts the year-end close (§1.1 step 2): re-checks the checklist, year → Closing, <c>YearCloseRequestedV1</c>.</summary>
public sealed record CloseFinancialYear(Guid YearId, uint RowVersion);

/// <summary>Re-opens the latest closed year (§1.4) with a reason of 10–500 characters.</summary>
public sealed record ReopenFinancialYear(Guid YearId, string? Reason, uint RowVersion);

/// <summary>One checklist item; <c>Key</c> lets the screen link to the place that fixes it.</summary>
public sealed record ChecklistItemDto(string Key, string Label, bool Passed, string Message);

public sealed record YearCloseChecklistDto(Guid YearId, string Code, string Status, bool CanClose, IReadOnlyList<ChecklistItemDto> Items);

/// <summary>Error codes of the year-end close.</summary>
public static class YearCloseErrors
{
    public const string Precondition = "year.close_precondition";
    public const string ClosingInProgress = "year.closing_in_progress";
    public const string YearClosed = "year.closed";
    public const string ReopenNotLatest = "year.reopen_not_latest";
    public const string NotClosed = "year.not_closed";
    public const string ReasonRequired = "year.reason_required";
}

public sealed class ReopenFinancialYearValidator : AbstractValidator<ReopenFinancialYear>
{
    public ReopenFinancialYearValidator()
    {
        RuleFor(c => c.Reason).Must(r => r is not null && r.Trim().Length is >= FinancialYear.ReopenReasonMinLength and <= FinancialYear.ReopenReasonMaxLength)
            .WithErrorCode(YearCloseErrors.ReasonRequired).WithMessage("Re-opening a closed year needs a reason (10-500 characters).");
    }
}

/// <summary>The six preconditions of a close (P2B-Q11), shared by the checklist and the close itself.</summary>
public static class YearCloseChecklist
{
    public static async Task<IReadOnlyList<ChecklistItemDto>> BuildAsync(
        FinancialYear year, IReadOnlyList<FinancialYear> years, LedgerAccount? retained, IPendingJournalChecker pending, CancellationToken cancellationToken)
    {
        var periods = year.Periods.OrderBy(p => p.Number).ToList();
        var wrong = periods.Where(p => p.Status != (p.Number == FinancialYear.PeriodCount ? PeriodStatuses.SoftClosed : PeriodStatuses.Closed)).Select(p => $"{p.Name} is {p.Status}").ToList();
        var waiting = await PendingAsync(year, periods, pending, cancellationToken);
        var earlier = years.Where(y => y.StartDate < year.StartDate && y.Status != YearStatuses.Closed).Select(y => y.Code).ToList();
        var next = years.FirstOrDefault(y => y.StartDate == year.EndDate.AddDays(1));
        return
        [
            Item("year_open", "The year is open", year.Status == YearStatuses.Open, $"The year is {year.Status}."),
            Item("periods", "Periods 1-11 closed, period 12 soft-closed", wrong.Count == 0, string.Join("; ", wrong)),
            Item("pending", "No pending journals or open posting exceptions", waiting == 0, $"{waiting} item(s) are pending in the year's periods."),
            Item("next_year", "The next financial year exists", next is not null, $"Create the year starting {year.EndDate.AddDays(1):yyyy-MM-dd} first."),
            Item("retained_earnings", "A Retained Earnings account is flagged", retained is { Active: true, IsPostingAllowed: true }, "Flag an active, posting-allowed equity account as Retained earnings in the chart of accounts."),
            Item("earlier_years", "Every earlier year is closed", earlier.Count == 0, $"Close {string.Join(", ", earlier)} first."),
        ];
    }

    /// <summary>The company's flagged Retained Earnings account and every income / expense account (active or not).</summary>
    public static async Task<(LedgerAccount? Retained, IReadOnlyList<Guid> IncomeExpense)> AccountsAsync(Guid organizationId, IChartRepository chart, CancellationToken cancellationToken)
    {
        var accounts = await chart.ListAccountsAsync(organizationId, cancellationToken);
        return (accounts.FirstOrDefault(a => a.IsRetainedEarnings),
            accounts.Where(a => a.AccountTypeCode is AccountTypeCodes.Income or AccountTypeCodes.Expense).Select(a => a.Id).ToList());
    }

    private static async Task<int> PendingAsync(FinancialYear year, IReadOnlyList<FinancialPeriod> periods, IPendingJournalChecker pending, CancellationToken cancellationToken)
    {
        var total = 0;
        foreach (var period in periods)
        {
            total += (await pending.GetPendingAsync(year.OrganizationId, period.Id, cancellationToken)).Total;
        }

        return total;
    }

    private static ChecklistItemDto Item(string key, string label, bool passed, string failure) => new(key, label, passed, passed ? "OK" : failure);
}

public static class GetYearCloseChecklistHandler
{
    public static async Task<YearCloseChecklistDto> Handle(
        GetYearCloseChecklist query, FinancialEntityGuard guard, ICalendarRepository repository, IChartRepository chart, IPendingJournalChecker pending, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var years = await repository.ListYearsAsync(company.Id, cancellationToken);
        var year = years.FirstOrDefault(y => y.Id == query.YearId) ?? throw new NotFoundException("Financial year", query.YearId);
        var (retained, _) = await YearCloseChecklist.AccountsAsync(company.Id, chart, cancellationToken);
        var items = await YearCloseChecklist.BuildAsync(year, years, retained, pending, cancellationToken);
        return new YearCloseChecklistDto(year.Id, year.Code, year.Status, items.All(i => i.Passed), items);
    }
}

public static class CloseFinancialYearHandler
{
    public static async Task<FinancialYearDto> Handle(
        CloseFinancialYear command, FinancialEntityGuard guard, ICalendarRepository repository, IChartRepository chart, IPendingJournalChecker pending, ICurrentUser currentUser,
        TimeProvider timeProvider, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockCalendarAsync(company.Id, cancellationToken))
        {
            var years = await repository.ListYearsAsync(company.Id, cancellationToken);
            var year = YearCloseRules.Expect(repository, years.FirstOrDefault(y => y.Id == command.YearId) ?? throw new NotFoundException("Financial year", command.YearId), command.RowVersion);
            var (retained, incomeExpense) = await YearCloseChecklist.AccountsAsync(company.Id, chart, cancellationToken);
            var failing = (await YearCloseChecklist.BuildAsync(year, years, retained, pending, cancellationToken)).Where(i => !i.Passed).ToList();
            if (failing.Count > 0)
            {
                throw new ConflictException(YearCloseErrors.Precondition, "The year cannot be closed: " + string.Join(" | ", failing.Select(i => $"{i.Label}: {i.Message}")));
            }

            var by = currentUser.UserId ?? "system";
            year.RequestClose(Guid.CreateVersion7(), timeProvider.GetUtcNow(), by);
            var next = years.First(y => y.StartDate == year.EndDate.AddDays(1));
            await publisher.PublishAsync(new YearCloseRequestedV1(year.PendingRequestId!.Value, year.Id, year.Code, year.StartDate, year.EndDate,
                year.Periods.OrderBy(p => p.Number).Select(p => p.Id).ToList(), year.LastPeriod.Id, retained!.Id, incomeExpense, next.Id) { OrganizationId = company.Id, UserId = by });
            await YearCloseRules.AnnounceAsync(year, YearStatuses.Open, publisher, audit, "accounts.year.close-requested", $"Close of {year.Code} requested.", null, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return CalendarMapping.ToDto(year);
        }
    }
}

public static class ReopenFinancialYearHandler
{
    public static async Task<FinancialYearDto> Handle(
        ReopenFinancialYear command, FinancialEntityGuard guard, ICalendarRepository repository, ICurrentUser currentUser, TimeProvider timeProvider,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockCalendarAsync(company.Id, cancellationToken))
        {
            var years = await repository.ListYearsAsync(company.Id, cancellationToken);
            var year = YearCloseRules.Expect(repository, years.FirstOrDefault(y => y.Id == command.YearId) ?? throw new NotFoundException("Financial year", command.YearId), command.RowVersion);
            YearCloseRules.EnsureReopenable(year, years);
            var by = currentUser.UserId ?? "system";
            var reason = command.Reason!.Trim();
            var closingJournal = year.ClosingJournalId;
            var change = year.LastPeriod.ChangeForYear(PeriodStatuses.SoftClosed, reason, timeProvider.GetUtcNow(), by);
            repository.Add(change);
            year.RequestReopen(Guid.CreateVersion7(), reason);
            await publisher.PublishAsync(new YearReopenRequestedV1(year.PendingRequestId!.Value, year.Id, year.EndDate, closingJournal) { OrganizationId = company.Id, UserId = by });
            await YearCloseRules.PublishPeriodAsync(year.LastPeriod, change, publisher);
            await YearCloseRules.AnnounceAsync(year, YearStatuses.Closed, publisher, audit, "accounts.year.reopen-requested", $"Re-open of {year.Code} requested: {reason}", reason, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return CalendarMapping.ToDto(year);
        }
    }
}

/// <summary>Shared rules of the year commands and the saga answers.</summary>
public static class YearCloseRules
{
    public static FinancialYear Expect(ICalendarRepository repository, FinancialYear year, uint rowVersion)
    {
        if (year.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The year was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(year, rowVersion);
        return year;
    }

    /// <summary>Only the latest closed year whose next year is not closed (409 <c>year.reopen_not_latest</c>).</summary>
    public static void EnsureReopenable(FinancialYear year, IReadOnlyList<FinancialYear> years)
    {
        if (year.Status != YearStatuses.Closed)
        {
            throw new ConflictException(year.Status == YearStatuses.Closing ? YearCloseErrors.ClosingInProgress : YearCloseErrors.NotClosed, $"The year {year.Code} is {year.Status}; only a closed year can be re-opened.");
        }

        if (years.Any(y => y.StartDate > year.StartDate && y.Status != YearStatuses.Open))
        {
            throw new ConflictException(YearCloseErrors.ReopenNotLatest, "Only the latest closed year can be re-opened; re-open the later years first.");
        }
    }

    /// <summary>Period changes are refused while the year closes and after it closed (re-open the year instead).</summary>
    public static void EnsurePeriodsChangeable(FinancialYear year)
    {
        if (year.Status == YearStatuses.Closing)
        {
            throw new ConflictException(YearCloseErrors.ClosingInProgress, $"The year {year.Code} is being closed or re-opened; its periods cannot change now.");
        }

        if (year.Status == YearStatuses.Closed)
        {
            throw new ConflictException(YearCloseErrors.YearClosed, $"The year {year.Code} is closed; re-open the year before changing its periods.");
        }
    }

    public static ValueTask PublishPeriodAsync(FinancialPeriod period, FinancialPeriodStatusChange change, IIntegrationEventPublisher publisher) =>
        publisher.PublishAsync(new FinancialPeriodStatusChangedV1(period.Id, period.YearId, period.Number, period.StartDate, period.EndDate, change.FromStatus, change.ToStatus, change.Reason)
            { OrganizationId = period.OrganizationId });

    /// <summary><c>FinancialYearStatusChangedV1</c> and the audit entry (category Configuration) of a year status change.</summary>
    public static async Task AnnounceAsync(FinancialYear year, string from, IIntegrationEventPublisher publisher, IAuditPublisher audit, string action, string summary, string? reason, CancellationToken cancellationToken)
    {
        await publisher.PublishAsync(new FinancialYearStatusChangedV1(year.Id, year.Code, from, year.Status, year.ClosingJournalId) { OrganizationId = year.OrganizationId });
        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Configuration,
            Action = action,
            Summary = summary,
            EntityType = "FinancialYear",
            EntityId = year.Id.ToString(),
            PreviousValues = new Dictionary<string, object?> { ["status"] = from },
            NewValues = new Dictionary<string, object?> { ["status"] = year.Status, ["closingJournalNumber"] = year.ClosingJournalNumber, ["reason"] = reason },
        }, cancellationToken);
    }
}
