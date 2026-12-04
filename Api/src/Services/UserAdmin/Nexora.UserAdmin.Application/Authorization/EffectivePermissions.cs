using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>Node of the navigation tree.</summary>
public sealed record MenuNodeDto(
    Guid Id,
    Guid? ParentId,
    string Code,
    string Title,
    string? Icon,
    string? Route,
    string? PermissionKey,
    int SortOrder,
    bool Active,
    uint RowVersion,
    IReadOnlyList<MenuNodeDto> Children);

/// <summary>The signed-in user's effective permissions and visible menu in one organisation (<c>GET /api/v1/me/permissions</c>).</summary>
public sealed record MyPermissionsDto(Guid OrganizationId, IReadOnlyList<string> Permissions, IReadOnlyList<MenuNodeDto> Menu);

/// <summary>
/// Effective permissions (RolePermissionManagement.md §1.5): union of the active permissions of the user's active roles
/// in the organisation; every active permission for a <c>grants_all</c> role; empty (fail closed) when the user is
/// inactive or unknown, or the organisation is not an active assignment of the user.
/// </summary>
public sealed class EffectivePermissionsService(IAuthorizationRepository repository, IUserRepository users, IOrganizationLookup organizations)
{
    public async Task<IReadOnlyList<string>> GetAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(userId, cancellationToken);
        if (user is not { Active: true } || user.Organizations.All(o => o.OrganizationId != organizationId))
        {
            return [];
        }

        var organization = await organizations.FindByIdAsync(organizationId, cancellationToken);
        if (organization is not { Active: true })
        {
            return [];
        }

        var roles = new List<Role>();
        foreach (var assignment in await repository.ListUserRolesAsync(userId, organizationId, cancellationToken))
        {
            if (await repository.GetRoleAsync(assignment.RoleId, cancellationToken) is { Active: true } role)
            {
                roles.Add(role);
            }
        }

        return await KeysAsync(roles, cancellationToken);
    }

    private async Task<IReadOnlyList<string>> KeysAsync(List<Role> roles, CancellationToken cancellationToken)
    {
        if (roles.Count == 0)
        {
            return [];
        }

        var active = (await repository.ListPermissionsAsync(cancellationToken)).Where(p => p.Active).ToList();
        var granted = roles.Any(r => r.GrantsAll)
            ? active
            : active.Where(p => roles.Any(r => r.Permissions.Any(rp => rp.PermissionId == p.Id)));
        return granted.Select(p => p.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
    }
}

/// <summary>Own effective permissions and menu for an organisation (default: the token's organisation).</summary>
public sealed record GetMyPermissions(Guid? OrganizationId);

public static class GetMyPermissionsHandler
{
    public static async Task<MyPermissionsDto> Handle(
        GetMyPermissions query,
        EffectivePermissionsService permissions,
        IAuthorizationRepository repository,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(currentUser.UserId, out var userId) || (query.OrganizationId ?? currentUser.OrganizationId) is not { } organizationId)
        {
            throw new ForbiddenAccessException("The access token has no user or organisation.");
        }

        var keys = await permissions.GetAsync(userId, organizationId, cancellationToken);
        var granted = keys.ToHashSet(StringComparer.Ordinal);
        var items = (await repository.ListMenuItemsAsync(cancellationToken)).Where(i => i.Active).ToList();
        return new MyPermissionsDto(organizationId, keys, MenuTree.Visible(items, granted));
    }
}

/// <summary>Builds menu trees.</summary>
public static class MenuTree
{
    /// <summary>All items as a tree (configuration view).</summary>
    public static IReadOnlyList<MenuNodeDto> All(IReadOnlyList<MenuItem> items) => Build(items, null, _ => true);

    /// <summary>
    /// Items the user may see: active, permission granted (or none required); a node without a route is shown only when
    /// it has a visible child (§1.2).
    /// </summary>
    public static IReadOnlyList<MenuNodeDto> Visible(IReadOnlyList<MenuItem> items, IReadOnlySet<string> granted) =>
        Prune(Build(items, null, i => i.Active && (i.PermissionKey is null || granted.Contains(i.PermissionKey))));

    private static List<MenuNodeDto> Build(IReadOnlyList<MenuItem> items, Guid? parentId, Func<MenuItem, bool> include) =>
        items.Where(i => i.ParentId == parentId && include(i))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Title, StringComparer.Ordinal)
            .Select(i => new MenuNodeDto(i.Id, i.ParentId, i.Code, i.Title, i.Icon, i.Route, i.PermissionKey, i.SortOrder, i.Active, i.RowVersion, Build(items, i.Id, include)))
            .ToList();

    private static List<MenuNodeDto> Prune(IEnumerable<MenuNodeDto> nodes) =>
        nodes.Select(n => n with { Children = Prune(n.Children) })
            .Where(n => n.Route is not null || n.Children.Count > 0)
            .ToList();
}
