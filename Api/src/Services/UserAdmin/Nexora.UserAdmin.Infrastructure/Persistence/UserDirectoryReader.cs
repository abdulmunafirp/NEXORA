using Microsoft.EntityFrameworkCore;
using Nexora.UserAdmin.Application.Users;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>
/// Phase 3 C7 directory reads (E-C7-2). Same membership rule as <c>ListActiveRoleHoldersAsync</c> (approver checks): the
/// user is active and still assigned to the organisation, the role is active and assigned in that organisation. Public on
/// purpose: Wolverine's generated handler code constructs it directly (no service location).
/// </summary>
public sealed class UserDirectoryReader(UserAdminDbContext context) : IUserDirectoryReader
{
    public async Task<IReadOnlyList<Guid>> RoleHoldersAsync(Guid organizationId, Guid roleId, CancellationToken cancellationToken) =>
        await HoldersOf(context.Roles.Where(r => r.Id == roleId && r.Active).Select(r => r.Id), organizationId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> PermissionHoldersAsync(Guid organizationId, string permissionKey, CancellationToken cancellationToken)
    {
        var permissionIds = context.Permissions.Where(p => p.Key == permissionKey && p.Active).Select(p => p.Id);
        var roleIds = context.Roles.Where(r => r.Active && (r.GrantsAll || r.Permissions.Any(rp => permissionIds.Contains(rp.PermissionId)))).Select(r => r.Id);
        if (!await permissionIds.AnyAsync(cancellationToken))
        {
            return [];
        }

        return await HoldersOf(roleIds, organizationId).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DirectoryContactDto>> ContactsAsync(Guid? afterUserId, int take, CancellationToken cancellationToken)
    {
        var after = afterUserId ?? Guid.Empty;
        var users = await context.Users.AsNoTracking()
            .Where(u => u.Id.CompareTo(after) > 0)
            .OrderBy(u => u.Id)
            .Take(take)
            .Select(u => new { u.Id, u.Username, u.DisplayName, u.Email, u.Active })
            .ToListAsync(cancellationToken);
        var ids = users.Select(u => u.Id).ToList();
        var organizations = (await context.UserOrganizations.AsNoTracking().Where(o => ids.Contains(o.UserId)).Select(o => new { o.UserId, o.OrganizationId }).ToListAsync(cancellationToken))
            .ToLookup(o => o.UserId, o => o.OrganizationId);
        return users.Select(u => new DirectoryContactDto(u.Id, u.Username, u.DisplayName, u.Email, u.Active, organizations[u.Id].ToList())).ToList();
    }

    private IQueryable<Guid> HoldersOf(IQueryable<Guid> roleIds, Guid organizationId) =>
        (from userRole in context.UserRoles
         join user in context.Users on userRole.UserId equals user.Id
         where roleIds.Contains(userRole.RoleId) && userRole.OrganizationId == organizationId && user.Active
               && context.UserOrganizations.Any(o => o.UserId == user.Id && o.OrganizationId == organizationId)
         select user.Id).Distinct();
}
