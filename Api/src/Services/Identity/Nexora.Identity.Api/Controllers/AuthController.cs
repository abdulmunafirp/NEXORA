using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web;
using Nexora.Identity.Application.Authentication;

namespace Nexora.Identity.Api.Controllers;

/// <summary>Login request (§1.4). <c>RememberMe</c> is optional: a longer session (§1.5). Never logged.</summary>
public sealed record LoginRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Username,
    [Required, StringLength(256, MinimumLength = 1)] string Password,
    bool RememberMe = false);

/// <summary>Change-password request (§1.8). <c>Username</c> and <c>RememberMe</c> are only read in the forced (unauthenticated) flow.</summary>
public sealed record ChangePasswordRequest(
    [StringLength(100)] string? Username,
    [Required, StringLength(256, MinimumLength = 1)] string CurrentPassword,
    [Required, StringLength(256, MinimumLength = 1)] string NewPassword,
    [Required, StringLength(256, MinimumLength = 1)] string ConfirmPassword,
    bool RememberMe = false);

/// <summary>Phase 3 C8: forgot-password request (username or email). Never logged.</summary>
public sealed record ForgotPasswordRequest([StringLength(320)] string? UsernameOrEmail);

/// <summary>Phase 3 C8: reset with the emailed token. Never logged.</summary>
public sealed record ResetPasswordRequest(
    [Required, StringLength(200, MinimumLength = 1)] string Token,
    [Required, StringLength(256, MinimumLength = 1)] string NewPassword,
    [Required, StringLength(256, MinimumLength = 1)] string ConfirmPassword);
/// <summary>Organisation-switch request (§1.12).</summary>
public sealed record SwitchOrganizationRequest([Required] Guid OrganizationId);

/// <summary>Access token in the response body. The refresh token is only ever sent in the HttpOnly cookie.</summary>
public sealed record TokenResponse(string AccessToken, string TokenType, int ExpiresIn);

/// <summary>
/// Forms login and token lifecycle (IdentityAndAuthentication.md §1.4–§1.8). Anonymous at the gateway; this
/// controller enforces the bearer token for the voluntary password change and the CSRF rules for cookie-based calls.
/// Request bodies are never logged.
/// </summary>
[ApiController]
[Route("api/auth")]
[AllowAnonymous]
[Produces("application/json")]
public sealed class AuthController(AuthenticationService authentication, IOptions<CorsSettings> cors, TimeProvider timeProvider) : ControllerBase
{
    public const string RefreshCookieName = "__Secure-nexora_rt";
    public const string RefreshCookiePath = "/api/auth";
    public const string CsrfHeaderName = "X-NEXORA-CSRF";

    [HttpPost("login")]
    [ProducesResponseType<ApiResponse<TokenResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken) =>
        ToResponse(await authentication.LoginAsync(request.Username, request.Password, request.RememberMe, cancellationToken));

    [HttpPost("refresh")]
    [ProducesResponseType<ApiResponse<TokenResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        if (!IsCsrfSafe())
        {
            return await RejectCsrfAsync("refresh", cancellationToken);
        }

        return ToResponse(await authentication.RefreshAsync(Request.Cookies[RefreshCookieName], cancellationToken));
    }

    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (!IsCsrfSafe())
        {
            return await RejectCsrfAsync("logout", cancellationToken);
        }

        return ToResponse(await authentication.LogoutAsync(Request.Cookies[RefreshCookieName], cancellationToken));
    }

    /// <summary>
    /// Phase 3 C8 forgot password (PasswordSelfServiceReset.md §1.2): always 202 with the same message, never faster than
    /// the configured minimum; a reset email only for an active, unlocked user with a password (rate limited).
    /// </summary>
    [HttpPost("password/forgot")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        await authentication.RequestPasswordResetAsync(request.UsernameOrEmail, cancellationToken);
        return StatusCode(StatusCodes.Status202Accepted, ApiResponse.Ok<object?>(null, StatusCodes.Status202Accepted, PasswordResetMessages.RequestedMessage));
    }

    /// <summary>Phase 3 C8 reset password (§1.3): 200, or 400 <c>password_reset.invalid_token</c> / <c>PASSWORD_POLICY</c>. No sign-in.</summary>
    [HttpPost("password/reset")]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var outcome = await authentication.ResetPasswordAsync(request.Token, request.NewPassword, request.ConfirmPassword, cancellationToken);
        return outcome.Succeeded ? Ok(ApiResponse.Ok<object?>(null, StatusCodes.Status200OK, outcome.Message ?? PasswordResetMessages.ResetDoneMessage)) : ToResponse(outcome);
    }
    [HttpPost("change-password")]
    [ProducesResponseType<ApiResponse<TokenResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        AuthenticatedCaller? caller = null;
        if (!string.IsNullOrEmpty(Request.Headers.Authorization))
        {
            // Voluntary change: the user comes from the token, never from the body. A bad token is a 401.
            if (!TryGetCaller(out var authenticated))
            {
                return Challenge();
            }

            caller = authenticated;
        }
        else if (string.IsNullOrWhiteSpace(request.Username))
        {
            return BadRequest(ApiResponse.Fail(400, "One or more validation errors occurred.", [new ApiError("invalid_request", "The username is required.", "username")]));
        }

        var input = new ChangePasswordInput(request.Username, request.CurrentPassword, request.NewPassword, request.ConfirmPassword, request.RememberMe);
        return ToResponse(await authentication.ChangePasswordAsync(input, caller, cancellationToken));
    }

    /// <summary>
    /// Switches the active organisation of the current session (§1.12): bearer token, refresh cookie and CSRF header.
    /// Returns a new access token with the new <c>org</c> and rotates the refresh cookie.
    /// </summary>
    /// <param name="request">The organisation to activate (one of the user's assignments).</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="403"><c>CSRF_REJECTED</c>, or <c>ORGANIZATION_NOT_ASSIGNED</c>.</response>
    [HttpPost("switch-organization")]
    [ProducesResponseType<ApiResponse<TokenResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiResponse<object>>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SwitchOrganization([FromBody] SwitchOrganizationRequest request, CancellationToken cancellationToken)
    {
        if (!IsCsrfSafe())
        {
            return await RejectCsrfAsync("switch-organization", cancellationToken);
        }

        if (!TryGetCaller(out var caller))
        {
            return Challenge();
        }

        return ToResponse(await authentication.SwitchOrganizationAsync(caller, Request.Cookies[RefreshCookieName], request.OrganizationId, cancellationToken));
    }

    private bool TryGetCaller(out AuthenticatedCaller caller)
    {
        caller = null!;
        if (User.Identity?.IsAuthenticated != true
            || !Guid.TryParse(User.FindFirst(NexoraClaimTypes.Subject)?.Value, out var userId)
            || !Guid.TryParse(User.FindFirst(NexoraClaimTypes.Session)?.Value, out var sessionId))
        {
            return false;
        }

        caller = new AuthenticatedCaller(userId, sessionId);
        return true;
    }

    /// <summary>Cookie-based calls need <c>X-NEXORA-CSRF: 1</c> and an allowed <c>Origin</c> (§1.5).</summary>
    private bool IsCsrfSafe()
    {
        var origin = Request.Headers.Origin.ToString();
        return Request.Headers[CsrfHeaderName] == "1"
            && origin.Length > 0
            && cors.Value.AllowedOrigins.Any(allowed => string.Equals(allowed.TrimEnd('/'), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
    }

    private async Task<IActionResult> RejectCsrfAsync(string endpoint, CancellationToken cancellationToken)
    {
        var origin = Request.Headers.Origin.ToString();
        await authentication.RecordCsrfRejectionAsync(endpoint, origin.Length == 0 ? null : origin[..Math.Min(origin.Length, 200)], cancellationToken);
        return StatusCode(
            StatusCodes.Status403Forbidden,
            ApiResponse.Fail(StatusCodes.Status403Forbidden, AuthErrors.CsrfRejectedMessage, [new ApiError(AuthErrors.CsrfRejected, AuthErrors.CsrfRejectedMessage)]));
    }

    private IActionResult ToResponse(AuthOutcome outcome)
    {
        if (outcome.SignIn is { } signIn)
        {
            WriteRefreshCookie(signIn.RefreshToken, signIn.RefreshTokenExpiresAt - timeProvider.GetUtcNow());
            return Ok(ApiResponse.Ok(new TokenResponse(signIn.AccessToken, "Bearer", signIn.ExpiresIn)));
        }

        if (outcome.ClearRefreshCookie)
        {
            WriteRefreshCookie(string.Empty, TimeSpan.Zero);
        }

        return outcome.Succeeded
            ? StatusCode(outcome.StatusCode)
            : StatusCode(outcome.StatusCode, ApiResponse.Fail(outcome.StatusCode, outcome.Message ?? string.Empty, outcome.Errors));
    }

    /// <summary>
    /// <c>__Secure-nexora_rt; HttpOnly; Secure; SameSite=Strict; Path=/api/auth; Max-Age</c>, host-only (§1.5).
    /// Browsers accept Secure cookies on http://localhost, so local development needs no TLS.
    /// </summary>
    private void WriteRefreshCookie(string value, TimeSpan maxAge)
    {
        var seconds = Math.Max(0, (int)Math.Floor(maxAge.TotalSeconds));
        Response.Cookies.Append(RefreshCookieName, value, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = RefreshCookiePath,
            MaxAge = TimeSpan.FromSeconds(seconds),
            Expires = seconds == 0 ? DateTimeOffset.UnixEpoch : null,
            IsEssential = true,
        });
    }
}
