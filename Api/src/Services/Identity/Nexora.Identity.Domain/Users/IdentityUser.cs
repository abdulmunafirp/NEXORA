using Nexora.BuildingBlocks.Domain;

namespace Nexora.Identity.Domain.Users;

/// <summary>
/// The Identity Service's local copy of a NEXORA user, built from User Administration events
/// (IdentityAndAuthentication.md §1.2, table <c>identity_users</c>). <see cref="Entity{TId}.Id"/> is the
/// User Administration user id and the token <c>sub</c> claim.
/// </summary>
public sealed class IdentityUser : AggregateRoot<Guid>
{
    public const int UsernameMaxLength = 100;
    public const int DisplayNameMaxLength = 200;
    public const int EmailMaxLength = 320;

    private IdentityUser()
    {
    }

    public string Username { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public bool Active { get; private set; } = true;

    public Guid? DefaultOrganizationId { get; private set; }

    /// <summary>Assigned financial-entity organisations.</summary>
    public List<Guid> OrganizationIds { get; private set; } = [];

    public DateTimeOffset? LastLoginAt { get; private set; }

    /// <summary>Phase 3 C8: email address from the user events (lower-cased), used to find the user for a password reset.</summary>
    public string? Email { get; private set; }

    /// <summary>
    /// The temporary first-time setup account (TemporarySetupAccount.md). While it has no organisation it signs in to
    /// a setup session (see <see cref="InSetup"/>); once assigned it signs in like every other user.
    /// </summary>
    public bool TemporarySetup { get; private set; }

    /// <summary>Setup account without any organisation: the only case in which a session has no organisation.</summary>
    public bool InSetup => TemporarySetup && OrganizationIds.Count == 0;

    public static IdentityUser Create(Guid userId, string username, string displayName, Guid? defaultOrganizationId, IEnumerable<Guid> organizationIds, bool temporarySetup = false) =>
        new()
        {
            Id = userId,
            Username = NormaliseUsername(username),
            DisplayName = Limit(displayName.Trim(), DisplayNameMaxLength),
            DefaultOrganizationId = defaultOrganizationId,
            OrganizationIds = organizationIds.Distinct().ToList(),
            TemporarySetup = temporarySetup,
        };

    /// <summary>Usernames are compared case-insensitively: trimmed and stored lower-case.</summary>
    public static string NormaliseUsername(string? username) => (username ?? string.Empty).Trim().ToLowerInvariant();

    public void UpdateProfile(string displayName, Guid? defaultOrganizationId, IEnumerable<Guid> organizationIds)
    {
        DisplayName = Limit(displayName.Trim(), DisplayNameMaxLength);
        DefaultOrganizationId = defaultOrganizationId;
        OrganizationIds = organizationIds.Distinct().ToList();
    }

    /// <summary>Phase 3 C8: the address from User Administration (trimmed, lower-cased; empty clears it).</summary>
    public void SetEmail(string? email) => Email = NormaliseEmail(email);

    public static string? NormaliseEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : Limit(email.Trim().ToLowerInvariant(), EmailMaxLength);

    public void Deactivate() => Active = false;

    public void Reactivate() => Active = true;

    public void RecordLogin(DateTimeOffset at) => LastLoginAt = at;

    /// <summary>
    /// Organisation activated at login: the default organisation when it is still assigned, otherwise the first
    /// assignment; <c>null</c> when the user has no assignment.
    /// </summary>
    public Guid? LoginOrganization() =>
        DefaultOrganizationId is { } preferred && OrganizationIds.Contains(preferred) ? preferred
        : OrganizationIds.Count > 0 ? OrganizationIds[0]
        : null;

    public bool IsAssignedTo(Guid organizationId) => OrganizationIds.Contains(organizationId);

    private static string Limit(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}

/// <summary>
/// Password hash and login security state of one user (table <c>user_credentials</c>, §1.2). The hash format is
/// produced by the password hasher; this entity never sees a plain password.
/// </summary>
public sealed class UserCredential
{
    private UserCredential()
    {
    }

    public Guid UserId { get; private set; }

    public string? PasswordHash { get; private set; }

    public bool MustChangePassword { get; private set; } = true;

    public DateTimeOffset? PasswordChangedAt { get; private set; }

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockoutEnd { get; private set; }

    public bool HasPassword => PasswordHash is not null;

    /// <summary>A new credential without a password; the first password is temporary.</summary>
    public static UserCredential CreateFor(Guid userId) => new() { UserId = userId, MustChangePassword = true };

    public bool IsLockedOut(DateTimeOffset now) => LockoutEnd is { } end && end > now;

    /// <summary>
    /// Counts a failed password check. When <paramref name="maxFailures"/> consecutive failures are reached the
    /// account is locked until <paramref name="now"/> + <paramref name="lockoutDuration"/> and the counter restarts.
    /// </summary>
    /// <returns><c>true</c> when this failure locked the account.</returns>
    public bool RegisterFailedLogin(DateTimeOffset now, int maxFailures, TimeSpan lockoutDuration)
    {
        FailedLoginCount++;
        if (FailedLoginCount < maxFailures)
        {
            return false;
        }

        LockoutEnd = now.Add(lockoutDuration);
        FailedLoginCount = 0;
        return true;
    }

    /// <summary>Administrator unlock (§1.9): clears the lockout and the failure counter.</summary>
    /// <returns><c>true</c> when the account was locked at <paramref name="now"/>.</returns>
    public bool Unlock(DateTimeOffset now)
    {
        var wasLocked = IsLockedOut(now);
        LockoutEnd = null;
        FailedLoginCount = 0;
        return wasLocked;
    }

    /// <summary>The correct password was presented: the consecutive-failure counter restarts.</summary>
    public void ResetFailedLogins() => FailedLoginCount = 0;

    /// <summary>The same password re-hashed with the current hasher settings (after <c>SuccessRehashNeeded</c>).</summary>
    public void Rehash(string passwordHash) => PasswordHash = passwordHash;

    /// <summary>Sets a temporary password that must be changed at the next login, and clears any lockout.</summary>
    public void SetTemporaryPassword(string passwordHash, DateTimeOffset now)
    {
        PasswordHash = passwordHash;
        MustChangePassword = true;
        PasswordChangedAt = now;
        FailedLoginCount = 0;
        LockoutEnd = null;
    }

    /// <summary>Stores a password chosen by the user. Returns the previous hash for the password history.</summary>
    public string? ChangePassword(string passwordHash, DateTimeOffset now)
    {
        var previous = PasswordHash;
        PasswordHash = passwordHash;
        MustChangePassword = false;
        PasswordChangedAt = now;
        FailedLoginCount = 0;
        return previous;
    }
}

/// <summary>A previous password hash, used for the "no reuse" rule (table <c>password_history</c>).</summary>
public sealed class PasswordHistoryEntry
{
    private PasswordHistoryEntry()
    {
    }

    public PasswordHistoryEntry(Guid userId, string passwordHash, DateTimeOffset createdAt)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        PasswordHash = passwordHash;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public string PasswordHash { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }
}
