using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Application.Runs;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Application.OperationalData;

/// <summary>
/// C12a: request an operational rebuild of the active company (OperationalReports.md §1.5): every feed is re-read into the live operational
/// tables and rows the owners no longer hold are removed. Needs the whole company in the caller's scope; reason 10–500 characters.
/// </summary>
public sealed record RequestOperationalRebuild(string Reason);

public sealed class RequestOperationalRebuildValidator : AbstractValidator<RequestOperationalRebuild>
{
    public RequestOperationalRebuildValidator() =>
        RuleFor(r => r.Reason).NotEmpty().Must(r => r.Trim().Length is >= 10 and <= RebuildRun.ReasonMaxLength)
            .WithErrorCode("rebuild.reason_invalid").WithMessage("Give a reason of 10 to 500 characters.");
}

public static class RequestOperationalRebuildHandler
{
    /// <summary>
    /// 202 with the run id; 409 <c>reporting.rebuild_running</c> while an operational load or rebuild runs; 503 while the operational data
    /// is not loaded yet (the request starts the load). The run worker executes it; completion and failure are audited.
    /// </summary>
    public static async Task<RunRequestedDto> Handle(
        RequestOperationalRebuild command, ReportingCompanyGuard guard, IDataScope dataScope, IProjectionRunStore runs, ICurrentUser currentUser, IUnitOfWork unitOfWork,
        TimeProvider time, CancellationToken cancellationToken)
    {
        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        if (!dataScope.IsIgnored && dataScope.Current is not { AllUnits: true, OwnOnly: false, AssignedOnly: false })
        {
            throw new DataScopeDeniedException("ReportingRebuildRun", company.OrganizationId, null);
        }

        switch (company.OperationalStatus)
        {
            case CompanyStatuses.Live:
                break;
            case CompanyStatuses.Rebuilding:
                throw new ConflictException(ReportingRunErrors.RebuildRunning, "A load or rebuild of this company's operational data is already running.");
            default:
                if (company.RequestOperationalLoad())
                {
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }

                throw new DependencyUnavailableException(RunRequestRules.NotReadyMessage);
        }

        var run = RebuildRun.Request(company.OrganizationId, RebuildKinds.OperationalRebuild, command.Reason.Trim(), Guid.TryParse(currentUser.UserId, out var user) ? user : null,
            time.GetUtcNow());
        runs.Add(run);
        company.StartOperationalRebuild();
        await unitOfWork.SaveChangesAsync(cancellationToken); // ux_rebuild_runs_operational_running → 409 reporting.rebuild_running
        return new RunRequestedDto(run.Id);
    }
}
