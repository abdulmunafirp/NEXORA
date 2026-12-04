using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Workflow.Application.Approvals;
using Nexora.Workflow.Domain.Approvals;

namespace Nexora.Workflow.Infrastructure.Persistence;

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ApprovalRuleRepository(WorkflowDbContext context) : IApprovalRuleRepository
{
    public Task<ApprovalRule?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.ApprovalRules.Include(r => r.Levels).FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ApprovalRule>> ListAsync(Guid organizationId, string? transactionType, CancellationToken cancellationToken) =>
        await context.ApprovalRules.AsNoTracking().Include(r => r.Levels)
            .Where(r => r.OrganizationId == organizationId && (transactionType == null || r.TransactionType == transactionType))
            .OrderByDescending(r => r.Active).ThenBy(r => r.TransactionType).ThenBy(r => r.Priority).ThenBy(r => r.Name)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ApprovalRule>> ListActiveAsync(Guid organizationId, string transactionType, CancellationToken cancellationToken) =>
        await context.ApprovalRules.Include(r => r.Levels)
            .Where(r => r.OrganizationId == organizationId && r.TransactionType == transactionType && r.Active)
            .ToListAsync(cancellationToken);

    public Task<IAsyncDisposable> LockAsync(Guid organizationId, CancellationToken cancellationToken) =>
        AdvisoryLock.AcquireAsync(context, $"workflow.rules:{organizationId}", cancellationToken);

    public void Add(ApprovalRule rule) => context.ApprovalRules.Add(rule);

    public void ExpectVersion(ApprovalRule rule, uint rowVersion) => context.Entry(rule).Property(nameof(ApprovalRule.RowVersion)).OriginalValue = rowVersion;
}

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ApprovalInstanceRepository(WorkflowDbContext context) : IApprovalInstanceRepository
{
    public Task<ApprovalInstance?> GetAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        context.ApprovalInstances.Include(i => i.Steps).FirstOrDefaultAsync(i => i.OrganizationId == organizationId && i.Id == id, cancellationToken);

    public Task<ApprovalInstance?> FindBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        context.ApprovalInstances.Include(i => i.Steps).FirstOrDefaultAsync(i => i.SubmissionId == submissionId, cancellationToken);

    public async Task<IReadOnlyList<ApprovalInstance>> ListPendingAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.ApprovalInstances.AsNoTracking().Include(i => i.Steps)
            .Where(i => i.OrganizationId == organizationId && i.Status == ApprovalStatuses.Pending)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ApprovalInstance>> ListDecidedByAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken) =>
        await context.ApprovalInstances.AsNoTracking().Include(i => i.Steps)
            .Where(i => i.OrganizationId == organizationId && i.Steps.Any(s => s.DecidedByUserId == userId))
            .OrderByDescending(i => i.Steps.Where(s => s.DecidedByUserId == userId).Max(s => s.DecidedAt))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ApprovalInstance>> ListByTransactionAsync(Guid organizationId, string transactionType, Guid transactionId, CancellationToken cancellationToken) =>
        await context.ApprovalInstances.AsNoTracking().Include(i => i.Steps)
            .Where(i => i.OrganizationId == organizationId && i.TransactionType == transactionType && i.TransactionId == transactionId)
            .OrderBy(i => i.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<ApprovalInstance> Items, long Total)> SearchAsync(InstanceSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = context.ApprovalInstances.AsNoTracking().Where(i => i.OrganizationId == search.OrganizationId);
        query = string.IsNullOrWhiteSpace(search.Status) ? query : query.Where(i => i.Status == search.Status);
        query = string.IsNullOrWhiteSpace(search.TransactionType) ? query : query.Where(i => i.TransactionType == search.TransactionType);
        var total = await query.LongCountAsync(cancellationToken);
        var items = await query.Include(i => i.Steps).OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id)
            .Skip(PagingLimits.Skip(search.PageNumber, search.PageSize)).Take(search.PageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public void Add(ApprovalInstance instance) => context.ApprovalInstances.Add(instance);

    public void ExpectVersion(ApprovalInstance instance, uint rowVersion) => context.Entry(instance).Property(nameof(ApprovalInstance.RowVersion)).OriginalValue = rowVersion;
}

/// <summary>
/// A PostgreSQL session advisory lock on the context's own connection, kept open until released: it spans the rule
/// checks and the outbox commit, which runs on the same connection.
/// </summary>
internal static class AdvisoryLock
{
    public static async Task<IAsyncDisposable> AcquireAsync(DbContext context, string key, CancellationToken cancellationToken)
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock(hashtextextended({key}, 0))", cancellationToken);
        return new Releaser(context, key);
    }

    private sealed class Releaser(DbContext context, string key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({key}, 0))");
            }
            finally
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }
}
