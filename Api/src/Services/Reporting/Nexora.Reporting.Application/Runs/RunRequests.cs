using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Application.Runs;

/// <summary>Request a manual rebuild of the active company's reporting data (C2 plan §3.2).</summary>
public sealed record RequestRebuild(string Reason);

/// <summary>Request a reconciliation of the active company with the Accounting Engine now (C2 plan §4.2).</summary>
public sealed record RequestReconciliation;

public sealed record RunRequestedDto(Guid RunId);

public sealed class RequestRebuildValidator : AbstractValidator<RequestRebuild>
{
    public RequestRebuildValidator() =>
        RuleFor(r => r.Reason).NotEmpty().Must(r => r.Trim().Length is >= 10 and <= RebuildRun.ReasonMaxLength)
            .WithErrorCode("rebuild.reason_invalid").WithMessage("Give a reason of 10 to 500 characters.");
}

/// <summary>Common rules of the run requests (D6, Q3): the active company only, full company scope, and a live company.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class RunRequestRules(ReportingCompanyGuard guard, IDataScope dataScope)
{
    /// <summary>Q1 message: the company's initial load has not finished (HTTP 503 <c>dependency_unavailable</c>).</summary>
    public const string NotReadyMessage = "Reporting data is still being prepared. Please try again shortly.";

    public async Task<ReportingCompany> RequireLiveCompanyWideAsync(string entityType, CancellationToken cancellationToken)
    {
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);

        // Rebuild and reconciliation read and replace every branch of the company: a branch-limited user is refused (D6).
        if (!dataScope.IsIgnored && dataScope.Current is not { AllUnits: true, OwnOnly: false, AssignedOnly: false })
        {
            throw new DataScopeDeniedException(entityType, company.OrganizationId, null);
        }

        return company.Status switch
        {
            CompanyStatuses.Live => company,
            CompanyStatuses.Rebuilding => throw new ConflictException(ReportingRunErrors.RebuildRunning, "A rebuild of this company's reporting data is already running."),
            // Q1 (C2 remediation): data not ready is "try again shortly" (503), not a state conflict; 409 stays for a running run.
            _ => throw new DependencyUnavailableException(NotReadyMessage),
        };
    }
}

public static class ReportingRunErrors
{
    public const string RebuildRunning = "reporting.rebuild_running";
    public const string ReconciliationRunning = "reporting.reconciliation_running";
}

public static class RequestRebuildHandler
{
    public static async Task<RunRequestedDto> Handle(
        RequestRebuild command, RunRequestRules rules, IProjectionRunStore runs, ICurrentUser currentUser, IAuditPublisher audit, IUnitOfWork unitOfWork,
        TimeProvider time, CancellationToken cancellationToken)
    {
        var company = await rules.RequireLiveCompanyWideAsync("ReportingRebuildRun", cancellationToken);
        var run = RebuildRun.Request(company.OrganizationId, RebuildKinds.Manual, command.Reason.Trim(), Guid.TryParse(currentUser.UserId, out var user) ? user : null, time.GetUtcNow());
        runs.Add(run);
        company.StartRebuild();
        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Report,
            Action = "reports.projection.rebuild-requested",
            Summary = $"Reporting rebuild requested: {run.Reason}",
            EntityType = "ReportingRebuildRun",
            EntityId = run.Id.ToString(),
            Metadata = new Dictionary<string, object?> { ["reason"] = run.Reason },
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken); // ux_rebuild_runs_running → 409 reporting.rebuild_running
        return new RunRequestedDto(run.Id);
    }
}

public static class RequestReconciliationHandler
{
    public static async Task<RunRequestedDto> Handle(
        RequestReconciliation command, RunRequestRules rules, IProjectionRunStore runs, ICurrentUser currentUser, IUnitOfWork unitOfWork, TimeProvider time,
        CancellationToken cancellationToken)
    {
        var company = await rules.RequireLiveCompanyWideAsync("ReportingReconciliationRun", cancellationToken);
        var run = ReconciliationRun.Start(company.OrganizationId, ReconciliationTriggers.Manual, Guid.TryParse(currentUser.UserId, out var user) ? user : null, time.GetUtcNow());
        runs.Add(run);
        await unitOfWork.SaveChangesAsync(cancellationToken); // ux_reconciliation_runs_running → 409 reporting.reconciliation_running
        return new RunRequestedDto(run.Id);
    }
}

// ---- Queries -------------------------------------------------------------------------------------------------------

public sealed record ListRebuildRuns(int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record ListReconciliationRuns(int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed record GetReconciliationRun(Guid Id, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

/// <summary>A rebuild or initial-load run (names instead of user ids).</summary>
public sealed record RebuildRunDto(
    Guid Id, string Kind, string Status, string? Reason, string? RequestedByName, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt,
    int EntriesLoaded, int OpenItemsLoaded, int LiveRowsMerged, bool? Matched, string? Message);

public sealed record ReconciliationRunDto(
    Guid Id, string Trigger, string Status, string? RequestedByName, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, int KeysCompared, int Differences,
    long EngineEntryCount, long ReportingEntryCount, string? Message);

/// <summary>One difference with display names (account "code – name", branch, period, party).</summary>
public sealed record ReconciliationDifferenceDto(
    int Seq, string Kind, string? Account, string? Branch, string? Period, string? Party, decimal ReportingDebit, decimal ReportingCredit, decimal EngineDebit,
    decimal EngineCredit, string? Detail);

public sealed record ReconciliationRunDetailDto(ReconciliationRunDto Run, PagedResult<ReconciliationDifferenceDto> Differences);

public abstract class PageValidator<T> : AbstractValidator<T>
{
    protected PageValidator(Func<T, int> page, Func<T, int> size)
    {
        RuleFor(x => page(x)).GreaterThanOrEqualTo(PagingLimits.MinPageNumber).WithName("pageNumber");
        RuleFor(x => size(x)).InclusiveBetween(PagingLimits.MinPageSize, PagingLimits.MaxPageSize).WithName("pageSize");
    }
}

public sealed class ListRebuildRunsValidator() : PageValidator<ListRebuildRuns>(q => q.PageNumber, q => q.PageSize);

public sealed class ListReconciliationRunsValidator() : PageValidator<ListReconciliationRuns>(q => q.PageNumber, q => q.PageSize);

public sealed class GetReconciliationRunValidator() : PageValidator<GetReconciliationRun>(q => q.PageNumber, q => q.PageSize);

public static class RunMapping
{
    public static async Task<IReadOnlyDictionary<string, string>> NamesAsync(IUserNameResolver users, Guid organizationId, IEnumerable<Guid?> userIds, CancellationToken cancellationToken) =>
        await users.ResolveAsync(organizationId, userIds.Select(u => u?.ToString()), cancellationToken);

    public static RebuildRunDto ToDto(RebuildRun r, IReadOnlyDictionary<string, string> names) => new(
        r.Id, r.Kind, r.Status, r.Reason, names.NameOf(r.RequestedByUserId?.ToString()) ?? (r.Kind is RebuildKinds.InitialLoad or RebuildKinds.OperationalLoad ? UserNameLabels.System : null),
        r.RequestedAt, r.CompletedAt, r.EntriesLoaded, r.OpenItemsLoaded, r.LiveRowsMerged, r.Matched, r.Message);

    public static ReconciliationRunDto ToDto(ReconciliationRun r, IReadOnlyDictionary<string, string> names) => new(
        r.Id, r.Trigger, r.Status, names.NameOf(r.RequestedByUserId?.ToString()) ?? (r.Trigger == ReconciliationTriggers.Scheduled ? UserNameLabels.System : null),
        r.StartedAt, r.CompletedAt, r.KeysCompared, r.Differences, r.EngineEntryCount, r.ReportingEntryCount, r.Message);
}

public static class ListRebuildRunsHandler
{
    public static async Task<PagedResult<RebuildRunDto>> Handle(ListRebuildRuns query, ReportingCompanyGuard guard, IProjectionRunStore runs, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        var page = await runs.RebuildsAsync(company.OrganizationId, query.PageNumber, query.PageSize, cancellationToken);
        var names = await RunMapping.NamesAsync(users, company.OrganizationId, page.Items.Select(r => r.RequestedByUserId), cancellationToken);
        return new PagedResult<RebuildRunDto>(page.Items.Select(r => RunMapping.ToDto(r, names)).ToList(), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

public static class ListReconciliationRunsHandler
{
    public static async Task<PagedResult<ReconciliationRunDto>> Handle(ListReconciliationRuns query, ReportingCompanyGuard guard, IProjectionRunStore runs, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        var page = await runs.ReconciliationsAsync(company.OrganizationId, query.PageNumber, query.PageSize, cancellationToken);
        var names = await RunMapping.NamesAsync(users, company.OrganizationId, page.Items.Select(r => r.RequestedByUserId), cancellationToken);
        return new PagedResult<ReconciliationRunDto>(page.Items.Select(r => RunMapping.ToDto(r, names)).ToList(), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

public static class GetReconciliationRunHandler
{
    public static async Task<ReconciliationRunDetailDto> Handle(GetReconciliationRun query, ReportingCompanyGuard guard, IProjectionRunStore runs, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        // Another company's run id answers 404 (the read filters by the active company).
        var run = await runs.GetReconciliationAsync(company.OrganizationId, query.Id, cancellationToken) ?? throw new NotFoundException("Reconciliation run", query.Id);
        var page = await runs.DifferencesAsync(run.Id, query.PageNumber, query.PageSize, cancellationToken);
        var refs = await runs.NamesAsync(company.OrganizationId,
            page.Items.Where(d => d.LedgerAccountId is not null).Select(d => d.LedgerAccountId!.Value).Distinct().ToList(),
            page.Items.Where(d => d.OrganizationUnitId is not null).Select(d => d.OrganizationUnitId!.Value).Distinct().ToList(),
            page.Items.Where(d => d.PeriodId is not null).Select(d => d.PeriodId!.Value).Distinct().ToList(),
            page.Items.Where(d => d.PartyId is not null).Select(d => d.PartyId!.Value).Distinct().ToList(), cancellationToken);
        var names = await RunMapping.NamesAsync(users, company.OrganizationId, [run.RequestedByUserId], cancellationToken);
        var items = page.Items.Select(d => new ReconciliationDifferenceDto(
            d.Seq, d.Kind, Name(refs.Accounts, d.LedgerAccountId), Name(refs.Units, d.OrganizationUnitId), Name(refs.Periods, d.PeriodId), Name(refs.Parties, d.PartyId),
            d.ReportingDebit, d.ReportingCredit, d.EngineDebit, d.EngineCredit, d.Detail)).ToList();
        return new ReconciliationRunDetailDto(RunMapping.ToDto(run, names), new PagedResult<ReconciliationDifferenceDto>(items, page.PageNumber, page.PageSize, page.TotalCount));
    }

    /// <summary>The display name, or a short id when the projection does not know the row (never a silent blank).</summary>
    private static string? Name(IReadOnlyDictionary<Guid, string> names, Guid? id) =>
        id is not { } value ? null : names.TryGetValue(value, out var name) ? name : $"Unknown ({value.ToString()[..8]})";
}
