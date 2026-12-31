using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Reporting.Application.Companies;

namespace Nexora.Reporting.Application.Runs;

/// <summary>
/// Development-only test seam (Q4, R-C4-a): a test holds a manual rebuild in its pause before the swap for as long as its
/// set-up takes and releases it afterwards, instead of racing the fixed <c>Reporting:Testing:RebuildPauseSeconds</c>.
/// Only available while that pause is configured, which start-up refuses outside the Development environment.
/// </summary>
public interface IRebuildTestHold
{
    /// <summary>True while the rebuild pause test seam is configured.</summary>
    bool Enabled { get; }

    /// <summary>Holds the run in its pause before the swap (also when it is already pausing).</summary>
    void Hold(Guid runId);

    /// <summary>Ends the hold of the run; its swap follows.</summary>
    void Release(Guid runId);

    /// <summary>The pause before the swap: the configured seconds, or for a held run until it is released (bounded by the hold limit).</summary>
    Task PauseAsync(Guid runId, CancellationToken cancellationToken);
}

/// <summary>Holds (<paramref name="Hold"/> true) or releases a manual rebuild run of the active company in its test pause.</summary>
public sealed record HoldRebuildRun(Guid Id, bool Hold);

/// <summary>Answer of a hold or release.</summary>
public sealed record RebuildTestHoldDto(Guid RunId, bool Held);

public static class HoldRebuildRunHandler
{
    /// <summary>404 when the seam is off or the run is not the active company's latest rebuild.</summary>
    public static async Task<RebuildTestHoldDto> Handle(
        HoldRebuildRun command, IRebuildTestHold holds, ReportingCompanyGuard guard, IProjectionRunStore runs, CancellationToken cancellationToken)
    {
        if (!holds.Enabled)
        {
            throw new NotFoundException("Rebuild test hold", command.Id);
        }

        var (_, company) = await guard.ActiveCompanyAsync(cancellationToken);
        var latest = await runs.LatestRebuildAsync(company.OrganizationId, cancellationToken);
        if (latest is null || latest.Id != command.Id)
        {
            throw new NotFoundException("Rebuild run", command.Id);
        }

        if (command.Hold)
        {
            holds.Hold(command.Id);
        }
        else
        {
            holds.Release(command.Id);
        }

        return new RebuildTestHoldDto(command.Id, command.Hold);
    }
}
