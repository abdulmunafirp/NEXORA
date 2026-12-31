using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Application.Companies;

/// <summary>
/// The reporting company of the request: the session's active organisation, which must be a company (financial entity) –
/// the same rule as the accounting services. A unit the store does not know yet is read once from User Administration with
/// the caller's token. The company is registered in the store on first sight, so the sync worker loads it.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ReportingCompanyGuard(IReportingStore store, IOrganizationDirectory directory, ICurrentUser currentUser, TimeProvider time)
{
    public const string NotFinancialEntity = "organization_not_financial_entity";
    public const string NoActiveOrganization = "organization_required";

    /// <summary>The active company and its store row (created as <c>NotLoaded</c> when new).</summary>
    public async Task<(ReportingOrganization Organization, ReportingCompany Company)> ActiveCompanyAsync(CancellationToken cancellationToken)
    {
        if (currentUser.OrganizationId is not { } organizationId)
        {
            throw Invalid(NoActiveOrganization, "The session has no active organisation.");
        }

        var organization = await FindOrganizationAsync(organizationId, cancellationToken) ?? throw new NotFoundException("Organisation", organizationId);
        if (!organization.IsFinancialEntity)
        {
            throw Invalid(NotFinancialEntity, "Reports belong to a company (financial entity). Switch to a company to continue.");
        }

        return (organization, await store.TrackCompanyAsync(organizationId, cancellationToken));
    }

    private async Task<ReportingOrganization?> FindOrganizationAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (await store.GetOrganizationAsync(organizationId, cancellationToken) is { } known)
        {
            return known;
        }

        if (await directory.FindAsync(organizationId, cancellationToken) is not { } facts)
        {
            return null;
        }

        await store.InsertIfMissingAsync(ReportingOrganization.From(facts, time.GetUtcNow()), cancellationToken);
        return await store.GetOrganizationAsync(organizationId, cancellationToken);
    }

    private static ValidationException Invalid(string code, string message) =>
        new([new ValidationFailure("organizationId", message) { ErrorCode = code }]);
}

/// <summary>Reporting data status of the active company (ReportingProjections.md §1.6; C2 adds freshness and runs).</summary>
public sealed record GetProjectionStatus;

/// <summary>
/// Load state of a company in the reporting store. <c>PendingSyncs</c> lists the sync requests waiting for the worker
/// (<c>chart</c>, <c>calendar</c>, <c>parties</c>); <c>Counts</c> are the reference rows held for the company. C2:
/// <c>Freshness</c> (data as of, pending postings, lag, stale, last Engine check), the ledger line counter, the latest runs,
/// and <c>Running</c> (a load or run in progress – the screen refreshes every 5 s while true).
/// </summary>
public sealed record ProjectionStatusDto(
    Guid OrganizationId,
    string OrganizationCode,
    string OrganizationName,
    string Status,
    DateTimeOffset? LoadStartedAt,
    DateTimeOffset? LoadedAt,
    DateTimeOffset? LastEventAt,
    string ReconciliationStatus,
    DateTimeOffset? LastReconciledAt,
    string? FaultMessage,
    DateTimeOffset? NextAttemptAt,
    IReadOnlyList<string> PendingSyncs,
    ReferenceCounts Counts,
    Freshness Freshness,
    long LedgerLines,
    Runs.RebuildRunDto? LastRebuild,
    Runs.ReconciliationRunDto? LastReconciliation,
    bool Running,
    OperationalStatusDto Operational);

/// <summary>
/// C12a (OperationalReports.md §1.5, E-C12-6): the <i>Operational data</i> card – operational status, first load, newest applied
/// operational event, pending re-reads, the latest operational load / rebuild run, and <c>Running</c> (load or rebuild in progress).
/// </summary>
public sealed record OperationalStatusDto(
    string Status, DateTimeOffset? LoadedAt, DateTimeOffset? LastEventAt, IReadOnlyList<string> PendingResyncs, Runs.RebuildRunDto? LastRun, bool Running);

public static class GetProjectionStatusHandler
{
    /// <summary>
    /// No Engine call and no <c>count(*)</c> over the ledger: freshness comes from the probe columns, the line count from the
    /// counter (C2 plan §5, §7).
    /// </summary>
    public static async Task<ProjectionStatusDto> Handle(
        GetProjectionStatus query, ReportingCompanyGuard guard, IReportingStore store, Runs.IProjectionRunStore runs, Runs.IFreshnessSettings settings,
        IUserNameResolver users, TimeProvider time, CancellationToken cancellationToken)
    {
        var (organization, company) = await guard.ActiveCompanyAsync(cancellationToken);
        var freshness = company.FreshnessAt(time.GetUtcNow(), await settings.WarnSecondsAsync(company.OrganizationId, cancellationToken));
        var rebuild = await runs.LatestRebuildAsync(company.OrganizationId, cancellationToken);
        var reconciliation = await runs.LatestReconciliationAsync(company.OrganizationId, cancellationToken);
        var operationalRun = await runs.LatestOperationalRunAsync(company.OrganizationId, cancellationToken);
        var names = await Runs.RunMapping.NamesAsync(users, company.OrganizationId,
            [rebuild?.RequestedByUserId, reconciliation?.RequestedByUserId, operationalRun?.RequestedByUserId], cancellationToken);
        var operational = new OperationalStatusDto(
            company.OperationalStatus, company.OperationalLoadedAt, company.OperationalLastEventAt, company.OperationalResyncKinds(),
            operationalRun is null ? null : Runs.RunMapping.ToDto(operationalRun, names),
            company.OperationalStatus is CompanyStatuses.Loading or CompanyStatuses.Rebuilding || operationalRun?.Status == Domain.Runs.RunStatuses.Running);
        var running = company.Status is CompanyStatuses.NotLoaded or CompanyStatuses.Loading or CompanyStatuses.Rebuilding
                      || rebuild?.Status == Domain.Runs.RunStatuses.Running || reconciliation?.Status == Domain.Runs.ReconciliationOutcomes.Running;
        var pending = new List<string>();
        if (company.ChartSyncRequestedAt is not null)
        {
            pending.Add("chart");
        }

        if (company.CalendarSyncRequestedAt is not null)
        {
            pending.Add("calendar");
        }

        if (company.PartySyncRequestedAt is not null)
        {
            pending.Add("parties");
        }

        if (company.OrganizationSyncRequestedAt is not null)
        {
            pending.Add("organizations");
        }

        return new ProjectionStatusDto(
            company.OrganizationId, organization.Code, organization.Name, company.Status, company.LoadStartedAt, company.LoadedAt, company.LastEventAt,
            company.ReconciliationStatus, company.LastReconciledAt, company.FaultMessage, company.NextAttemptAt, pending,
            await store.CountAsync(company.OrganizationId, cancellationToken), freshness, company.LedgerLineCount,
            rebuild is null ? null : Runs.RunMapping.ToDto(rebuild, names), reconciliation is null ? null : Runs.RunMapping.ToDto(reconciliation, names), running, operational);
    }
}
