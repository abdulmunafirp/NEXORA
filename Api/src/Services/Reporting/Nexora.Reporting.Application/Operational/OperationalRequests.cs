using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Runs;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Application.Operational;

/// <summary>Run the operational reconciliation of the active company now (OperationalAccountingEvents.md §4.2); window on document date.</summary>
public sealed record RequestOperationalReconciliation(DateOnly? From = null, DateOnly? To = null);

public sealed class RequestOperationalReconciliationValidator : AbstractValidator<RequestOperationalReconciliation>
{
    public RequestOperationalReconciliationValidator() =>
        RuleFor(r => r).Must(r => r.From is not { } from || r.To is not { } to || from <= to)
            .WithErrorCode(OperationalErrors.WindowInvalid).WithName("to").WithMessage("The window end must be on or after its start.");
}

/// <summary>OR-R8: the active company, and a data scope covering every branch of it (stock and GL totals are company figures).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OperationalCompanyRules(ReportingCompanyGuard guard, IDataScope dataScope)
{
    public const string EntityType = "OperationalReconciliationRun";

    public async Task<ReportingCompany> RequireCompanyWideAsync(CancellationToken cancellationToken)
    {
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        if (!dataScope.IsIgnored && dataScope.Current is not { AllUnits: true, OwnOnly: false, AssignedOnly: false })
        {
            throw new DataScopeDeniedException(EntityType, company.OrganizationId, null);
        }

        return company;
    }
}

public static class RequestOperationalReconciliationHandler
{
    public static async Task<RunRequestedDto> Handle(
        RequestOperationalReconciliation command, OperationalCompanyRules rules, IReportingStore store, IOperationalRunStore runs, ICurrentUser currentUser,
        IUnitOfWork unitOfWork, TimeProvider time, IOptions<OperationalReconciliationOptions> options, CancellationToken cancellationToken)
    {
        var company = await rules.RequireCompanyWideAsync(cancellationToken);
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var to = command.To ?? today;
        var from = command.From ?? await OperationalWindow.YearStartAsync(store, company.OrganizationId, to, options.Value.LookbackDays, cancellationToken);
        if (from > to)
        {
            // A start after today with the default end (today): the same 400 as the validator's window rule.
            throw new ValidationException([new FluentValidation.Results.ValidationFailure("from", "The window start must not be after today.") { ErrorCode = OperationalErrors.WindowInvalid }]);
        }

        var run = OperationalReconciliationRun.Start(company.OrganizationId, ReconciliationTriggers.Manual, from, to, currentUser.UserId, time.GetUtcNow());
        runs.Add(run);
        await unitOfWork.SaveChangesAsync(cancellationToken); // ux_operational_reconciliation_runs_running → 409 reconciliation.running
        return new RunRequestedDto(run.Id);
    }
}

/// <summary>Default windows (OR-R2): manual – first day of the financial year containing the window end; scheduled – the last LookbackDays.</summary>
public static class OperationalWindow
{
    public static async Task<DateOnly> YearStartAsync(IReportingStore store, Guid organizationId, DateOnly to, int lookbackDays, CancellationToken cancellationToken)
    {
        var years = await store.ListYearsAsync(organizationId, cancellationToken);
        return years.Where(y => y.StartDate <= to && y.EndDate >= to).Select(y => (DateOnly?)y.StartDate).FirstOrDefault() ?? Lookback(to, lookbackDays);
    }

    public static DateOnly Lookback(DateOnly to, int lookbackDays) => to.AddDays(1 - Math.Max(lookbackDays, 1));
}

// ---- Queries -------------------------------------------------------------------------------------------------------

public sealed record ListOperationalRuns(string? Outcome = null, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record GetOperationalRun(Guid Id, string? Check = null, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record GetOperationalStatus;

public sealed class ListOperationalRunsValidator : PageValidator<ListOperationalRuns>
{
    public ListOperationalRunsValidator()
        : base(q => q.PageNumber, q => q.PageSize) =>
        RuleFor(q => q.Outcome).Must(o => o is null || ReconciliationOutcomes.All.Contains(o)).WithName("outcome")
            .WithMessage($"Outcome must be one of {string.Join(", ", ReconciliationOutcomes.All)}.");
}

public sealed class GetOperationalRunValidator : PageValidator<GetOperationalRun>
{
    public GetOperationalRunValidator()
        : base(q => q.PageNumber, q => q.PageSize) =>
        RuleFor(q => q.Check).Must(c => c is null || OperationalChecks.All.Contains(c)).WithName("check")
            .WithMessage($"Check must be one of {string.Join(", ", OperationalChecks.All)}.");
}

public sealed record OperationalRunDto(
    Guid Id, string Trigger, string Outcome, DateOnly WindowFrom, DateOnly WindowTo, int DocumentsChecked, int DifferencesDocuments, int DifferencesStock,
    int DifferencesPayable, int DifferencesOpenItems, int DifferencesStockLegs, decimal? StockExpected, decimal? StockGl, decimal? PayableExpected, decimal? PayableGl,
    decimal? AccrualUnbilled, decimal? AccrualGl, int OpenExceptions, int PendingEvents, bool Truncated, string? FailureReason, string? RequestedByName,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, int DifferencesCustomerMetal, decimal? CustomerMetalExpected, decimal? CustomerMetalGl,
    bool CustomerMetalApplicable = true);

/// <summary>One difference or information row; the account as "code – name" from the projection (code alone when unknown).</summary>
public sealed record OperationalDifferenceDto(
    int Seq, string Check, string Kind, bool Information, string? SourceModule, string? DocumentType, string? DocumentId, string? DocumentNumber, Guid? SourceEventId,
    Guid? JournalId, string? JournalNumber, Guid? LedgerAccountId, string? Account, decimal? Expected, decimal? Actual, decimal? Difference, string Message);

public sealed record OperationalRunDetailDto(OperationalRunDto Run, PagedResult<OperationalDifferenceDto> Differences);

/// <summary>A check's card: the result of the latest finished run (Matched / Drift; check C also NotApplicable), or NotRun.</summary>
public sealed record OperationalCheckStatusDto(string Check, string Status, int Differences, DateTimeOffset? CheckedAt);

public sealed record OperationalStatusDto(
    IReadOnlyList<OperationalCheckStatusDto> Checks, OperationalRunDto? LatestRun, OperationalRunDto? LatestFinishedRun, int OpenExceptions, int PendingEvents,
    bool ScheduledRuns, int IntervalMinutes, int LookbackDays);

public static class OperationalMapping
{
    public const string NotRun = "NotRun";

    /// <summary>Check C of a company that does not use old gold: neither drift nor Matched.</summary>
    public const string NotApplicable = "NotApplicable";

    /// <summary>The card status of a check in a finished run.</summary>
    public static string Status(OperationalReconciliationRun run, string check) =>
        check == OperationalChecks.CustomerMetal && !run.CustomerMetalApplicable ? NotApplicable
        : Count(run, check) == 0 ? ReconciliationOutcomes.Matched : ReconciliationOutcomes.Drift;

    public static async Task<IReadOnlyDictionary<string, string>> NamesAsync(
        IUserNameResolver users, Guid organizationId, IEnumerable<OperationalReconciliationRun?> runs, CancellationToken cancellationToken) =>
        await users.ResolveAsync(organizationId, runs.Where(r => r?.RequestedBy is not null).Select(r => r!.RequestedBy), cancellationToken);

    public static OperationalRunDto ToDto(OperationalReconciliationRun r, IReadOnlyDictionary<string, string> names) => new(
        r.Id, r.Trigger, r.Outcome, r.WindowFrom, r.WindowTo, r.DocumentsChecked, r.DifferencesDocuments, r.DifferencesStock, r.DifferencesPayable, r.DifferencesOpenItems,
        r.DifferencesStockLegs, r.StockExpected, r.StockGl, r.PayableExpected, r.PayableGl, r.AccrualUnbilled, r.AccrualGl, r.OpenExceptions, r.PendingEvents, r.Truncated,
        r.FailureReason, names.NameOf(r.RequestedBy) ?? (r.Trigger == ReconciliationTriggers.Scheduled ? UserNameLabels.System : null), r.StartedAt, r.FinishedAt,
        r.DifferencesCustomerMetal, r.CustomerMetalExpected, r.CustomerMetalGl, r.CustomerMetalApplicable);

    public static int Count(OperationalReconciliationRun run, string check) => check switch
    {
        OperationalChecks.Documents => run.DifferencesDocuments,
        OperationalChecks.Stock => run.DifferencesStock,
        OperationalChecks.Payable => run.DifferencesPayable,
        OperationalChecks.CustomerMetal => run.DifferencesCustomerMetal,
        OperationalChecks.OpenItems => run.DifferencesOpenItems,
        OperationalChecks.StockLegs => run.DifferencesStockLegs,
        _ => 0,
    };
}

public static class ListOperationalRunsHandler
{
    public static async Task<PagedResult<OperationalRunDto>> Handle(
        ListOperationalRuns query, OperationalCompanyRules rules, IOperationalRunStore runs, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var company = await rules.RequireCompanyWideAsync(cancellationToken);
        var page = await runs.RunsAsync(company.OrganizationId, query.Outcome, query.PageNumber, query.PageSize, cancellationToken);
        var names = await OperationalMapping.NamesAsync(users, company.OrganizationId, page.Items, cancellationToken);
        return new PagedResult<OperationalRunDto>(page.Items.Select(r => OperationalMapping.ToDto(r, names)).ToList(), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

public static class GetOperationalRunHandler
{
    public static async Task<OperationalRunDetailDto> Handle(
        GetOperationalRun query, OperationalCompanyRules rules, IOperationalRunStore runs, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var company = await rules.RequireCompanyWideAsync(cancellationToken);
        // Another company's run id answers 404 (the read filters by the active company).
        var run = await runs.GetAsync(company.OrganizationId, query.Id, cancellationToken) ?? throw new NotFoundException("Operational reconciliation run", query.Id);
        var page = await runs.DifferencesAsync(run.Id, query.Check, query.PageNumber, query.PageSize, cancellationToken);
        var accounts = await runs.AccountsAsync(company.OrganizationId, page.Items.Where(d => d.LedgerAccountId is not null).Select(d => d.LedgerAccountId!.Value).Distinct().ToList(), cancellationToken);
        var names = await OperationalMapping.NamesAsync(users, company.OrganizationId, [run], cancellationToken);
        var items = page.Items.Select(d => new OperationalDifferenceDto(
            d.Seq, d.CheckCode, d.Kind, OperationalKinds.IsInformation(d.Kind), d.SourceModule, d.DocumentType, d.DocumentId, d.DocumentNumber, d.SourceEventId, d.JournalId,
            d.JournalNumber, d.LedgerAccountId, Account(accounts, d.LedgerAccountId, d.AccountCode), d.Expected, d.Actual, d.Difference, d.Message)).ToList();
        return new OperationalRunDetailDto(OperationalMapping.ToDto(run, names), new PagedResult<OperationalDifferenceDto>(items, page.PageNumber, page.PageSize, page.TotalCount));
    }

    private static string? Account(IReadOnlyDictionary<Guid, (string Code, string Name)> accounts, Guid? id, string? code) =>
        id is { } value && accounts.TryGetValue(value, out var a) ? $"{a.Code} – {a.Name}" : code;
}

public static class GetOperationalStatusHandler
{
    public static async Task<OperationalStatusDto> Handle(
        GetOperationalStatus query, OperationalCompanyRules rules, IOperationalRunStore runs, IUserNameResolver users, IOptions<OperationalReconciliationOptions> options,
        CancellationToken cancellationToken)
    {
        var company = await rules.RequireCompanyWideAsync(cancellationToken);
        var latest = await runs.LatestAsync(company.OrganizationId, false, cancellationToken);
        var finished = await runs.LatestAsync(company.OrganizationId, true, cancellationToken);
        var names = await OperationalMapping.NamesAsync(users, company.OrganizationId, [latest, finished], cancellationToken);
        var checks = OperationalChecks.All.Select(c => finished is null
            ? new OperationalCheckStatusDto(c, OperationalMapping.NotRun, 0, null)
            : new OperationalCheckStatusDto(c, OperationalMapping.Status(finished, c),
                OperationalMapping.Count(finished, c), finished.FinishedAt)).ToList();
        var o = options.Value;
        return new OperationalStatusDto(checks, latest is null ? null : OperationalMapping.ToDto(latest, names), finished is null ? null : OperationalMapping.ToDto(finished, names),
            finished?.OpenExceptions ?? 0, finished?.PendingEvents ?? 0, o.IntervalMinutes > 0, o.IntervalMinutes, o.LookbackDays);
    }
}
