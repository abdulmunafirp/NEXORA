using Nexora.BuildingBlocks.Domain;

namespace Nexora.Identity.Domain.Sessions;

/// <summary>Why a session ended (<c>user_sessions.revoked_reason</c>, IdentityAndAuthentication.md §1.5).</summary>
public static class SessionRevocationReasons
{
    public const string Logout = "Logout";
    public const string RefreshReuse = "RefreshReuse";
    public const string UserDeactivated = "UserDeactivated";
    public const string PasswordReset = "PasswordReset";
    public const string PasswordChanged = "PasswordChanged";
    public const string AdminRevoked = "AdminRevoked";
}

/// <summary>
/// One browser sign-in (the token <c>sid</c>), from login until logout, revocation or expiry (table
/// <c>user_sessions</c>). The active organisation belongs to the session (Q4).
/// </summary>
public sealed class UserSession : AggregateRoot<Guid>
{
    public const int ClientIpMaxLength = 45;
    public const int UserAgentMaxLength = 512;

    private UserSession()
    {
    }

    public Guid UserId { get; private set; }

    public Guid ActiveOrganizationId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastRefreshedAt { get; private set; }

    public DateTimeOffset IdleExpiresAt { get; private set; }

    public DateTimeOffset AbsoluteExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevokedReason { get; private set; }

    public string? ClientIp { get; private set; }

    public string? UserAgent { get; private set; }

    public static UserSession Start(
        Guid userId,
        Guid organizationId,
        DateTimeOffset now,
        TimeSpan idleLifetime,
        TimeSpan absoluteLifetime,
        string? clientIp,
        string? userAgent)
    {
        var absolute = now.Add(absoluteLifetime);
        return new UserSession
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            ActiveOrganizationId = organizationId,
            CreatedAt = now,
            IdleExpiresAt = Min(now.Add(idleLifetime), absolute),
            AbsoluteExpiresAt = absolute,
            ClientIp = Limit(clientIp, ClientIpMaxLength),
            UserAgent = Limit(userAgent, UserAgentMaxLength),
        };
    }

    /// <summary>Not revoked, not idle-expired and within its absolute lifetime.</summary>
    public bool IsActive(DateTimeOffset now) => RevokedAt is null && IdleExpiresAt > now && AbsoluteExpiresAt > now;

    /// <summary>
    /// Started with a longer absolute lifetime than <paramref name="standardLifetime"/>: a "Remember me" sign-in. The
    /// lifetime fixed at the login is the record of that choice.
    /// </summary>
    public bool IsRemembered(TimeSpan standardLifetime) => AbsoluteExpiresAt - CreatedAt > standardLifetime;

    /// <summary>A refresh extends the idle window, capped at the absolute expiry. Returns the new idle expiry.</summary>
    public DateTimeOffset Extend(DateTimeOffset now, TimeSpan idleLifetime)
    {
        LastRefreshedAt = now;
        IdleExpiresAt = Min(now.Add(idleLifetime), AbsoluteExpiresAt);
        return IdleExpiresAt;
    }

    /// <summary>Ends the session. Idempotent: an already revoked session keeps its first reason.</summary>
    public bool Revoke(DateTimeOffset now, string reason)
    {
        if (RevokedAt is not null)
        {
            return false;
        }

        RevokedAt = now;
        RevokedReason = reason;
        return true;
    }

    /// <summary>Switches the active organisation (organisation removed from the user, or a switch request).</summary>
    public void ActivateOrganization(Guid organizationId) => ActiveOrganizationId = organizationId;

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a <= b ? a : b;

    private static string? Limit(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= maxLength ? value : value[..maxLength];
}

/// <summary>
/// An opaque, single-use refresh token (table <c>refresh_tokens</c>). Only the SHA-256 hash of the value is stored.
/// </summary>
public sealed class RefreshToken
{
    public const int TokenHashLength = 64;

    private RefreshToken()
    {
    }

    public Guid Id { get; private set; }

    public Guid SessionId { get; private set; }

    /// <summary>Lower-case hex SHA-256 of the token value.</summary>
    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset IssuedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    public Guid? ReplacedById { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>
    /// Optimistic concurrency token (PostgreSQL <c>xmin</c>): of two concurrent uses of the same token, only one can
    /// mark it consumed; the other is handled as reuse.
    /// </summary>
    public uint RowVersion { get; private set; }

    public static RefreshToken Issue(Guid sessionId, string tokenHash, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        if (tokenHash.Length != TokenHashLength)
        {
            throw new DomainException("identity.refresh_token_hash_invalid", "A refresh token hash must be 64 hex characters.");
        }

        return new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            SessionId = sessionId,
            TokenHash = tokenHash,
            IssuedAt = now,
            ExpiresAt = expiresAt,
        };
    }

    public bool IsConsumed => ConsumedAt is not null;

    /// <summary>Not consumed, not revoked and not expired.</summary>
    public bool IsUsable(DateTimeOffset now) => ConsumedAt is null && RevokedAt is null && ExpiresAt > now;

    /// <summary>Exchanged for <paramref name="successor"/> (rotation).</summary>
    public void ConsumeFor(RefreshToken successor, DateTimeOffset now)
    {
        ConsumedAt = now;
        ReplacedById = successor.Id;
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
