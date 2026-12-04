using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Domain.Authorization;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>Permission keys of the authorization module (RolePermissionManagement.md §1.3–§1.4, Phase1_Overview §4.4).</summary>
public static class AuthorizationPermissions
{
    public const string ViewRoles = "admin.role.view";
    public const string CreateRoles = "admin.role.create";
    public const string EditRoles = "admin.role.edit";
    public const string DeactivateRoles = "admin.role.deactivate";
    public const string AssignPermissions = "admin.role.assign-permissions";
    public const string AssignUserRoles = "admin.user.assign-roles";
    public const string ViewPermissions = "admin.permission.view";
    public const string ConfigureMenu = "admin.menu.configure";
    public const string ExportRoles = "admin.role.export";
}

/// <summary>
/// The complete permission catalogue of User Administration (registered in-process at startup, §1.1 step 3). The
/// Identity and Audit services declare the <c>admin.login-history.*</c>, <c>admin.session.*</c> and <c>audit.*</c> keys.
/// </summary>
public static class UserAdminPermissionCatalog
{
    public const string ServiceName = "nexora-useradmin";

    public static IReadOnlyList<PermissionDeclaration> All { get; } =
    [
        new(OrganizationPermissions.View, "View the organisation hierarchy, units and unit types."),
        new(OrganizationPermissions.Create, "Create organisation units."),
        new(OrganizationPermissions.Edit, "Edit organisation units."),
        new(OrganizationPermissions.Deactivate, "Deactivate and reactivate organisation units."),
        new(OrganizationPermissions.Configure, "Manage organisation unit types."),
        new(OrganizationPermissions.Export, "Export organisation lists (unit types) to CSV or PDF."),
        new(UserPermissions.View, "View users, their organisations, roles and login status."),
        new(UserPermissions.Export, "Export the user list to CSV or PDF."),
        new(UserPermissions.Create, "Create users."),
        new(UserPermissions.Edit, "Edit users and their organisation assignments; unlock accounts."),
        new(UserPermissions.Deactivate, "Deactivate and reactivate users."),
        new(AuthorizationPermissions.AssignUserRoles, "Grant and remove roles of users per organisation."),
        new(AuthorizationPermissions.ViewRoles, "View roles and their permissions."),
        new(AuthorizationPermissions.ExportRoles, "Export the role list to CSV or PDF."),
        new(AuthorizationPermissions.CreateRoles, "Create and copy roles."),
        new(AuthorizationPermissions.EditRoles, "Rename roles."),
        new(AuthorizationPermissions.DeactivateRoles, "Deactivate and reactivate roles."),
        new(AuthorizationPermissions.AssignPermissions, "Change the permissions of a role (permission matrix)."),
        new(AuthorizationPermissions.ViewPermissions, "View the permission catalogue."),
        new(AuthorizationPermissions.ConfigureMenu, "Configure the navigation menu and its permissions."),
        new(DataScopePermissions.View, "View the data scopes (unit, own and assigned records) of users."),
        new(DataScopePermissions.Edit, "Change the data scopes of users."),
        new(UserDirectoryPermissions.Resolve, "Resolve notification recipients and contact details (UserDirectory; service clients only, e.g. the Notification service)."),
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];
}

/// <summary>Persistence of the authorization module (module folder <c>Authorization</c>, D2 boundary).</summary>
public interface IAuthorizationRepository
{
    Task<IReadOnlyList<Permission>> ListPermissionsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Permission>> ListPermissionsByKeysAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    Task<PermissionCatalogRegistration?> GetRegistrationAsync(string serviceName, CancellationToken cancellationToken);

    void Add(Permission permission);

    void Add(PermissionCatalogRegistration registration);

    Task<Role?> GetRoleAsync(Guid id, CancellationToken cancellationToken);

    Task<Role?> GetRoleByCodeAsync(string code, CancellationToken cancellationToken);

    Task<IReadOnlyList<Role>> ListRolesAsync(CancellationToken cancellationToken);

    Task<bool> RoleNameExistsAsync(string name, Guid? exceptRoleId, CancellationToken cancellationToken);

    void Add(Role role);

    /// <summary>Marks the role row as changed when only its permission rows changed, so the row version is checked and bumped.</summary>
    void Touch(Role role);

    /// <summary>Role assignments of a user, optionally only in one organisation.</summary>
    Task<IReadOnlyList<UserRole>> ListUserRolesAsync(Guid userId, Guid? organizationId, CancellationToken cancellationToken);

    /// <summary>(user, organisation) pairs holding the role.</summary>
    Task<IReadOnlyList<UserRole>> ListRoleHoldersAsync(Guid roleId, CancellationToken cancellationToken);

    /// <summary>
    /// Active roles an active user holds in the organisation, while still assigned to it (ApprovalWorkflow.md §1.4;
    /// read from the database, never from the permission cache).
    /// </summary>
    Task<IReadOnlyList<Guid>> ListActiveRoleIdsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Display names of the given users that are assigned to the organisation (others are left out).</summary>
    Task<IReadOnlyList<(Guid UserId, string DisplayName)>> ListUserNamesAsync(IReadOnlyCollection<Guid> userIds, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Active users assigned to the organisation who hold the (active) role there, ordered by display name.</summary>
    Task<IReadOnlyList<(Guid UserId, string DisplayName)>> ListActiveRoleHoldersAsync(Guid roleId, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>Active users holding an active <c>grants_all</c> role in any organisation, other than <paramref name="exceptUserId"/>.</summary>
    Task<int> CountOtherSystemAdministratorsAsync(Guid? exceptUserId, CancellationToken cancellationToken);

    void Add(UserRole userRole);

    void Remove(UserRole userRole);

    Task<IReadOnlyList<MenuItem>> ListMenuItemsAsync(CancellationToken cancellationToken);

    Task<MenuItem?> GetMenuItemAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> MenuCodeExistsAsync(string code, CancellationToken cancellationToken);

    void Add(MenuItem item);

    /// <summary>Data-scope rows of a user in one organisation.</summary>
    Task<IReadOnlyList<UserDataScope>> ListDataScopesAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken);

    /// <summary>
    /// (user, organisation) pairs whose cached data scope depends on the unit tree of any of the given organisations:
    /// users with Unit scope rows there and users assigned to them (whole-organisation users cache every active unit).
    /// </summary>
    Task<IReadOnlyList<(Guid UserId, Guid OrganizationId)>> ListUnitTreeDependentsAsync(IReadOnlyCollection<Guid> organizationIds, CancellationToken cancellationToken);

    void Add(UserDataScope scope);

    void Remove(UserDataScope scope);

    /// <summary>Sets the row version the client last saw; saving fails with 409 when the row changed since.</summary>
    void ExpectVersion(object aggregate, uint rowVersion);
}

/// <summary>
/// Evicts a user's cached authorization data in an organisation: effective permissions
/// (<c>nexora:perm:{userId}:{organizationId}</c>, §1.5 step 3) and effective data scope
/// (<c>nexora:scope:{userId}:{organizationId}</c>, DataAccessScopes.md §1.2). Both depend on the same facts (user
/// status, assignments) and are evicted together. Called after the change is committed; failures are logged and bounded
/// by the cache TTL.
/// </summary>
public interface IPermissionCacheEvictor
{
    Task EvictAsync(IEnumerable<(Guid UserId, Guid OrganizationId)> entries, CancellationToken cancellationToken);
}

/// <summary>The frontend route registry (<c>App/src/app/routes.json</c>, embedded copy, S4-Q2).</summary>
public interface IRouteRegistry
{
    bool Contains(string route);
}

/// <summary>Rules shared by the authorization handlers.</summary>
public static class AuthorizationRules
{
    /// <summary>(user, organisation) pairs to evict for all holders of a role.</summary>
    public static IEnumerable<(Guid, Guid)> HolderEntries(IEnumerable<UserRole> holders) =>
        holders.Select(h => (h.UserId, h.OrganizationId)).Distinct();
}
