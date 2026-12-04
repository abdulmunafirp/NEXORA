using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Identity.Application.Provisioning;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Application.Administration;

/// <summary>Permission keys of the Identity administration endpoints (UserManagement.md §1.6, Phase1_Overview §4.4).</summary>
public static class IdentityPermissions
{
    public const string ViewUser = "admin.user.view";
    public const string EditUser = "admin.user.edit";
    public const string ResetPassword = "admin.user.reset-password";
    public const string RevokeSessions = "admin.session.revoke";
    public const string ViewLoginHistory = "admin.login-history.view";

    public static IReadOnlyList<string> All { get; } = [ViewUser, EditUser, ResetPassword, RevokeSessions, ViewLoginHistory];

    /// <summary>
    /// Keys the Identity Service owns and registers with User Administration (RolePermissionManagement.md §1.1).
    /// <c>admin.user.view</c> and <c>admin.user.edit</c> are enforced here too but owned by User Administration.
    /// </summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(ResetPassword, "Set a temporary password for a user."),
        new(RevokeSessions, "Sign a user out of all sessions."),
        new(ViewLoginHistory, "View the login history of users."),
    ];
}

/// <summary>Credential state of one user for administrators (<c>GET …/status</c>). Never contains a hash.</summary>
public sealed record IdentityUserStatusDto(
    Guid UserId,
    bool Provisioned,
    bool Active,
    bool PasswordSet,
    bool MustChangePassword,
    DateTimeOffset? LockedUntil,
    int FailedLoginCount,
    int ActiveSessionCount,
    DateTimeOffset? LastLoginAt);

/// <summary>Result of setting a temporary password: the password (shown once) or the policy rules it broke.</summary>
public sealed record TemporaryPasswordResult(string? Password, IReadOnlyList<PasswordRuleViolation> Violations)
{
    public bool Succeeded => Password is not null;
}

/// <summary>
/// Administrator actions on credentials and sessions (IdentityAndAuthentication.md §1.9, UserManagement.md §1.4).
/// Called directly by the API layer, never through the message bus, so a temporary password only exists in the
/// request being processed and in the one response that returns it. It is never logged, audited or published.
/// Users that Identity does not know yet answer 409 <c>USER_NOT_PROVISIONED</c>.
/// </summary>
public sealed class IdentityAdministrationService(
    IIdentityStore store,
    IPasswordHashing hashing,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    IOptions<IdentityOptions> options,
    TimeProvider timeProvider)
{
    public const string NotProvisionedCode = "USER_NOT_PROVISIONED";
    private const int GeneratedLength = 16;
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Specials = "!@#$%^&*-_=+?";

    private readonly IdentityOptions _settings = options.Value;

    /// <summary>
    /// Sets a temporary password (generated, or typed by the administrator and checked against the policy), clears the
    /// lockout and revokes every session. The user must change it at the next login.
    /// </summary>
    public async Task<TemporaryPasswordResult> SetTemporaryPasswordAsync(Guid userId, string? typedPassword, CancellationToken cancellationToken)
    {
        var (user, credential) = await RequireProvisionedAsync(userId, cancellationToken);
        var generated = string.IsNullOrEmpty(typedPassword);
        var password = generated ? Generate(user.Username) : typedPassword!;
        if (!generated)
        {
            var violations = new PasswordPolicy(_settings.PasswordMinimumLength, _settings.PasswordMaximumLength).Check(password, user.Username);
            if (violations.Count > 0)
            {
                return new TemporaryPasswordResult(null, violations);
            }
        }

        var now = timeProvider.GetUtcNow();
        credential.SetTemporaryPassword(hashing.Hash(user.Id, password), now);
        var revoked = await RevokeAllAsync(user.Id, SessionRevocationReasons.PasswordReset, now, cancellationToken);
        await AuditAsync("auth.password.reset", $"Temporary password set for '{user.Username}'; {revoked} session(s) revoked.", user, new Dictionary<string, object?> { ["generated"] = generated, ["revokedSessions"] = revoked }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new TemporaryPasswordResult(password, []);
    }

    /// <summary>Clears the lockout and the failure counter (admin.user.edit).</summary>
    public async Task<IdentityUserStatusDto> UnlockAsync(Guid userId, CancellationToken cancellationToken)
    {
        var (user, credential) = await RequireProvisionedAsync(userId, cancellationToken);
        var wasLocked = credential.Unlock(timeProvider.GetUtcNow());
        await AuditAsync("auth.account.unlocked", $"Account '{user.Username}' unlocked.", user, new Dictionary<string, object?> { ["wasLocked"] = wasLocked }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetStatusAsync(userId, cancellationToken);
    }

    /// <summary>Revokes every session of the user and their refresh tokens (admin.session.revoke).</summary>
    public async Task<IdentityUserStatusDto> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var (user, _) = await RequireProvisionedAsync(userId, cancellationToken);
        var revoked = await RevokeAllAsync(user.Id, SessionRevocationReasons.AdminRevoked, timeProvider.GetUtcNow(), cancellationToken);
        await AuditAsync("auth.sessions.revoked", $"{revoked} session(s) of '{user.Username}' revoked by an administrator.", user, new Dictionary<string, object?> { ["reason"] = SessionRevocationReasons.AdminRevoked, ["revokedSessions"] = revoked }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetStatusAsync(userId, cancellationToken);
    }

    /// <summary>Provisioned, password set, must change, locked until, active sessions, last login (admin.user.view).</summary>
    public async Task<IdentityUserStatusDto> GetStatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await store.GetUserAsync(userId, cancellationToken);
        var credential = user is null ? null : await store.GetCredentialAsync(userId, cancellationToken);
        if (user is null || credential is null)
        {
            return new IdentityUserStatusDto(userId, false, false, false, false, null, 0, 0, null);
        }

        var now = timeProvider.GetUtcNow();
        var sessions = await store.GetUnrevokedSessionsAsync(userId, cancellationToken);
        return new IdentityUserStatusDto(
            userId,
            true,
            user.Active,
            credential.HasPassword,
            credential.MustChangePassword,
            credential.IsLockedOut(now) ? credential.LockoutEnd : null,
            credential.FailedLoginCount,
            sessions.Count(s => s.IsActive(now)),
            user.LastLoginAt);
    }

    /// <summary>
    /// A random password that satisfies the policy: one character from each class, the rest from all classes,
    /// shuffled with a cryptographic random generator; ambiguous characters (0/O, 1/l/I) are left out.
    /// </summary>
    public static string Generate(string username)
    {
        const string all = Upper + Lower + Digits + Specials;
        while (true)
        {
            var chars = new List<char> { Pick(Upper), Pick(Lower), Pick(Digits), Pick(Specials) };
            while (chars.Count < GeneratedLength)
            {
                chars.Add(Pick(all));
            }

            var shuffled = chars.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray();
            var password = new string(shuffled);
            if (string.IsNullOrEmpty(username) || !password.Contains(username, StringComparison.OrdinalIgnoreCase))
            {
                return password;
            }
        }

        static char Pick(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
    }

    private async Task<(IdentityUser User, UserCredential Credential)> RequireProvisionedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await store.GetUserAsync(userId, cancellationToken);
        var credential = user is null ? null : await store.GetCredentialAsync(userId, cancellationToken);
        return user is null || credential is null
            ? throw new ConflictException(NotProvisionedCode, "The user has not been provisioned in the Identity Service yet.")
            : (user, credential);
    }

    private async Task<int> RevokeAllAsync(Guid userId, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var revoked = 0;
        foreach (var session in await store.GetUnrevokedSessionsAsync(userId, cancellationToken))
        {
            revoked += await ProvisioningGuard.RevokeAsync(store, session, reason, now, cancellationToken) ? 1 : 0;
        }

        return revoked;
    }

    /// <summary>Security audit record; the acting administrator and organisation come from the access token.</summary>
    private ValueTask AuditAsync(string action, string summary, IdentityUser user, IReadOnlyDictionary<string, object?> metadata, CancellationToken cancellationToken) =>
        audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Security,
                Action = action,
                Summary = summary,
                EntityType = "User",
                EntityId = user.Id.ToString(),
                Metadata = metadata,
            },
            cancellationToken);
}
