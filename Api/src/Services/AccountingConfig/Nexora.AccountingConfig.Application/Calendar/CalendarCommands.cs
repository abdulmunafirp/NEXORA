using FluentValidation;
using FluentValidation.Results;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Calendar;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Calendar;

/// <summary>Creates a financial year of the active company with its twelve periods (FinancialPeriods.md §1.1).</summary>
public sealed record CreateFinancialYear(string Code, DateOnly StartDate);

/// <summary>One period action (<see cref="PeriodActions"/>): open, soft-close, close or reopen (reason required).</summary>
public sealed record ChangePeriodStatus(Guid PeriodId, string Action, string? Reason, uint RowVersion);

public sealed class CreateFinancialYearValidator : AbstractValidator<CreateFinancialYear>
{
    public CreateFinancialYearValidator()
    {
        RuleFor(c => c.Code).Must(c => ChartCodes.IsValid(ChartCodes.Normalize(c))).WithErrorCode(CalendarErrors.YearCodeInvalid)
            .WithMessage("Year code must be 1-30 letters, digits, '.', '-' or '_' (e.g. FY2026).");
        RuleFor(c => c.StartDate).Must(d => d.Day == 1).WithErrorCode(CalendarErrors.YearStartInvalid)
            .WithMessage("A financial year starts on the first day of a month.");
    }
}

public sealed class ChangePeriodStatusValidator : AbstractValidator<ChangePeriodStatus>
{
    public ChangePeriodStatusValidator()
    {
        // One rule with its own code: FluentValidation applies WithErrorCode only to the last validator of a chain.
        RuleFor(c => c.Reason).Must(r => r is not null && r.Trim().Length is >= 5 and <= FinancialPeriodStatusChange.ReasonMaxLength)
            .When(c => c.Action == PeriodActions.Reopen).WithErrorCode(CalendarErrors.ReasonRequired)
            .WithMessage("Re-opening a closed period needs a reason (5-500 characters).");
        RuleFor(c => c.Reason).MaximumLength(FinancialPeriodStatusChange.ReasonMaxLength);
    }
}

public static class CreateFinancialYearHandler
{
    public static async Task<FinancialYearDto> Handle(
        CreateFinancialYear command, FinancialEntityGuard guard, ICalendarRepository repository, ICurrentUser currentUser, TimeProvider timeProvider,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var code = ChartCodes.Normalize(command.Code);
        await using (await repository.LockCalendarAsync(company.Id, cancellationToken))
        {
            await CheckAsync(company.Id, code, command.StartDate, repository, cancellationToken);
            var year = FinancialYear.Create(company.Id, code, command.StartDate, timeProvider.GetUtcNow(), currentUser.UserId);
            repository.Add(year);
            await publisher.PublishAsync(new FinancialYearCreatedV1(year.Id, year.Code, year.StartDate, year.EndDate) { OrganizationId = company.Id });
            await audit.RecordAsync(new AuditEntry
            {
                Category = AuditCategories.Configuration,
                Action = "accounts.year.created",
                Summary = $"Financial year {year.Code} ({year.StartDate:yyyy-MM-dd} to {year.EndDate:yyyy-MM-dd}) created with 12 periods.",
                EntityType = "FinancialYear",
                EntityId = year.Id.ToString(),
                NewValues = new Dictionary<string, object?> { ["code"] = year.Code, ["startDate"] = year.StartDate.ToString("yyyy-MM-dd"), ["endDate"] = year.EndDate.ToString("yyyy-MM-dd") },
            }, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return CalendarMapping.ToDto(year);
        }
    }

    private static async Task CheckAsync(Guid organizationId, string code, DateOnly start, ICalendarRepository repository, CancellationToken cancellationToken)
    {
        if (await repository.YearCodeExistsAsync(organizationId, code, cancellationToken))
        {
            throw new ConflictException(CalendarErrors.YearCodeExists, $"The year code '{code}' is already used by this company (codes are compared ignoring case).");
        }

        if (await repository.GetLatestYearAsync(organizationId, cancellationToken) is { } latest && start != latest.EndDate.AddDays(1))
        {
            throw new ValidationException([new ValidationFailure("startDate", $"Financial years are contiguous: the next year must start on {latest.EndDate.AddDays(1):yyyy-MM-dd}.") { ErrorCode = CalendarErrors.YearNotContiguous }]);
        }
    }
}

public static class ChangePeriodStatusHandler
{
    public static async Task<FinancialPeriodDto> Handle(
        ChangePeriodStatus command, FinancialEntityGuard guard, ICalendarRepository repository, IPendingJournalChecker pending, ICurrentUser currentUser,
        TimeProvider timeProvider, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockCalendarAsync(company.Id, cancellationToken))
        {
            var period = await repository.GetPeriodAsync(company.Id, command.PeriodId, cancellationToken) ?? throw new NotFoundException("Financial period", command.PeriodId);
            ExpectVersion(repository, period, command.RowVersion);
            await PeriodTransitionRules.CheckAsync(period, command.Action, repository, pending, cancellationToken);
            var change = period.Apply(command.Action, command.Reason, timeProvider.GetUtcNow(), currentUser.UserId ?? "system")!;
            repository.Add(change);
            await publisher.PublishAsync(new FinancialPeriodStatusChangedV1(period.Id, period.YearId, period.Number, period.StartDate, period.EndDate, change.FromStatus, change.ToStatus, change.Reason) { OrganizationId = company.Id });
            await audit.RecordAsync(PeriodTransitionRules.Audit(period, change, command.Action), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            var codes = await repository.YearCodesAsync([period.YearId], cancellationToken);
            var people = await users.ResolveAsync(company.Id, [period.StatusChangedBy], cancellationToken);
            return CalendarMapping.ToDto(period, codes.GetValueOrDefault(period.YearId, string.Empty)) with { StatusChangedByName = people.NameOf(period.StatusChangedBy) };
        }
    }

    private static void ExpectVersion(ICalendarRepository repository, FinancialPeriod period, uint rowVersion)
    {
        if (period.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The period was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(period, rowVersion);
    }
}

/// <summary>The rules of a period transition beyond the status diagram: close order, re-open order, pending journals (D3).</summary>
public static class PeriodTransitionRules
{
    public static async Task CheckAsync(FinancialPeriod period, string action, ICalendarRepository repository, IPendingJournalChecker pending, CancellationToken cancellationToken)
    {
        if (PeriodActions.Target(action, period.Status) is null)
        {
            throw new ConflictException(CalendarErrors.InvalidTransition, $"'{action}' is not possible for a period in status {period.Status}.");
        }

        if (await repository.GetYearAsync(period.OrganizationId, period.YearId, cancellationToken) is { } year)
        {
            YearCloseRules.EnsurePeriodsChangeable(year);
        }

        if (action == PeriodActions.Close && await repository.AnyEarlierNotClosedAsync(period.OrganizationId, period.StartDate, cancellationToken))
        {
            throw new ConflictException(CalendarErrors.EarlierNotClosed, "Periods close in date order: close every earlier period first.");
        }

        if (action == PeriodActions.Reopen && await repository.AnyLaterClosedAsync(period.OrganizationId, period.StartDate, cancellationToken))
        {
            throw new ConflictException(CalendarErrors.LaterClosed, "Re-open the later closed periods first.");
        }

        if (action == PeriodActions.Close)
        {
            var waiting = await pending.GetPendingAsync(period.OrganizationId, period.Id, cancellationToken);
            if (waiting.Total > 0)
            {
                throw new ConflictException(CalendarErrors.PendingJournals,
                    $"{waiting.Total} item(s) dated in this period are still pending (submitted {waiting.Submitted}, under approval {waiting.UnderApproval}, approved {waiting.Approved}, open posting exceptions {waiting.OpenExceptions}). Post, reject, withdraw or cancel the journals and reprocess or discard the exceptions first.");
            }
        }
    }

    public static AuditEntry Audit(FinancialPeriod period, FinancialPeriodStatusChange change, string action) => new()
    {
        Category = AuditCategories.Configuration,
        Action = action switch
        {
            PeriodActions.OpenAction => "accounts.period.opened",
            PeriodActions.SoftClose => "accounts.period.soft-closed",
            PeriodActions.Close => "accounts.period.closed",
            _ => "accounts.period.reopened",
        },
        Summary = $"Period {period.Name} changed from {change.FromStatus} to {change.ToStatus}.",
        EntityType = "FinancialPeriod",
        EntityId = period.Id.ToString(),
        PreviousValues = new Dictionary<string, object?> { ["status"] = change.FromStatus },
        NewValues = new Dictionary<string, object?> { ["status"] = change.ToStatus, ["reason"] = change.Reason },
    };
}
