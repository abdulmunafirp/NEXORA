using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Application.Users;
using Wolverine;

namespace Nexora.UserAdmin.Api.Controllers;

public sealed record UpdateRoleRequest(string Name, string? Description, uint RowVersion);

public sealed record CopyRoleRequest(string Code, string Name);

public sealed record RolePermissionsRequest(IReadOnlyList<string> PermissionKeys, uint RowVersion);

public sealed record UserRolesRequest(Guid OrganizationId, IReadOnlyList<Guid> RoleIds);

public sealed record UpdateMenuItemRequest(Guid? ParentId, string Title, string? Icon, string? Route, string? PermissionKey, int SortOrder, uint RowVersion);

/// <summary>Roles and the permission matrix (RolePermissionManagement.md §1.3). System roles are protected (409).</summary>
[Route("api/v1/roles")]
public sealed class RolesController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>All roles with permission and holder counts.</summary>
    [HttpGet]
    [HasPermission(AuthorizationPermissions.ViewRoles)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<RoleSummaryDto>>>> List(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<RoleSummaryDto>>(new ListRoles(), cancellationToken));

    /// <summary>All roles for an export (CSV/PDF built by the client), up to <c>Export:MaxRows</c>. Audited.</summary>
    [HttpGet("export")]
    [HasPermission(AuthorizationPermissions.ExportRoles)]
    public async Task<ActionResult<ApiResponse<ExportResult<RoleSummaryDto>>>> Export(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<ExportResult<RoleSummaryDto>>(new ExportRoles(), cancellationToken));

    /// <summary>One role with its permission keys.</summary>
    [HttpGet("{id:guid}")]
    [HasPermission(AuthorizationPermissions.ViewRoles)]
    public async Task<ActionResult<ApiResponse<RoleDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RoleDto>(new GetRole(id), cancellationToken));

    /// <summary>Creates a role (code unique ignoring case, stored as typed, immutable).</summary>
    [HttpPost]
    [HasPermission(AuthorizationPermissions.CreateRoles)]
    public async Task<ActionResult<ApiResponse<RoleDto>>> Create([FromBody] CreateRole command, CancellationToken cancellationToken)
    {
        var role = await bus.InvokeAsync<RoleDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/roles/{role.Id}", role);
    }

    /// <summary>Renames a role.</summary>
    [HttpPut("{id:guid}")]
    [HasPermission(AuthorizationPermissions.EditRoles)]
    public async Task<ActionResult<ApiResponse<RoleDto>>> Update(Guid id, [FromBody] UpdateRoleRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RoleDto>(new UpdateRole(id, request.Name, request.Description, request.RowVersion), cancellationToken));

    /// <summary>Creates a new role with the permissions of this one.</summary>
    [HttpPost("{id:guid}/copy")]
    [HasPermission(AuthorizationPermissions.CreateRoles)]
    public async Task<ActionResult<ApiResponse<RoleDto>>> Copy(Guid id, [FromBody] CopyRoleRequest request, CancellationToken cancellationToken)
    {
        var role = await bus.InvokeAsync<RoleDto>(new CopyRole(id, request.Code, request.Name), cancellationToken);
        return CreatedResponse($"/api/v1/roles/{role.Id}", role);
    }

    /// <summary>Deactivates a role (it grants nothing but keeps its permissions).</summary>
    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(AuthorizationPermissions.DeactivateRoles)]
    public async Task<ActionResult<ApiResponse<RoleDto>>> Deactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RoleDto>(new SetRoleStatus(id, false, request.RowVersion), cancellationToken));

    /// <summary>Reactivates a role.</summary>
    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(AuthorizationPermissions.DeactivateRoles)]
    public async Task<ActionResult<ApiResponse<RoleDto>>> Reactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RoleDto>(new SetRoleStatus(id, true, request.RowVersion), cancellationToken));

    /// <summary>Replaces the role's permission set (only active permissions can be added).</summary>
    [HttpPut("{id:guid}/permissions")]
    [HasPermission(AuthorizationPermissions.AssignPermissions)]
    public async Task<ActionResult<ApiResponse<RoleDto>>> ReplacePermissions(Guid id, [FromBody] RolePermissionsRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<RoleDto>(new ReplaceRolePermissions(id, request.PermissionKeys ?? [], request.RowVersion), cancellationToken));
}

/// <summary>The permission catalogue registered by the services (§1.1).</summary>
[Route("api/v1/permissions")]
public sealed class PermissionsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Every permission (active and inactive) with its owner and the menu path it controls.</summary>
    [HttpGet]
    [HasPermission(AuthorizationPermissions.ViewPermissions)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PermissionDto>>>> List(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<PermissionDto>>(new ListPermissions(), cancellationToken));
}

/// <summary>Navigation menu configuration (§1.2). Every change is audited; routes must exist in the frontend registry.</summary>
[Route("api/v1/menu-items")]
public sealed class MenuItemsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>The whole menu tree, including inactive items.</summary>
    [HttpGet]
    [HasPermission(AuthorizationPermissions.ConfigureMenu)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MenuNodeDto>>>> List(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MenuNodeDto>>(new ListMenuItems(), cancellationToken));

    /// <summary>Adds a menu item; answers the updated tree.</summary>
    [HttpPost]
    [HasPermission(AuthorizationPermissions.ConfigureMenu)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MenuNodeDto>>>> Create([FromBody] CreateMenuItem command, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MenuNodeDto>>(command, cancellationToken));

    /// <summary>Renames, re-parents, reorders an item or changes its route or permission.</summary>
    [HttpPut("{id:guid}")]
    [HasPermission(AuthorizationPermissions.ConfigureMenu)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MenuNodeDto>>>> Update(Guid id, [FromBody] UpdateMenuItemRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MenuNodeDto>>(
            new UpdateMenuItem(id, request.ParentId, request.Title, request.Icon, request.Route, request.PermissionKey, request.SortOrder, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(AuthorizationPermissions.ConfigureMenu)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MenuNodeDto>>>> Deactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MenuNodeDto>>(new SetMenuItemStatus(id, false, request.RowVersion), cancellationToken));

    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(AuthorizationPermissions.ConfigureMenu)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MenuNodeDto>>>> Reactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<MenuNodeDto>>(new SetMenuItemStatus(id, true, request.RowVersion), cancellationToken));
}

/// <summary>Roles of a user per organisation (§1.4).</summary>
[Route("api/v1/users/{userId:guid}/roles")]
public sealed class UserRolesController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>The user's roles, in one organisation or in all of them.</summary>
    [HttpGet]
    [HasPermission(UserPermissions.View)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<UserRoleDto>>>> Get(Guid userId, [FromQuery] Guid? organizationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<UserRoleDto>>(new GetUserRoles(userId, organizationId), cancellationToken));

    /// <summary>Replaces the user's roles in one organisation (one of the user's assignments; not your own roles).</summary>
    [HttpPut]
    [HasPermission(AuthorizationPermissions.AssignUserRoles)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<UserRoleDto>>>> Replace(Guid userId, [FromBody] UserRolesRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<UserRoleDto>>(new ReplaceUserRoles(userId, request.OrganizationId, request.RoleIds ?? []), cancellationToken));
}

/// <summary>Body of <c>PUT /api/v1/users/{id}/data-scopes?organizationId=</c>: the complete set of scope rows (empty = whole organisation).</summary>
public sealed record UserDataScopesRequest(IReadOnlyList<DataScopeEntryRequest> Scopes);

/// <summary>Data scopes of a user per organisation (DataAccessScopes.md §1.1).</summary>
[Route("api/v1/users/{userId:guid}/data-scopes")]
public sealed class UserDataScopesController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>The user's scope rows in one assigned organisation and the effective access they give.</summary>
    [HttpGet]
    [HasPermission(DataScopePermissions.View)]
    public async Task<ActionResult<ApiResponse<UserDataScopesDto>>> Get(Guid userId, [FromQuery] Guid organizationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UserDataScopesDto>(new GetUserDataScopes(userId, organizationId), cancellationToken));

    /// <summary>Replaces the user's scope rows in one assigned organisation (not your own).</summary>
    [HttpPut]
    [HasPermission(DataScopePermissions.Edit)]
    public async Task<ActionResult<ApiResponse<UserDataScopesDto>>> Replace(Guid userId, [FromQuery] Guid organizationId, [FromBody] UserDataScopesRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UserDataScopesDto>(new ReplaceUserDataScopes(userId, organizationId, request.Scopes ?? []), cancellationToken));
}

/// <summary>The signed-in user's effective permissions and visible menu (§1.5 step 4). Any authenticated user.</summary>
[Route("api/v1/me/permissions")]
public sealed class MyPermissionsController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Effective permission keys and the filtered menu for an organisation (default: the token's organisation).</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<MyPermissionsDto>>> Get([FromQuery] Guid? organizationId, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MyPermissionsDto>(new GetMyPermissions(organizationId), cancellationToken));
}
