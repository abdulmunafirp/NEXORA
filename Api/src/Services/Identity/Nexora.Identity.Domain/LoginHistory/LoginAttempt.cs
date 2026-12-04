namespace Nexora.Identity.Domain.LoginHistory;

/// <summary>Results stored in <c>login_attempts.result</c> (IdentityAndAuthentication.md §1.4).</summary>
public static class LoginResults
{
    public const string Succeeded = "Succeeded";
    public const string InvalidCredentials = "InvalidCredentials";
    public const string Locked = "Locked";
    public const string Disabled = "Disabled";
    public const string PasswordNotSet = "PasswordNotSet";
    public const string NoOrganization = "NoOrganization";
    public const string PasswordChangeRequired = "PasswordChangeRequired";
    public const string LoggedOut = "LoggedOut";
    public const string RefreshReuseDetected = "RefreshReuseDetected";

    // Phase 3 C8 (R11): self-service password reset.
    public const string PasswordResetRequested = "PasswordResetRequested";
    public const string PasswordReset = "PasswordReset";
    public const string PasswordResetFailed = "PasswordResetFailed";
}

/// <summary>
/// One entry of the login history (table <c>login_attempts</c>). Rows are written once and never updated; the
/// password is never part of it.
/// </summary>
public sealed class LoginAttempt
{
    public const int UsernameMaxLength = 100;
    public const int ResultMaxLength = 30;
    public const int ClientIpMaxLength = 45;
    public const int UserAgentMaxLength = 512;
    public const int CorrelationIdMaxLength = 64;

    private LoginAttempt()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>NEXORA user, or <c>null</c> when the username is unknown.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>Username as entered (trimmed, lower-case).</summary>
    public string UsernameAttempted { get; private set; } = string.Empty;

    public string Result { get; private set; } = string.Empty;

    public string? ClientIp { get; private set; }

    public string? UserAgent { get; private set; }

    public Guid? SessionId { get; private set; }

    public string? CorrelationId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static LoginAttempt Record(
        Guid? userId,
        string usernameAttempted,
        string result,
        Guid? sessionId,
        string? clientIp,
        string? userAgent,
        string? correlationId,
        DateTimeOffset occurredAt) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            UsernameAttempted = Limit(usernameAttempted, UsernameMaxLength) ?? string.Empty,
            Result = result,
            SessionId = sessionId,
            ClientIp = Limit(clientIp, ClientIpMaxLength),
            UserAgent = Limit(userAgent, UserAgentMaxLength),
            CorrelationId = Limit(correlationId, CorrelationIdMaxLength),
            OccurredAt = occurredAt,
        };

    private static string? Limit(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= maxLength ? value : value[..maxLength];
}
