namespace Nexora.Contracts.IntegrationEvents.Authorization;

/// <summary>One permission declared by a service (RolePermissionManagement.md §1.1).</summary>
/// <param name="Key">Permission key <c>{module}.{resource}.{action}</c>.</param>
/// <param name="Description">Human-readable description.</param>
public sealed record PermissionDeclaration(string Key, string Description);

/// <summary>
/// Published by every service after start with the complete list of permissions it enforces. User Administration
/// adds new keys, marks missing keys of that service inactive and ignores a catalogue whose hash is unchanged (S4-Q1).
/// </summary>
/// <param name="ServiceName">Owning service, e.g. <c>nexora-sample</c>.</param>
/// <param name="CatalogHash">SHA-256 (hex) of the sorted keys and descriptions.</param>
/// <param name="Permissions">The complete catalogue.</param>
public sealed record PermissionCatalogRegisteredV1(
    string ServiceName,
    string CatalogHash,
    IReadOnlyList<PermissionDeclaration> Permissions) : IntegrationEvent;

/// <summary>Published by User Administration when a role's permissions or status changed.</summary>
/// <param name="RoleId">Changed role.</param>
/// <param name="AffectedUserIds">Users holding the role (their cached permissions were evicted).</param>
public sealed record RolePermissionsChangedV1(Guid RoleId, IReadOnlyList<Guid> AffectedUserIds) : IntegrationEvent;

/// <summary>Published by User Administration when a user's roles in one organisation changed.</summary>
/// <param name="TargetUserId">User whose roles changed (the metadata <c>UserId</c> is the acting administrator).</param>
/// <param name="TargetOrganizationId">Organisation the roles apply to.</param>
public sealed record UserRolesChangedV1(Guid TargetUserId, Guid TargetOrganizationId) : IntegrationEvent;

/// <summary>Published by User Administration when a user's data scope in one organisation changed (DataAccessScopes.md §1.1).</summary>
/// <param name="TargetUserId">User whose data scope changed (the metadata <c>UserId</c> is the acting administrator).</param>
/// <param name="TargetOrganizationId">Organisation the scope applies to.</param>
public sealed record UserDataScopeChangedV1(Guid TargetUserId, Guid TargetOrganizationId) : IntegrationEvent;
