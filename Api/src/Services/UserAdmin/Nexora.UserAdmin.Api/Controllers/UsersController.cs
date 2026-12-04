using Microsoft.AspNetCore.Mvc;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.UserAdmin.Application.Users;
using Wolverine;

namespace Nexora.UserAdmin.Api.Controllers;

/// <summary>Body of a user edit. The username cannot change (Q8). <c>RowVersion</c> is the value from the last read.</summary>
public sealed record UpdateUserRequest(string Email, string FirstName, string LastName, string? Phone, Guid DefaultOrganizationId, uint RowVersion);

/// <summary>Body of an assignment replacement: the complete set and the default.</summary>
public sealed record ReplaceUserOrganizationsRequest(IReadOnlyList<Guid> OrganizationIds, Guid DefaultOrganizationId, uint RowVersion);

/// <summary>Body of a deactivation (reason 10–500 characters).</summary>
public sealed record DeactivateUserRequest(string Reason, uint RowVersion);

/// <summary>
/// Users (UserManagement.md §1.1–§1.3). User Administration owns the business profile only; passwords, lockout and
/// sessions live in the Identity Service (<c>/api/v1/identity/users/*</c>). Users are deactivated, never deleted.
/// </summary>
[Route("api/v1/users")]
public sealed class UsersController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>
    /// Searches users: table search (<c>search</c>), column searches (<c>username</c>, <c>displayName</c>, <c>email</c>),
    /// filters (<c>active</c>, <c>identityStatus</c>, <c>organizationId</c>) and order (<c>sortBy</c>, <c>sortDirection</c>).
    /// </summary>
    /// <param name="criteria">Filters and order (see <see cref="UserListCriteria"/>).</param>
    /// <param name="pageNumber">Page number, starting at 1.</param>
    /// <param name="pageSize">Users per page (1–100).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet]
    [HasPermission(UserPermissions.View)]
    [ProducesResponseType<ApiResponse<PagedResult<UserListItemDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<UserListItemDto>>>> Search(
        [FromQuery] UserListCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<PagedResult<UserListItemDto>>(new SearchUsers(criteria, pageNumber, pageSize), cancellationToken));

    /// <summary>All users matching the same filters and order as the list, up to <c>Export:MaxRows</c>. Audited.</summary>
    /// <param name="criteria">Filters and order (see <see cref="UserListCriteria"/>).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("export")]
    [HasPermission(UserPermissions.Export)]
    [ProducesResponseType<ApiResponse<ExportResult<UserListItemDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<ExportResult<UserListItemDto>>>> Export(
        [FromQuery] UserListCriteria criteria,
        CancellationToken cancellationToken = default) =>
        OkResponse(await bus.InvokeAsync<ExportResult<UserListItemDto>>(new ExportUsers(criteria), cancellationToken));

    /// <summary>A user's profile picture as an image (404 when none).</summary>
    /// <param name="id">User id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("{id:guid}/avatar")]
    [HasPermission(UserPermissions.View)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAvatar(Guid id, CancellationToken cancellationToken) =>
        AvatarImageResult.From(Response, await bus.InvokeAsync<AvatarImageDto>(new GetUserAvatar(id), cancellationToken));

    /// <summary>One user with assignments, identity status and audit fields.</summary>
    /// <param name="id">User id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="404">Unknown user.</response>
    [HttpGet("{id:guid}")]
    [HasPermission(UserPermissions.View)]
    [ProducesResponseType<ApiResponse<UserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<UserDto>>> Get(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UserDto>(new GetUser(id), cancellationToken));

    /// <summary>Creates a user. Identity provisions the credential record; a temporary password is set afterwards.</summary>
    /// <remarks>
    /// Sample request:
    ///
    ///     POST /api/v1/users
    ///     { "username": "j.doe", "email": "j.doe@example.com", "firstName": "Jane", "lastName": "Doe",
    ///       "organizationIds": ["…company id…"], "defaultOrganizationId": "…company id…" }
    /// </remarks>
    /// <param name="command">User to create.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="201">Created; <c>identityStatus</c> is <c>Pending</c> until Identity confirms.</response>
    /// <response code="400">Invalid username, email or organisation assignment.</response>
    /// <response code="409">Username or email already used (any case).</response>
    [HttpPost]
    [HasPermission(UserPermissions.Create)]
    [ProducesResponseType<ApiResponse<UserDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<UserDto>>> Create([FromBody] CreateUser command, CancellationToken cancellationToken)
    {
        var user = await bus.InvokeAsync<UserDto>(command, cancellationToken);
        return CreatedResponse($"/api/v1/users/{user.Id}", user);
    }

    /// <summary>Edits email, names, phone and the default organisation.</summary>
    /// <param name="id">User id.</param>
    /// <param name="request">New values and the row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="409">Email used by another user, or the user changed since it was read.</response>
    [HttpPut("{id:guid}")]
    [HasPermission(UserPermissions.Edit)]
    [ProducesResponseType<ApiResponse<UserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<UserDto>>> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UserDto>(
            new UpdateUser(id, request.Email, request.FirstName, request.LastName, request.Phone, request.DefaultOrganizationId, request.RowVersion),
            cancellationToken));

    /// <summary>The organisation assignments of a user.</summary>
    /// <param name="id">User id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("{id:guid}/organizations")]
    [HasPermission(UserPermissions.View)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<UserOrganizationDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<UserOrganizationDto>>>> Organizations(Guid id, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<IReadOnlyList<UserOrganizationDto>>(new GetUserOrganizations(id), cancellationToken));

    /// <summary>Replaces the organisation assignments (active financial entities only) and the default.</summary>
    /// <param name="id">User id.</param>
    /// <param name="request">Complete set, default and the row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPut("{id:guid}/organizations")]
    [HasPermission(UserPermissions.Edit)]
    [ProducesResponseType<ApiResponse<UserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<UserDto>>> ReplaceOrganizations(Guid id, [FromBody] ReplaceUserOrganizationsRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UserDto>(new ReplaceUserOrganizations(id, request.OrganizationIds ?? [], request.DefaultOrganizationId, request.RowVersion), cancellationToken));

    /// <summary>Deactivates a user; Identity revokes every session and refuses further logins.</summary>
    /// <param name="id">User id.</param>
    /// <param name="request">Reason and the row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="409">Own account, already inactive, or changed since it was read.</response>
    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(UserPermissions.Deactivate)]
    [ProducesResponseType<ApiResponse<UserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<UserDto>>> Deactivate(Guid id, [FromBody] DeactivateUserRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UserDto>(new DeactivateUser(id, request.Reason ?? string.Empty, request.RowVersion), cancellationToken));

    /// <summary>Reactivates a user (assignments are kept).</summary>
    /// <param name="id">User id.</param>
    /// <param name="request">Row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(UserPermissions.Deactivate)]
    [ProducesResponseType<ApiResponse<UserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<UserDto>>> Reactivate(Guid id, [FromBody] RowVersionRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<UserDto>(new ReactivateUser(id, request.RowVersion), cancellationToken));
}

/// <summary>Body of a self-service profile update.</summary>
public sealed record UpdateMyProfileRequest(string FirstName, string LastName, string? Phone, uint RowVersion);

/// <summary>
/// The signed-in user's own profile (UserManagement.md §1.1 step 5). Any authenticated user; no permission needed
/// (Phase1_Overview §4.2). Own login history is served by the Identity Service at <c>/api/v1/me/login-history</c>.
/// </summary>
[Route("api/v1/me")]
public sealed class MeController(IMessageBus bus) : ApiControllerBase
{
    /// <summary>Own profile, assigned organisations and the organisation of the current session.</summary>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet]
    [ProducesResponseType<ApiResponse<MyProfileDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<MyProfileDto>>> Get(CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MyProfileDto>(new GetMyProfile(), cancellationToken));

    /// <summary>Updates own names and phone (email, username and assignments are administrator-only).</summary>
    /// <param name="request">New values and the row version from the last read.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPut]
    [ProducesResponseType<ApiResponse<MyProfileDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<MyProfileDto>>> Update([FromBody] UpdateMyProfileRequest request, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<MyProfileDto>(new UpdateMyProfile(request.FirstName, request.LastName, request.Phone, request.RowVersion), cancellationToken));

    /// <summary>Own profile picture as an image (404 when none).</summary>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("avatar")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAvatar(CancellationToken cancellationToken) =>
        AvatarImageResult.From(Response, await bus.InvokeAsync<AvatarImageDto>(new GetMyAvatar(), cancellationToken));

    /// <summary>
    /// Sets the own profile picture: a PNG, JPEG or WebP image (checked by its file signature), base64-encoded, at most
    /// <c>Profile:MaxAvatarBytes</c>. Audited without the image data.
    /// </summary>
    /// <param name="command">Content type and base64 data.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPut("avatar")]
    [ProducesResponseType<ApiResponse<AvatarInfoDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AvatarInfoDto>>> SetAvatar([FromBody] SetMyAvatar command, CancellationToken cancellationToken) =>
        OkResponse(await bus.InvokeAsync<AvatarInfoDto>(command, cancellationToken));

    /// <summary>Removes the own profile picture. Audited.</summary>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpDelete("avatar")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<object>>> RemoveAvatar(CancellationToken cancellationToken)
    {
        await bus.InvokeAsync(new RemoveMyAvatar(), cancellationToken);
        return OkResponse<object>(new { removed = true });
    }
}

/// <summary>Writes a profile picture as an image response that is never sniffed or shared by caches.</summary>
internal static class AvatarImageResult
{
    public static FileContentResult From(HttpResponse response, AvatarImageDto image)
    {
        response.Headers.CacheControl = "private, no-cache";
        response.Headers.XContentTypeOptions = "nosniff";
        return new FileContentResult(image.Content, image.ContentType) { LastModified = image.UpdatedAt };
    }
}
