using Microsoft.EntityFrameworkCore;
using Nexora.Audit.Application.AuditRecords;
using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.Audit.Infrastructure.Persistence;

/// <summary>
/// Append-only audit store (AuditTrail.md §1.2). Appends are serialised by a transaction-scoped PostgreSQL advisory
/// lock, so the sequence numbers and the hash chain stay consistent even with several Audit replicas.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AuditRecordStore(AuditDbContext context, TimeProvider timeProvider) : IAuditRecordStore
{
    /// <summary>Advisory lock key that serialises chain appends (any constant unique within the audit database).</summary>
    public const long ChainLockKey = 7_131_000_001;

    public async Task<bool> AppendAsync(AuditRecordContent content, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AcquireChainLockAsync(cancellationToken);
        var appended = await AppendLockedAsync(content, cancellationToken);
        if (appended)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return appended;
    }

    /// <summary>Takes the chain lock; must be called inside an open transaction (released at commit/rollback).</summary>
    public Task AcquireChainLockAsync(CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", [ChainLockKey], cancellationToken);

    /// <summary>Appends one record; the caller holds the chain lock and owns the transaction.</summary>
    public async Task<bool> AppendLockedAsync(AuditRecordContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (await context.AuditRecords.AnyAsync(r => r.Id == content.EventId, cancellationToken))
        {
            return false;
        }

        var (sequence, previousHash) = await NextChainPositionAsync(cancellationToken);
        var record = AuditRecord.Append(content, sequence, previousHash, timeProvider.GetUtcNow());
        context.AuditRecords.Add(record);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>A record with the acting user's name from the user directory (left join; null when unknown).</summary>
    private sealed class RecordRow
    {
        public AuditRecord Record { get; init; } = null!;

        public string? Username { get; init; }

        public string? UserDisplayName { get; init; }
    }

    /// <summary>Sortable columns of the audit search (whitelist, <see cref="AuditRecordSortFields"/>).</summary>
    private static readonly SortMap<RecordRow> RowSort = new SortMap<RecordRow>()
        .Add(AuditRecordSortFields.OccurredAt, x => x.Record.OccurredAt)
        .Add(AuditRecordSortFields.Action, x => x.Record.Action)
        .Add(AuditRecordSortFields.Outcome, x => x.Record.Outcome)
        .Add(AuditRecordSortFields.Category, x => x.Record.Category)
        .Add(AuditRecordSortFields.EntityType, x => x.Record.EntityType)
        .Add(AuditRecordSortFields.User, x => x.Username);

    public async Task<PagedResult<AuditRecordSummaryDto>> SearchAsync(
        AuditRecordFilter filter,
        ListSort sort,
        AuditVisibility visibility,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(sort);
        var rows = Search(WithUsers(Filter(Visible(visibility), filter)), filter.Search);
        var totalCount = await rows.LongCountAsync(cancellationToken);
        var ordered = RowSort.Apply(rows, sort.Field, AuditRecordSortFields.OccurredAt, sort.Descending);
        var items = await (sort.Descending ? ordered.ThenByDescending(x => x.Record.SequenceNumber) : ordered.ThenBy(x => x.Record.SequenceNumber))
            .Skip(PagingLimits.Skip(pageNumber, pageSize))
            .Take(pageSize)
            .Select(x => new AuditRecordSummaryDto(
                x.Record.Id,
                x.Record.SequenceNumber,
                x.Record.OccurredAt,
                x.Record.SourceService,
                x.Record.Category,
                x.Record.Action,
                x.Record.Outcome,
                x.Record.UserId,
                x.Record.OrganizationId,
                x.Record.EntityType,
                x.Record.EntityId,
                x.Record.Summary,
                x.Record.CorrelationId,
                x.Username,
                x.UserDisplayName))
            .ToListAsync(cancellationToken);

        return new PagedResult<AuditRecordSummaryDto>(items, pageNumber, pageSize, totalCount);
    }

    /// <summary>Adds the user directory's names (left join on the user id text).</summary>
    private IQueryable<RecordRow> WithUsers(IQueryable<AuditRecord> records) =>
        from r in records
        join u in context.UserDirectory.AsNoTracking() on r.UserId equals u.UserId into users
        from u in users.DefaultIfEmpty()
        select new RecordRow { Record = r, Username = u == null ? null : u.Username, UserDisplayName = u == null ? null : u.DisplayName };

    /// <summary>Table search: part of the summary, action, entity id or the acting user's username.</summary>
    private static IQueryable<RecordRow> Search(IQueryable<RecordRow> rows, string? search) =>
        SearchPatterns.Contains(search) is { } text
            ? rows.Where(x => EF.Functions.ILike(x.Record.Summary, text) || EF.Functions.ILike(x.Record.Action, text)
                || (x.Record.EntityId != null && EF.Functions.ILike(x.Record.EntityId, text))
                || (x.Username != null && EF.Functions.ILike(x.Username, text)))
            : rows;

    private static IQueryable<AuditRecord> Filter(IQueryable<AuditRecord> query, AuditRecordFilter filter)
    {
        query = query.Where(r => r.OccurredAt >= filter.From && r.OccurredAt < filter.To);
        if (filter.UserId is not null)
        {
            query = query.Where(r => r.UserId == filter.UserId);
        }

        if (filter.OrganizationId is not null)
        {
            query = query.Where(r => r.OrganizationId == filter.OrganizationId);
        }

        if (filter.Category is not null)
        {
            query = query.Where(r => r.Category == filter.Category);
        }

        if (filter.Action is not null)
        {
            query = query.Where(r => r.Action == filter.Action);
        }

        if (filter.Outcome is not null)
        {
            query = query.Where(r => r.Outcome == filter.Outcome);
        }

        if (filter.EntityType is not null)
        {
            query = query.Where(r => r.EntityType == filter.EntityType);
        }

        if (filter.EntityId is not null)
        {
            query = query.Where(r => r.EntityId == filter.EntityId);
        }

        return filter.CorrelationId is not null ? query.Where(r => r.CorrelationId == filter.CorrelationId) : query;
    }

    public Task<AuditRecord?> GetAsync(Guid id, AuditVisibility visibility, CancellationToken cancellationToken) =>
        Visible(visibility).FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    /// <summary>Records of the caller's organisation, plus those without one for a System Administrator (S5-Q1).</summary>
    private IQueryable<AuditRecord> Visible(AuditVisibility visibility) =>
        context.AuditRecords.AsNoTracking().Where(r =>
            r.OrganizationId == visibility.OrganizationId
            || (visibility.IncludeWithoutOrganization && r.OrganizationId == null));

    public async Task<(long? First, long? Last)> GetSequenceRangeAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken)
    {
        var inRange = context.AuditRecords.AsNoTracking().Where(r => r.OccurredAt >= from && r.OccurredAt < to);
        var first = await inRange.MinAsync(r => (long?)r.SequenceNumber, cancellationToken);
        var last = await inRange.MaxAsync(r => (long?)r.SequenceNumber, cancellationToken);
        return (first, last);
    }

    public async Task<IReadOnlyList<AuditRecord>> GetBySequenceAsync(
        long fromSequence,
        long toSequence,
        int maxCount,
        CancellationToken cancellationToken) =>
        await context.AuditRecords.AsNoTracking()
            .Where(r => r.SequenceNumber >= fromSequence && r.SequenceNumber <= toSequence)
            .OrderBy(r => r.SequenceNumber)
            .Take(maxCount)
            .ToListAsync(cancellationToken);

    public Task<AuditChainCheckpoint?> GetLatestCheckpointBeforeAsync(long sequenceNumber, CancellationToken cancellationToken) =>
        context.ChainCheckpoints.AsNoTracking()
            .Where(c => c.LastSequenceNumber < sequenceNumber)
            .OrderByDescending(c => c.LastSequenceNumber)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<(long Sequence, string PreviousHash)> NextChainPositionAsync(CancellationToken cancellationToken)
    {
        var last = await context.AuditRecords.AsNoTracking()
            .OrderByDescending(r => r.SequenceNumber)
            .Select(r => new { r.SequenceNumber, r.RecordHash })
            .FirstOrDefaultAsync(cancellationToken);
        var checkpoint = await context.ChainCheckpoints.AsNoTracking()
            .OrderByDescending(c => c.LastSequenceNumber)
            .Select(c => new { c.LastSequenceNumber, c.LastRecordHash })
            .FirstOrDefaultAsync(cancellationToken);

        // After retention dropped the newest-sequence records' partition (late arrivals), the checkpoint is the tip.
        if (checkpoint is not null && (last is null || checkpoint.LastSequenceNumber > last.SequenceNumber))
        {
            return (checkpoint.LastSequenceNumber + 1, checkpoint.LastRecordHash);
        }

        return last is null ? (1, AuditHashChain.GenesisHash) : (last.SequenceNumber + 1, last.RecordHash);
    }
}
