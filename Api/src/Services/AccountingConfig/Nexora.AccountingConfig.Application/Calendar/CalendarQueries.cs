using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Calendar;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingConfig.Application.Calendar;

/// <summary>Years of the active company (latest first) with period counts per status.</summary>
public sealed record ListFinancialYears;

/// <summary>The twelve periods of a year.</summary>
public sealed record ListYearPeriods(Guid YearId);

/// <summary>Status history of a period, newest first.</summary>
public sealed record GetPeriodHistory(Guid PeriodId);

/// <summary>The Open periods of the active company (journal form).</summary>
public sealed record ListOpenPeriods;

/// <summary>The period of a date for the active company (journal form); 404 when no year covers the date.</summary>
public sealed record GetPeriodForDate(DateOnly Date);

/// <summary>Answer of a single-period lookup; <c>Period</c> is null when nothing matches (a wrapper: handlers never return null).</summary>
public sealed record PeriodLookupResult(FinancialPeriodDto? Period);

/// <summary>gRPC <c>PeriodService.GetPeriodForDate</c>: no period when no year covers the date.</summary>
public sealed record LookupPeriodForDate(Guid OrganizationId, DateOnly Date);

/// <summary>gRPC <c>PeriodService.GetPeriod</c>: null when the company has no such period.</summary>
public sealed record LookupPeriod(Guid OrganizationId, Guid PeriodId);

/// <summary>gRPC <c>PeriodService.ListPeriods</c>.</summary>
public sealed record LookupPeriods(Guid OrganizationId, DateOnly From, DateOnly To);

public static class ListFinancialYearsHandler
{
    public static async Task<IReadOnlyList<FinancialYearDto>> Handle(ListFinancialYears query, FinancialEntityGuard guard, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return (await repository.ListYearsAsync(company.Id, cancellationToken)).OrderByDescending(y => y.StartDate).Select(CalendarMapping.ToDto).ToList();
    }
}

public static class ListYearPeriodsHandler
{
    public static async Task<IReadOnlyList<FinancialPeriodDto>> Handle(
        ListYearPeriods query, FinancialEntityGuard guard, ICalendarRepository repository, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var year = await repository.GetYearAsync(company.Id, query.YearId, cancellationToken) ?? throw new NotFoundException("Financial year", query.YearId);
        var people = await users.ResolveAsync(company.Id, year.Periods.Select(p => p.StatusChangedBy), cancellationToken);
        return year.Periods.OrderBy(p => p.Number).Select(p => CalendarMapping.ToDto(p, year.Code) with { StatusChangedByName = people.NameOf(p.StatusChangedBy) }).ToList();
    }
}

public static class GetPeriodHistoryHandler
{
    public static async Task<IReadOnlyList<PeriodStatusChangeDto>> Handle(
        GetPeriodHistory query, FinancialEntityGuard guard, ICalendarRepository repository, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        _ = await repository.GetPeriodAsync(company.Id, query.PeriodId, cancellationToken) ?? throw new NotFoundException("Financial period", query.PeriodId);
        var changes = (await repository.ListHistoryAsync(query.PeriodId, cancellationToken)).OrderByDescending(h => h.ChangedAt).ToList();
        var people = await users.ResolveAsync(company.Id, changes.Select(h => h.ChangedBy), cancellationToken);
        return changes.Select(h => new PeriodStatusChangeDto(h.FromStatus, h.ToStatus, h.Reason, h.ChangedAt, h.ChangedBy, people.NameOf(h.ChangedBy))).ToList();
    }
}

public static class ListOpenPeriodsHandler
{
    public static async Task<IReadOnlyList<FinancialPeriodDto>> Handle(ListOpenPeriods query, FinancialEntityGuard guard, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var open = (await repository.ListPeriodsAsync(company.Id, null, null, cancellationToken)).Where(p => p.Status == PeriodStatuses.Open).ToList();
        return await PeriodLookups.ToDtosAsync(open, repository, cancellationToken);
    }
}

public static class GetPeriodForDateHandler
{
    public static async Task<FinancialPeriodDto> Handle(GetPeriodForDate query, FinancialEntityGuard guard, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var period = await repository.GetPeriodForDateAsync(company.Id, query.Date, cancellationToken)
            ?? throw new NotFoundException($"No financial year of the company covers {query.Date:yyyy-MM-dd}.");
        return (await PeriodLookups.ToDtosAsync([period], repository, cancellationToken))[0];
    }
}

public static class LookupPeriodForDateHandler
{
    public static async Task<PeriodLookupResult> Handle(LookupPeriodForDate query, ICurrentUser currentUser, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var period = await repository.GetPeriodForDateAsync(query.OrganizationId, query.Date, cancellationToken);
        return new PeriodLookupResult(period is null ? null : await PeriodLookups.WithYearAsync(query.OrganizationId, period, repository, cancellationToken));
    }
}

public static class LookupPeriodHandler
{
    public static async Task<PeriodLookupResult> Handle(LookupPeriod query, ICurrentUser currentUser, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var period = await repository.GetPeriodAsync(query.OrganizationId, query.PeriodId, cancellationToken);
        return new PeriodLookupResult(period is null ? null : await PeriodLookups.WithYearAsync(query.OrganizationId, period, repository, cancellationToken));
    }
}

public static class LookupPeriodsHandler
{
    public static async Task<IReadOnlyList<FinancialPeriodDto>> Handle(LookupPeriods query, ICurrentUser currentUser, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        var periods = await repository.ListPeriodsAsync(query.OrganizationId, query.From, query.To, cancellationToken);
        return await PeriodLookups.ToDtosAsync(periods, repository, cancellationToken);
    }
}

/// <summary>Period DTOs with their year codes.</summary>
public static class PeriodLookups
{
    public static async Task<IReadOnlyList<FinancialPeriodDto>> ToDtosAsync(IReadOnlyList<FinancialPeriod> periods, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        var codes = await repository.YearCodesAsync(periods.Select(p => p.YearId).Distinct().ToList(), cancellationToken);
        return periods.OrderBy(p => p.StartDate).Select(p => CalendarMapping.ToDto(p, codes.GetValueOrDefault(p.YearId, string.Empty))).ToList();
    }

    /// <summary>One period with its financial year's dates (gRPC <c>PeriodReply.year_start_date</c> / <c>year_end_date</c>, Phase4_C4_Task_Plan.md W6).</summary>
    public static async Task<FinancialPeriodDto> WithYearAsync(Guid organizationId, FinancialPeriod period, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        var dto = (await ToDtosAsync([period], repository, cancellationToken))[0];
        return await repository.GetYearAsync(organizationId, period.YearId, cancellationToken) is { } year
            ? dto with { YearStartDate = year.StartDate, YearEndDate = year.EndDate }
            : dto;
    }
}
