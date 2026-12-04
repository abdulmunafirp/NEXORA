namespace Nexora.Identity.Domain.Passwords;

/// <summary>
/// A self-service password reset link (Phase 3 C8, PasswordSelfServiceReset.md §1.2; table <c>password_reset_tokens</c>).
/// Only the SHA-256 hash of the 256-bit random value is stored; the value itself exists only in the email. Single use,
/// short-lived; a newer request invalidates the user's open tokens.
/// </summary>
public sealed class PasswordResetToken
{
    public const int TokenHashLength = 64;

    private PasswordResetToken()
    {
    }

    public PasswordResetToken(Guid userId, string tokenHash, DateTimeOffset now, TimeSpan lifetime)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        TokenHash = tokenHash;
        CreatedAt = now;
        ExpiresAt = now + lifetime;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    /// <summary>Set when a newer request replaced the token.</summary>
    public DateTimeOffset? InvalidatedAt { get; private set; }

    public bool IsUsable(DateTimeOffset now) => UsedAt is null && InvalidatedAt is null && ExpiresAt > now;

    public void Invalidate(DateTimeOffset now) => InvalidatedAt ??= now;
}
