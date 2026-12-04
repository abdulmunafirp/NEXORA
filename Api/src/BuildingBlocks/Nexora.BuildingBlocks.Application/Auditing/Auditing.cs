namespace Nexora.BuildingBlocks.Application.Auditing;

/// <summary>Audit categories (AuditTrail.md §1.1).</summary>
public static class AuditCategories
{
    public const string Security = "Security";
    public const string UserAdministration = "UserAdministration";
    public const string Organization = "Organization";
    public const string Configuration = "Configuration";
    public const string MasterData = "MasterData";
    public const string Transaction = "Transaction";
    public const string Platform = "Platform";

    /// <summary>Reporting: projection rebuild and reconciliation runs, later report export and print (Phase 3).</summary>
    /// <remarks>The Audit service must accept this category before any service emits it (deployment order: Audit first).</remarks>
    public const string Report = "Report";
}

/// <summary>Audit outcomes (AuditTrail.md §1.1).</summary>
public static class AuditOutcomes
{
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const string Denied = "Denied";
}

/// <summary>
/// One audit record to publish. Field names follow <c>AuditRecordedV1</c>. Value dictionaries contain changed
/// fields only (see <see cref="AuditChanges.Diff"/>); they are masked and size-limited by the publisher.
/// </summary>
public sealed record AuditEntry
{
    /// <summary>One of <see cref="AuditCategories"/>.</summary>
    public required string Category { get; init; }

    /// <summary>Dotted verb, e.g. <c>admin.organization.created</c>.</summary>
    public required string Action { get; init; }

    /// <summary>One of <see cref="AuditOutcomes"/>.</summary>
    public string Outcome { get; init; } = AuditOutcomes.Succeeded;

    /// <summary>Short human-readable description without secrets (truncated to 500 characters).</summary>
    public required string Summary { get; init; }

    public string? EntityType { get; init; }

    public string? EntityId { get; init; }

    /// <summary>Changed fields before the change.</summary>
    public IReadOnlyDictionary<string, object?>? PreviousValues { get; init; }

    /// <summary>Changed fields after the change.</summary>
    public IReadOnlyDictionary<string, object?>? NewValues { get; init; }

    /// <summary>Extra context (e.g. the required permission, query filters).</summary>
    public IReadOnlyDictionary<string, object?>? Metadata { get; init; }

    /// <summary>
    /// Acting user. When <c>null</c>, the current request's user is used. Set it explicitly where there is no
    /// authenticated request (message handlers, failed logins).
    /// </summary>
    public string? UserId { get; init; }

    /// <summary>Organisation context. When <c>null</c>, the current request's organisation is used.</summary>
    public Guid? OrganizationId { get; init; }
}

/// <summary>
/// Publishes audit records (AuditTrail.md §1.1). <see cref="RecordAsync"/> queues the record in the transactional
/// outbox: it is stored only if the caller's <c>IUnitOfWork.SaveChangesAsync</c> commits, so an audit record exists
/// if and only if the change it describes was committed. Never publish audit separately after the commit.
/// </summary>
public interface IAuditPublisher
{
    ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken);
}

/// <summary>Builds the "changed fields only" value sets for <see cref="AuditEntry"/>.</summary>
public static class AuditChanges
{
    /// <summary>
    /// Compares two snapshots and returns only the fields whose values differ. Fields missing on one side are
    /// treated as <c>null</c>. Pass <c>null</c> as <paramref name="before"/> for creations and as
    /// <paramref name="after"/> for removals.
    /// </summary>
    public static (IReadOnlyDictionary<string, object?>? Previous, IReadOnlyDictionary<string, object?>? Current) Diff(
        IReadOnlyDictionary<string, object?>? before,
        IReadOnlyDictionary<string, object?>? after)
    {
        var previous = new Dictionary<string, object?>(StringComparer.Ordinal);
        var current = new Dictionary<string, object?>(StringComparer.Ordinal);
        var keys = (before?.Keys ?? []).Union(after?.Keys ?? [], StringComparer.Ordinal);

        foreach (var key in keys)
        {
            object? oldValue = null;
            object? newValue = null;
            var hadOld = before?.TryGetValue(key, out oldValue) ?? false;
            var hasNew = after?.TryGetValue(key, out newValue) ?? false;
            if (ValuesEqual(oldValue, newValue) && hadOld == hasNew)
            {
                continue;
            }

            if (before is not null)
            {
                previous[key] = oldValue;
            }

            if (after is not null)
            {
                current[key] = newValue;
            }
        }

        return (before is null ? null : previous, after is null ? null : current);
    }

    /// <summary>Value equality, comparing collections (other than strings) element by element in order.</summary>
    private static bool ValuesEqual(object? left, object? right)
    {
        if (left is System.Collections.IEnumerable leftItems and not string
            && right is System.Collections.IEnumerable rightItems and not string)
        {
            return leftItems.Cast<object?>().SequenceEqual(rightItems.Cast<object?>());
        }

        return Equals(left, right);
    }
}
