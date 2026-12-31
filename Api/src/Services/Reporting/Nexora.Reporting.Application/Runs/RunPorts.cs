using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Application.Runs;

/// <summary>Persistence of rebuild and reconciliation runs (every read filters by the company).</summary>
public interface IProjectionRunStore
{
    void Add(RebuildRun run);

    void Add(ReconciliationRun run);

    /// <summary>The latest ledger run (initial load, manual rebuild, upgrade).</summary>
    Task<RebuildRun?> LatestRebuildAsync(Guid organizationId, CancellationToken cancellationToken);

    /// <summary>C12a: the latest operational load or rebuild run.</summary>
    Task<RebuildRun?> LatestOperationalRunAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<ReconciliationRun?> LatestReconciliationAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<PagedResult<RebuildRun>> RebuildsAsync(Guid organizationId, int pageNumber, int pageSize, CancellationToken cancellationToken);

    Task<PagedResult<ReconciliationRun>> ReconciliationsAsync(Guid organizationId, int pageNumber, int pageSize, CancellationToken cancellationToken);

    Task<ReconciliationRun?> GetReconciliationAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    Task<PagedResult<ReconciliationDifference>> DifferencesAsync(Guid runId, int pageNumber, int pageSize, CancellationToken cancellationToken);

    /// <summary>Display names from the projection (accounts "code – name", units, periods, parties) of the company.</summary>
    Task<ReferenceNames> NamesAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, IReadOnlyCollection<Guid> unitIds, IReadOnlyCollection<Guid> periodIds,
        IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken);
}

public sealed record ReferenceNames(
    IReadOnlyDictionary<Guid, string> Accounts, IReadOnlyDictionary<Guid, string> Units, IReadOnlyDictionary<Guid, string> Periods, IReadOnlyDictionary<Guid, string> Parties);

/// <summary>The stale threshold <c>reports.freshness.warn-seconds</c> (Configuration service, read in user requests).</summary>
public interface IFreshnessSettings
{
    Task<int> WarnSecondsAsync(Guid organizationId, CancellationToken cancellationToken);
}
