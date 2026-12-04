using System.Buffers.Text;
using System.Security.Cryptography;
using Nexora.BuildingBlocks.Application.Responses;

namespace Nexora.Identity.Application.Authentication;

/// <summary>Error codes and messages of the authentication endpoints (IdentityAndAuthentication.md §1.4–§1.8).</summary>
public static class AuthErrors
{
    public const string AuthFailed = "AUTH_FAILED";
    public const string PasswordChangeRequired = "PASSWORD_CHANGE_REQUIRED";
    public const string PasswordPolicy = "PASSWORD_POLICY";
    public const string SessionExpired = "SESSION_EXPIRED";
    public const string CsrfRejected = "CSRF_REJECTED";

    /// <summary>Identical for every failed login (anti-enumeration): the specific reason is only in history and audit.</summary>
    public const string AuthFailedMessage = "Invalid username or password.";
    public const string PasswordChangeRequiredMessage = "The password must be changed before signing in.";
    public const string PasswordPolicyMessage = "The new password does not meet the password policy.";
    public const string SessionExpiredMessage = "Your session has expired.";
    public const string CsrfRejectedMessage = "The request was rejected.";
}

/// <summary>Audit actions of the Identity Service (§1.10).</summary>
public static class AuthAuditActions
{
    public const string LoginSucceeded = "auth.login.succeeded";
    public const string LoginFailed = "auth.login.failed";
    public const string Logout = "auth.logout";
    public const string AccountLocked = "auth.account.locked";
    public const string RefreshReuseDetected = "auth.refresh.reuse-detected";
    public const string PasswordChanged = "auth.password.changed";
    public const string SessionsRevoked = "auth.sessions.revoked";
    public const string CsrfRejected = "auth.csrf.rejected";

    /// <summary>Phase 3 C8: a forgot-password request (outcome Succeeded when a link was sent; the reason in the metadata).</summary>
    public const string PasswordResetRequested = "auth.password.reset-requested";

    /// <summary>Phase 3 C8: a password reset with an emailed link (Failed with the reason when refused).</summary>
    public const string PasswordReset = "auth.password.reset";
}

/// <summary>A signed-in session: the access token for the body and the refresh token for the cookie only.</summary>
/// <param name="AccessToken">Signed JWT.</param>
/// <param name="ExpiresIn">Access-token lifetime in seconds.</param>
/// <param name="RefreshToken">Opaque refresh-token value (cookie only, never in a body or log).</param>
/// <param name="RefreshTokenExpiresAt">Expiry of the refresh token (cookie <c>Max-Age</c>).</param>
public sealed record SignIn(string AccessToken, int ExpiresIn, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

/// <summary>Outcome of an authentication request, turned into an HTTP response by the API layer.</summary>
public sealed record AuthOutcome
{
    public int StatusCode { get; init; } = 200;

    public string? ErrorCode { get; init; }

    public string? Message { get; init; }

    public IReadOnlyList<ApiError> Errors { get; init; } = [];

    /// <summary>Set on success: the response carries the access token and a new refresh cookie.</summary>
    public SignIn? SignIn { get; init; }

    /// <summary>The response clears the refresh cookie.</summary>
    public bool ClearRefreshCookie { get; init; }

    public bool Succeeded => StatusCode is >= 200 and < 300;

    public static AuthOutcome Ok(SignIn signIn) => new() { SignIn = signIn };

    public static AuthOutcome NoContent(bool clearCookie) => new() { StatusCode = 204, ClearRefreshCookie = clearCookie };

    public static AuthOutcome Fail(int statusCode, string code, string message, bool clearCookie = false, IReadOnlyList<ApiError>? errors = null) =>
        new()
        {
            StatusCode = statusCode,
            ErrorCode = code,
            Message = message,
            Errors = errors ?? [new ApiError(code, message)],
            ClearRefreshCookie = clearCookie,
        };

    public static AuthOutcome AuthFailed() => Fail(401, AuthErrors.AuthFailed, AuthErrors.AuthFailedMessage);

    public static AuthOutcome SessionExpired() => Fail(401, AuthErrors.SessionExpired, AuthErrors.SessionExpiredMessage, clearCookie: true);
}

/// <summary>Opaque refresh-token values: 32 random bytes, base64url; only the SHA-256 hex hash is stored.</summary>
public static class RefreshTokenValues
{
    public static (string Value, string Hash) Create()
    {
        var value = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (value, Hash(value));
    }

    public static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
}
