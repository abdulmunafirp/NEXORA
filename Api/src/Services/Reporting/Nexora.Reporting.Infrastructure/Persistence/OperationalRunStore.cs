using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Reporting.Application.Operational;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class OperationalRunStore(ReportingDbContext context) : IOperationalRunStore
{
    public void Add(OperationalReconciliationRun run) => context.OperationalRuns.Add(run);

    public void Add(OperationalReconciliationDifference difference) => context.OperationalDifferences.Add(difference);

    public Task<OperationalReconciliationRun?> TrackAsync(Guid id, CancellationToken cancellationToken) =>
        context.OperationalRuns.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public void Reset() => context.ChangeTracker.Clear();

    public Task<OperationalReconciliationRun?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.OperationalRuns.AsNoTracking().FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public async Task<PagedResult<OperationalReconciliationRun>> RunsAsync(Guid organizationId, string? outcome, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.OperationalRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId);
        if (!string.IsNullOrEmpty(outcome))
        {
            query = query.Where(r => r.Outcome == outcome);
        }

        var items = await query.OrderByDescending(r => r.StartedAt).Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<OperationalReconciliationRun>(items, pageNumber, pageSize, await query.CountAsync(cancellationToken));
    }

    public async Task<PagedResult<OperationalReconciliationDifference>> DifferencesAsync(Guid runId, string? check, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.OperationalDifferences.AsNoTracking().Where(d => d.RunId == runId);
        if (!string.IsNullOrEmpty(check))
        {
            query = query.Where(d => d.CheckCode == check);
        }

        var items = await query.OrderBy(d => d.Seq).Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<OperationalReconciliationDifference>(items, pageNumber, pageSize, await query.CountAsync(cancellationToken));
    }

    public Task<OperationalReconciliationRun?> LatestAsync(Guid organizationId, bool finishedOnly, CancellationToken cancellationToken)
    {
        var query = context.OperationalRuns.AsNoTracking().Where(r => r.OrganizationId == organizationId);
        if (finishedOnly)
        {
            query = query.Where(r => r.Outcome == ReconciliationOutcomes.Matched || r.Outcome == ReconciliationOutcomes.Drift);
        }

        return query.OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, (string Code, string Name)>> AccountsAsync(Guid organizationId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken) =>
        accountIds.Count == 0
            ? new Dictionary<Guid, (string, string)>()
            : await context.Accounts.AsNoTracking().Where(a => a.OrganizationId == organizationId && accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => (a.Code, a.Name), cancellationToken);
}
