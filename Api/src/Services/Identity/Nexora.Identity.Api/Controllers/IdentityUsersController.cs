using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web.Controllers;
using Nexora.Identity.Application.Administration;
using Nexora.Identity.Application.Authentication;
using Nexora.Identity.Application.LoginHistory;

namespace Nexora.Identity.Api.Controllers;

/// <summary>Optional body of a temporary-password request: a password typed by the administrator (checked against the policy).</summary>
public sealed record TemporaryPasswordRequest(string? Password);

/// <summary>The temporary password, returned once. The user must change it at the next login.</summary>
public sealed record TemporaryPasswordResponse(string TemporaryPassword, bool MustChangePassword);

/// <summary>
/// Administrator actions on credentials and sessions (IdentityAndAuthentication.md §1.9). Users that Identity has not
/// provisioned yet answer 409 <c>USER_NOT_PROVISIONED</c>. Request and response bodies are never logged.
/// </summary>
[Route("api/v1/identity/users/{userId:guid}")]
public sealed class IdentityUsersController(IdentityAdministrationService administration) : ApiControllerBase
{
    /// <summary>Sets a temporary password (generated unless one is typed), clears the lockout and revokes every session.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="request">Optional typed password; omit the body to generate one.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The temporary password, shown once (<c>Cache-Control: no-store</c>).</response>
    /// <response code="400"><c>PASSWORD_POLICY</c> for a typed password that breaks the policy.</response>
    /// <response code="409"><c>USER_NOT_PROVISIONED</c>.</response>
    [HttpPost("temporary-password")]
    [HasPermission(IdentityPermissions.ResetPassword)]
    [ProducesResponseType<ApiResponse<TemporaryPasswordResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetTemporaryPassword(
        Guid userId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] TemporaryPasswordRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await administration.SetTemporaryPasswordAsync(userId, request?.Password, cancellationToken);
        if (!result.Succeeded)
        {
            var errors = result.Violations.Select(v => new ApiError(v.Code, v.Message, "password"))
                .Prepend(new ApiError(AuthErrors.PasswordPolicy, AuthErrors.PasswordPolicyMessage, "password"))
                .ToList();
            return BadRequest(ApiResponse.Fail(StatusCodes.Status400BadRequest, AuthErrors.PasswordPolicyMessage, errors));
        }

        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse.Ok(new TemporaryPasswordResponse(result.Password!, MustChangePassword: true)));
    }

    /// <summary>Clears the lockout and the failed-login counter.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("unlock")]
    [HasPermission(IdentityPermissions.EditUser)]
    [ProducesResponseType<ApiResponse<IdentityUserStatusDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<IdentityUserStatusDto>>> Unlock(Guid userId, CancellationToken cancellationToken) =>
        OkResponse(await administration.UnlockAsync(userId, cancellationToken));

    /// <summary>Revokes every session (and refresh token) of the user.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("sessions/revoke")]
    [HasPermission(IdentityPermissions.RevokeSessions)]
    [ProducesResponseType<ApiResponse<IdentityUserStatusDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<IdentityUserStatusDto>>> RevokeSessions(Guid userId, CancellationToken cancellationToken) =>
        OkResponse(await administration.RevokeSessionsAsync(userId, cancellationToken));

    /// <summary>Provisioned, password set, must change, locked until, active sessions and last login.</summary>
    /// <param name="userId">User id.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("status")]
    [HasPermission(IdentityPermissions.ViewUser)]
    [ProducesResponseType<ApiResponse<IdentityUserStatusDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IdentityUserStatusDto>>> Status(Guid userId, CancellationToken cancellationToken) =>
        OkResponse(await administration.GetStatusAsync(userId, cancellationToken));
}

/// <summary>Login history (IdentityAndAuthentication.md §1.10).</summary>
public sealed class LoginHistoryController(LoginHistoryQueries queries) : ApiControllerBase
{
    /// <summary>Login history of the users assigned to the caller's active organisation (newest first).</summary>
    /// <param name="userId">Only this user.</param>
    /// <param name="username">Only this attempted username; needed to see attempts with an unknown username.</param>
    /// <param name="result">Only this result, e.g. <c>Locked</c>.</param>
    /// <param name="from">Start (UTC, default: 30 days before <paramref name="to"/>).</param>
    /// <param name="to">End (UTC, default: now). The range is at most 366 days.</param>
    /// <param name="pageNumber">Page number, starting at 1.</param>
    /// <param name="pageSize">Rows per page (1–100).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("api/v1/identity/login-history")]
    [HasPermission(IdentityPermissions.ViewLoginHistory)]
    [ProducesResponseType<ApiResponse<PagedResult<LoginAttemptDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<LoginAttemptDto>>>> Search(
        [FromQuery] Guid? userId,
        [FromQuery] string? username,
        [FromQuery] string? result,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await queries.SearchAsync(userId, username, result, from, to, pageNumber, pageSize, cancellationToken));

    /// <summary>
    /// The signed-in user's own login history of the last 90 days (any authenticated user): filter <c>result</c>, table
    /// search (<c>search</c>: IP address or browser) and order (<c>sortBy</c>, <c>sortDirection</c>; newest first by default).
    /// </summary>
    /// <param name="criteria">Filters and order (see <see cref="MyLoginHistoryCriteria"/>).</param>
    /// <param name="pageNumber">Page number, starting at 1.</param>
    /// <param name="pageSize">Rows per page (1–100).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("api/v1/me/login-history")]
    [ProducesResponseType<ApiResponse<PagedResult<LoginAttemptDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<LoginAttemptDto>>>> Mine(
        [FromQuery] MyLoginHistoryCriteria criteria,
        [FromQuery] int pageNumber = PagingLimits.MinPageNumber,
        [FromQuery] int pageSize = PagingLimits.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        OkResponse(await queries.MineAsync(criteria, pageNumber, pageSize, cancellationToken));

    /// <summary>
    /// Export of the own login history (own rows only, no extra permission: it is the caller's own data), with the same
    /// criteria as the list, up to <c>Export:MaxRows</c>. Audited.
    /// </summary>
    /// <param name="criteria">Filters and order (see <see cref="MyLoginHistoryCriteria"/>).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("api/v1/me/login-history/export")]
    [ProducesResponseType<ApiResponse<ExportResult<LoginAttemptDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<ExportResult<LoginAttemptDto>>>> ExportMine(
        [FromQuery] MyLoginHistoryCriteria criteria,
        CancellationToken cancellationToken = default) =>
        OkResponse(await queries.ExportMineAsync(criteria, cancellationToken));
}
