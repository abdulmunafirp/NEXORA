using Microsoft.EntityFrameworkCore;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>Persistence of the authorization module.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AuthorizationRepository(UserAdminDbContext context) : IAuthorizationRepository
{
    public async Task<IReadOnlyList<Permission>> ListPermissionsAsync(CancellationToken cancellationToken) =>
        await context.Permissions.ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Permission>> ListPermissionsByKeysAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken) =>
        await context.Permissions.Where(p => keys.Contains(p.Key)).ToListAsync(cancellationToken);

    public Task<PermissionCatalogRegistration?> GetRegistrationAsync(string serviceName, CancellationToken cancellationToken) =>
        context.PermissionCatalogRegistrations.FirstOrDefaultAsync(r => r.ServiceName == serviceName, cancellationToken);

    public void Add(Permission permission) => context.Permissions.Add(permission);

    public void Add(PermissionCatalogRegistration registration) => context.PermissionCatalogRegistrations.Add(registration);

    public Task<Role?> GetRoleAsync(Guid id, CancellationToken cancellationToken) =>
        context.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<Role?> GetRoleByCodeAsync(string code, CancellationToken cancellationToken) =>
        context.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Code.ToLower() == code.ToLowerInvariant(), cancellationToken);

    public async Task<IReadOnlyList<Role>> ListRolesAsync(CancellationToken cancellationToken) =>
        await context.Roles.Include(r => r.Permissions).ToListAsync(cancellationToken);

    public Task<bool> RoleNameExistsAsync(string name, Guid? exceptRoleId, CancellationToken cancellationToken) =>
        context.Roles.AnyAsync(r => r.Name.ToLower() == name.ToLower() && (exceptRoleId == null || r.Id != exceptRoleId), cancellationToken);

    public void Add(Role role) => context.Roles.Add(role);

    public void Touch(Role role) => context.Entry(role).Property(nameof(Role.Name)).IsModified = true;

    public async Task<IReadOnlyList<UserRole>> ListUserRolesAsync(Guid userId, Guid? organizationId, CancellationToken cancellationToken) =>
        await context.UserRoles.Where(r => r.UserId == userId && (organizationId == null || r.OrganizationId == organizationId)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<UserRole>> ListRoleHoldersAsync(Guid roleId, CancellationToken cancellationToken) =>
        await context.UserRoles.Where(r => r.RoleId == roleId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListActiveRoleIdsAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken) =>
        await (from userRole in context.UserRoles
               join role in context.Roles on userRole.RoleId equals role.Id
               join user in context.Users on userRole.UserId equals user.Id
               where userRole.UserId == userId && userRole.OrganizationId == organizationId && role.Active && user.Active
                     && context.UserOrganizations.Any(o => o.UserId == userId && o.OrganizationId == organizationId)
               select role.Id).Distinct().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<(Guid UserId, string DisplayName)>> ListUserNamesAsync(IReadOnlyCollection<Guid> userIds, Guid organizationId, CancellationToken cancellationToken)
    {
        var users = await context.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id) && context.UserOrganizations.Any(o => o.UserId == u.Id && o.OrganizationId == organizationId))
            .Select(u => new { u.Id, u.DisplayName }).ToListAsync(cancellationToken);
        return users.Select(u => (u.Id, u.DisplayName)).ToList();
    }

    public async Task<IReadOnlyList<(Guid UserId, string DisplayName)>> ListActiveRoleHoldersAsync(Guid roleId, Guid organizationId, CancellationToken cancellationToken)
    {
        var holders = await (from userRole in context.UserRoles
                             join role in context.Roles on userRole.RoleId equals role.Id
                             join user in context.Users on userRole.UserId equals user.Id
                             where userRole.RoleId == roleId && userRole.OrganizationId == organizationId && role.Active && user.Active
                                   && context.UserOrganizations.Any(o => o.UserId == user.Id && o.OrganizationId == organizationId)
                             orderby user.DisplayName
                             select new { user.Id, user.DisplayName }).Distinct().ToListAsync(cancellationToken);
        return holders.Select(h => (h.Id, h.DisplayName)).ToList();
    }

    public Task<int> CountOtherSystemAdministratorsAsync(Guid? exceptUserId, CancellationToken cancellationToken) =>
        (from userRole in context.UserRoles
         join role in context.Roles on userRole.RoleId equals role.Id
         join user in context.Users on userRole.UserId equals user.Id
         where role.GrantsAll && role.Active && user.Active
               && (exceptUserId == null || user.Id != exceptUserId)
         select user.Id).Distinct().CountAsync(cancellationToken);

    public void Add(UserRole userRole) => context.UserRoles.Add(userRole);

    public void Remove(UserRole userRole) => context.UserRoles.Remove(userRole);

    public async Task<IReadOnlyList<MenuItem>> ListMenuItemsAsync(CancellationToken cancellationToken) =>
        await context.MenuItems.ToListAsync(cancellationToken);

    public Task<MenuItem?> GetMenuItemAsync(Guid id, CancellationToken cancellationToken) =>
        context.MenuItems.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);

    public Task<bool> MenuCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        context.MenuItems.AnyAsync(m => m.Code.ToLower() == code.ToLowerInvariant(), cancellationToken);

    public void Add(MenuItem item) => context.MenuItems.Add(item);

    public async Task<IReadOnlyList<UserDataScope>> ListDataScopesAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken) =>
        await context.UserDataScopes.Where(s => s.UserId == userId && s.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<(Guid UserId, Guid OrganizationId)>> ListUnitTreeDependentsAsync(IReadOnlyCollection<Guid> organizationIds, CancellationToken cancellationToken)
    {
        var scoped = await context.UserDataScopes
            .Where(s => s.ScopeType == DataScopeTypes.Unit && organizationIds.Contains(s.OrganizationId))
            .Select(s => new { s.UserId, s.OrganizationId })
            .Distinct()
            .ToListAsync(cancellationToken);
        var assigned = await context.UserOrganizations
            .Where(a => organizationIds.Contains(a.OrganizationId))
            .Select(a => new { a.UserId, a.OrganizationId })
            .Distinct()
            .ToListAsync(cancellationToken);
        return scoped.Concat(assigned).Distinct().Select(p => (p.UserId, p.OrganizationId)).ToList();
    }

    public void Add(UserDataScope scope) => context.UserDataScopes.Add(scope);

    public void Remove(UserDataScope scope) => context.UserDataScopes.Remove(scope);

    public void ExpectVersion(object aggregate, uint rowVersion) =>
        context.Entry(aggregate).Property("RowVersion").OriginalValue = rowVersion;
}
