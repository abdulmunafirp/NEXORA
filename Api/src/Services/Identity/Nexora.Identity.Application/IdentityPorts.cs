using Nexora.Identity.Domain.LoginHistory;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Application;

/// <summary>Identity Service settings (section <c>Identity</c>, IdentityAndAuthentication.md §1.2, §1.5, Q2/Q3).</summary>
public sealed class IdentityOptions
{
    public const string SectionName = "Identity";

    /// <summary>PBKDF2 iterations of <c>PasswordHasher</c> V3 (default 210 000).</summary>
    public int PasswordHashIterations { get; set; } = 210_000;

    public int MaxFailedLogins { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;

    public int SessionIdleMinutes { get; set; } = 30;

    public int SessionAbsoluteHours { get; set; } = 10;

    /// <summary>"Remember me" sign-in: how long the session may stay unused.</summary>
    public int RememberedSessionIdleHours { get; set; } = 72;

    /// <summary>"Remember me" sign-in: how long after the login the session ends at the latest.</summary>
    public int RememberedSessionAbsoluteDays { get; set; } = 14;

    /// <summary>How many previous passwords may not be reused.</summary>
    public int PasswordHistoryCount { get; set; } = 5;

    public int PasswordMinimumLength { get; set; } = 12;

    public int PasswordMaximumLength { get; set; } = 128;

    /// <summary>Ended sessions and their refresh tokens are deleted this many days after they ended.</summary>
    public int EndedSessionRetentionDays { get; set; } = 7;

    /// <summary>
    /// Login history retention in days. Replaced by the <c>security.login-history-retention-days</c> setting when the
    /// Configuration Service exists (ConfigurationSettings.md, Sprint 5).
    /// </summary>
    public int LoginHistoryRetentionDays { get; set; } = 365;

    public int CleanupIntervalHours { get; set; } = 24;

    public TimeSpan LockoutDuration => TimeSpan.FromMinutes(LockoutMinutes);

    public TimeSpan SessionIdleLifetime => TimeSpan.FromMinutes(SessionIdleMinutes);

    public TimeSpan SessionAbsoluteLifetime => TimeSpan.FromHours(SessionAbsoluteHours);

    public TimeSpan RememberedSessionIdleLifetime => TimeSpan.FromHours(RememberedSessionIdleHours);

    public TimeSpan RememberedSessionAbsoluteLifetime => TimeSpan.FromDays(RememberedSessionAbsoluteDays);
}

/// <summary>
/// Initial password of the bootstrap administrator (section <c>Bootstrap</c>, §1.9). A secret: user secrets locally,
/// a Docker secret in production. It is temporary and never appears in an event, log or audit record.
/// </summary>
public sealed class BootstrapPasswordOptions
{
    public const string SectionName = "Bootstrap";

    public string? AdminInitialPassword { get; set; }

    /// <summary>
    /// Initial (temporary) password of the temporary first-time setup account (TemporarySetupAccount.md). A secret like
    /// <see cref="AdminInitialPassword"/>; it must be changed at the first sign-in.
    /// </summary>
    public string? SetupAccountInitialPassword { get; set; }
}

/// <summary>Self-service password reset (section <c>Identity:PasswordReset</c>, Phase 3 C8, R2).</summary>
public sealed class PasswordResetOptions
{
    public const string SectionName = "Identity:PasswordReset";

    /// <summary>Lifetime of a reset link.</summary>
    public int TokenMinutes { get; set; } = 30;

    /// <summary>Reset emails per account per hour; further requests send nothing (R6).</summary>
    public int MaxRequestsPerHour { get; set; } = 3;

    /// <summary>Every forgot-password answer takes at least this long (R3, anti-enumeration).</summary>
    public int MinimumResponseMilliseconds { get; set; } = 400;

    /// <summary>Absolute address of the reset page; the token is appended as <c>?token=</c>.</summary>
    public string ResetUrl { get; set; } = string.Empty;

    /// <summary>Delay between attempts of the email backfill while User Administration cannot answer.</summary>
    public int BackfillRetrySeconds { get; set; } = 60;

    /// <summary>Used, invalidated and expired tokens are deleted after this many days.</summary>
    public int TokenRetentionDays { get; set; } = 7;

    /// <summary>gRPC address of User Administration (UserDirectory, email backfill).</summary>
    public string UserDirectoryAddress { get; set; } = string.Empty;

    /// <summary>Service client whose permissions the in-process backfill token carries.</summary>
    public string DirectoryClientId { get; set; } = "nexora-identity";
}

/// <summary>A user's contact from User Administration (email backfill).</summary>
public sealed record DirectoryContact(Guid UserId, string Email);

/// <summary>User Administration <c>UserDirectory.ListContacts</c> (unavailable → <c>DependencyUnavailableException</c>).</summary>
public interface IDirectoryContactSource
{
    Task<(IReadOnlyList<DirectoryContact> Contacts, bool IsLast)> ListAsync(Guid? afterUserId, int limit, CancellationToken cancellationToken);
}
/// <summary>Result of checking a password against a stored hash.</summary>
public enum PasswordCheck
{
    Failed,
    Success,
    SuccessRehashNeeded,
}

/// <summary>Password hashing (ASP.NET Core <c>PasswordHasher</c> V3 only, Q12).</summary>
public interface IPasswordHashing
{
    string Hash(Guid userId, string password);

    PasswordCheck Verify(Guid userId, string passwordHash, string password);

    /// <summary>Verifies against a fixed dummy hash so a request for an unknown user takes as long as a real one.</summary>
    void VerifyDummy(string password);
}

/// <summary>A signed access token and its lifetime in seconds.</summary>
public sealed record IssuedAccessToken(string Token, int ExpiresIn);

/// <summary>Signs access tokens with the active private key (RS256, <c>kid</c>, <c>typ=at+jwt</c>, §1.3).</summary>
public interface IAccessTokenIssuer
{
    IssuedAccessToken Issue(IdentityUser user, UserSession session, DateTimeOffset now);
}

/// <summary>Client details of the current request (after forwarded-headers processing).</summary>
public interface IClientContext
{
    string? ClientIp { get; }

    string? UserAgent { get; }

    string? CorrelationId { get; }
}

/// <summary>Persistence of the Identity Service. Changes are committed by <c>IUnitOfWork</c> with the outbox.</summary>
public interface IIdentityStore
{
    Task<IdentityUser?> FindUserByUsernameAsync(string normalisedUsername, CancellationToken cancellationToken);

    Task<IdentityUser?> GetUserAsync(Guid userId, CancellationToken cancellationToken);

    Task<UserCredential?> GetCredentialAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Previous password hashes, newest first.</summary>
    Task<IReadOnlyList<PasswordHistoryEntry>> GetPasswordHistoryAsync(Guid userId, CancellationToken cancellationToken);

    Task<RefreshToken?> FindRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken);

    Task<UserSession?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Sessions of the user that have not been revoked (expired ones included).</summary>
    Task<IReadOnlyList<UserSession>> GetUnrevokedSessionsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Refresh tokens of the session that have not been revoked.</summary>
    Task<IReadOnlyList<RefreshToken>> GetUnrevokedTokensAsync(Guid sessionId, CancellationToken cancellationToken);

    void Add(IdentityUser user);

    /// <summary>Deletes the user; credential, password history, sessions, refresh and reset tokens and login attempts cascade.</summary>
    void Remove(IdentityUser user);

    void Add(UserCredential credential);

    void Add(PasswordHistoryEntry entry);

    void Remove(PasswordHistoryEntry entry);

    void Add(UserSession session);

    void Add(RefreshToken token);

    void Add(LoginAttempt attempt);

    /// <summary>Phase 3 C8: active or inactive users with this (lower-cased) email.</summary>
    Task<IReadOnlyList<IdentityUser>> FindUsersByEmailAsync(string normalisedEmail, CancellationToken cancellationToken);

    /// <summary>Users without an email address (backfill).</summary>
    Task<bool> AnyUserWithoutEmailAsync(CancellationToken cancellationToken);

    Task<int> CountResetTokensSinceAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Unused, not invalidated tokens of the user.</summary>
    Task<IReadOnlyList<PasswordResetToken>> GetOpenResetTokensAsync(Guid userId, CancellationToken cancellationToken);

    Task<PasswordResetToken?> FindResetTokenAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Marks the token used if it still is usable – atomically, committed at once; false when another request won.</summary>
    Task<bool> ClaimResetTokenAsync(Guid tokenId, DateTimeOffset now, CancellationToken cancellationToken);

    void Add(PasswordResetToken token);
    /// <summary>Forgets every pending change (after a failed save) so a different outcome can be recorded.</summary>
    void DiscardChanges();
}
