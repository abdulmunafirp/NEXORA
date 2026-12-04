namespace Nexora.BuildingBlocks.Application.Abstractions;

/// <summary>
/// The effective data scope of the current user in the active organisation (DataAccessScopes.md §1.2).
/// <see cref="Granted"/> false means the user may see nothing (not loaded, inactive, not assigned): fail closed.
/// </summary>
/// <param name="Granted">The user may see data of <see cref="OrganizationId"/> at all.</param>
/// <param name="OrganizationId">The active organisation (token <c>org</c> claim).</param>
/// <param name="AllUnits">No unit restriction for reads (no Unit scope rows).</param>
/// <param name="UnitIds">Active units the user may write to (and read, unless <see cref="AllUnits"/>).</param>
/// <param name="OwnOnly">Only records the user created.</param>
/// <param name="AssignedOnly">Only records assigned to the user (OR with <see cref="OwnOnly"/>).</param>
/// <param name="SystemAdministrator">The user holds System Administrator in the organisation (AuditTrail.md §1.3, S5-Q1).</param>
/// <param name="UserId">The user (token <c>sub</c>).</param>
public sealed record DataScopeSnapshot(
    bool Granted,
    Guid OrganizationId,
    bool AllUnits,
    IReadOnlyList<Guid> UnitIds,
    bool OwnOnly,
    bool AssignedOnly,
    bool SystemAdministrator,
    Guid UserId)
{
    /// <summary>Nothing visible (the state before the scope is loaded, or for a user without access).</summary>
    public static DataScopeSnapshot None { get; } = new(false, Guid.Empty, false, [], false, false, false, Guid.Empty);
}

/// <summary>
/// The data scope of the current request. Loaded once per request (Security building block); read by the EF Core query
/// filters and the write check of the Infrastructure building block.
/// </summary>
public interface IDataScope
{
    /// <summary>The loaded scope, or <see cref="DataScopeSnapshot.None"/>.</summary>
    DataScopeSnapshot Current { get; }

    /// <summary>True inside <see cref="IgnoreDataScope"/>: filters and the write check are off.</summary>
    bool IsIgnored { get; }

    /// <summary>
    /// Turns the data scope off until the returned handle is disposed. Only for system operations without a user (message
    /// consumers, seeders); never from API controllers. Every use states its reason in code (DataAccessScopes.md §1.2).
    /// </summary>
    IDisposable IgnoreDataScope(string reason);
}

/// <summary>
/// Holder of the data scope. Both the request's scope and the "ignored" switch live in the <b>async flow</b>, not in the
/// instance: Wolverine runs every handler in its own DI scope and may construct dependencies inline, so several
/// <see cref="DataScopeState"/> instances serve one operation and must agree.
/// <list type="bullet">
/// <item>The Security building block makes the request's scope ambient (<see cref="EnterRequest"/>) for the rest of the
/// request; message consumers and background work start without one (nothing visible).</item>
/// <item><see cref="IgnoreDataScope"/> switches filters and the write check off for everything awaited inside the
/// returned handle (system operations only).</item>
/// </list>
/// </summary>
public sealed class DataScopeState : IDataScope
{
    private static readonly AsyncLocal<DataScopeSnapshot?> Ambient = new();
    private static readonly AsyncLocal<IgnoreFrame?> Ignored = new();
    private DataScopeSnapshot? _explicit;

    public DataScopeSnapshot Current => _explicit ?? Ambient.Value ?? DataScopeSnapshot.None;

    public bool IsIgnored => Ignored.Value is not null;

    /// <summary>The reason given by the innermost active <see cref="IgnoreDataScope"/> (for logs and diagnostics).</summary>
    public static string? IgnoreReason => Ignored.Value?.Reason;

    /// <summary>Makes <paramref name="snapshot"/> the scope of the current request (async flow) until the handle is disposed.</summary>
    public static IDisposable EnterRequest(DataScopeSnapshot snapshot)
    {
        var previous = Ambient.Value;
        Ambient.Value = snapshot;
        return new Restore(() => Ambient.Value = previous);
    }

    /// <summary>Sets the scope of this instance only (takes precedence over the ambient request scope).</summary>
    public void Set(DataScopeSnapshot snapshot) => _explicit = snapshot ?? DataScopeSnapshot.None;

    public IDisposable IgnoreDataScope(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var previous = Ignored.Value;
        Ignored.Value = new IgnoreFrame(reason);
        return new Restore(() => Ignored.Value = previous);
    }

    private sealed record IgnoreFrame(string Reason);

    private sealed class Restore(Action restore) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                restore();
            }
        }
    }
}

/// <summary>
/// A write outside the user's data scope (DataAccessScopes.md §1.2 step 3): HTTP 403 <c>data_scope.denied</c>, audited
/// as <c>authz.data-scope.denied</c>. Nothing of the rejected unit of work is committed.
/// </summary>
public sealed class DataScopeDeniedException : Exception
{
    public const string Code = "data_scope.denied";

    public DataScopeDeniedException(string entityType, Guid organizationId, Guid? unitId)
        : base("The record is outside your data access scope.")
    {
        EntityType = entityType;
        OrganizationId = organizationId;
        UnitId = unitId;
    }

    public DataScopeDeniedException()
        : this("unknown", Guid.Empty, null)
    {
    }

    public DataScopeDeniedException(string message)
        : base(message)
    {
        EntityType = "unknown";
    }

    public DataScopeDeniedException(string message, Exception innerException)
        : base(message, innerException)
    {
        EntityType = "unknown";
    }

    public string EntityType { get; }

    public Guid OrganizationId { get; }

    public Guid? UnitId { get; }
}

/// <summary>Records a denied data-scope write (implemented over the service's outbox by the messaging building block).</summary>
public interface IDataScopeDenialRecorder
{
    Task RecordAsync(DataScopeDeniedException denial, string method, string route, CancellationToken cancellationToken);
}
