using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.Audit.Application.AuditRecords;

/// <summary>Search filters for audit records (AuditTrail.md §1.3).</summary>
public sealed record AuditRecordFilter(
    DateTimeOffset From,
    DateTimeOffset To,
    string? UserId,
    Guid? OrganizationId,
    string? Category,
    string? Action,
    string? Outcome,
    string? EntityType,
    string? EntityId,
    string? CorrelationId,
    string? Search = null);

/// <summary>Sortable fields of the audit search (<c>sortBy</c>); the default is <see cref="OccurredAt"/> descending.</summary>
public static class AuditRecordSortFields
{
    public const string OccurredAt = "occurredAt";
    public const string Action = "action";
    public const string Outcome = "outcome";
    public const string Category = "category";
    public const string EntityType = "entityType";

    /// <summary>The acting user's username (from the user directory; records without a known user sort last).</summary>
    public const string User = "user";

    public static IReadOnlyList<string> All { get; } = [OccurredAt, Action, Outcome, Category, EntityType, User];
}

/// <summary>
/// Which records a caller may read (AuditTrail.md §1.3, S5-Q1): those of the active organisation and, for a System
/// Administrator, those without an organisation. <see cref="None"/> (no scope) reads nothing.
/// </summary>
public sealed record AuditVisibility(Guid OrganizationId, bool IncludeWithoutOrganization)
{
    public static AuditVisibility None { get; } = new(Guid.Empty, false);

    public static AuditVisibility From(DataScopeSnapshot scope) =>
        scope.Granted ? new AuditVisibility(scope.OrganizationId, scope.SystemAdministrator) : None;
}

/// <summary>Append-only store of audit records. There is deliberately no update or delete operation.</summary>
public interface IAuditRecordStore
{
    /// <summary>
    /// Appends a record to the hash chain in its own transaction, serialised by a database advisory lock.
    /// Returns <c>false</c> (and stores nothing) when a record with the same event id already exists.
    /// </summary>
    Task<bool> AppendAsync(AuditRecordContent content, CancellationToken cancellationToken);

    /// <summary>One page of visible records matching the filter, in the requested order (ties broken by sequence number).</summary>
    Task<PagedResult<AuditRecordSummaryDto>> SearchAsync(AuditRecordFilter filter, ListSort sort, AuditVisibility visibility, int pageNumber, int pageSize, CancellationToken cancellationToken);

    /// <summary>One record, or null when it does not exist or is not visible to the caller (404, not disclosed).</summary>
    Task<AuditRecord?> GetAsync(Guid id, AuditVisibility visibility, CancellationToken cancellationToken);

    /// <summary>Lowest and highest sequence numbers of records that occurred in the range (both <c>null</c> when none).</summary>
    Task<(long? First, long? Last)> GetSequenceRangeAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    /// <summary>Records with <c>fromSequence &lt;= sequence_number &lt;= toSequence</c>, ascending, at most <paramref name="maxCount"/>.</summary>
    Task<IReadOnlyList<AuditRecord>> GetBySequenceAsync(long fromSequence, long toSequence, int maxCount, CancellationToken cancellationToken);

    /// <summary>The checkpoint with the highest <c>last_sequence_number</c> below <paramref name="sequenceNumber"/>, if any.</summary>
    Task<AuditChainCheckpoint?> GetLatestCheckpointBeforeAsync(long sequenceNumber, CancellationToken cancellationToken);
}
