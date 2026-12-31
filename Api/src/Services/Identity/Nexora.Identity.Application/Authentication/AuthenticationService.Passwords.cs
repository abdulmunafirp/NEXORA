using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Identity.Domain.LoginHistory;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Application.Authentication;

public sealed partial class AuthenticationService
{
    /// <summary>
    /// Change password (§1.8). Forced flow (no <paramref name="caller"/>): the username comes from the body, the
    /// current password is verified exactly as in login, and the user is signed in afterwards. Voluntary flow: the
    /// user comes from the access token; every other session of the user is revoked and the current session continues
    /// with a new refresh token.
    /// </summary>
    public async Task<AuthOutcome> ChangePasswordAsync(ChangePasswordInput input, AuthenticatedCaller? caller, CancellationToken cancellationToken)
    {
        string name;
        if (caller is null)
        {
            name = IdentityUser.NormaliseUsername(input.Username);
        }
        else if (await store.GetUserAsync(caller.UserId, cancellationToken) is { } tokenUser)
        {
            name = tokenUser.Username;
        }
        else
        {
            return AuthOutcome.AuthFailed();
        }

        var check = await CheckCredentialsAsync(name, input.CurrentPassword, cancellationToken);
        if (check.Failure is { } failure)
        {
            return failure;
        }

        var (user, credential) = (check.User!, check.Credential!);
        var violations = await CheckNewPasswordAsync(user, credential, input, cancellationToken);
        if (violations.Count > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken); // keeps the reset failure counter / rehash
            return PolicyFailure(violations);
        }

        await StoreNewPasswordAsync(user, credential, input.NewPassword, cancellationToken);
        return caller is null
            ? await CompleteForcedChangeAsync(user, name, input.RememberMe, cancellationToken)
            : await CompleteVoluntaryChangeAsync(user, caller.SessionId, cancellationToken);
    }

    /// <summary>
    /// Checks a username/password pair in the order of §1.4 (unknown, inactive, locked, no password, wrong password).
    /// A dummy hash is verified whenever there is no real one, so every path costs one hash verification. A wrong
    /// password increases the failure counter and may lock the account. On success the counter restarts and an
    /// outdated hash is re-hashed.
    /// </summary>
    private async Task<CredentialCheck> CheckCredentialsAsync(string name, string password, CancellationToken cancellationToken)
    {
        var user = name.Length == 0 ? null : await store.FindUserByUsernameAsync(name, cancellationToken);
        var credential = user is null ? null : await store.GetCredentialAsync(user.Id, cancellationToken);
        var now = Now;
        var refusal = user is null ? LoginResults.InvalidCredentials
            : !user.Active ? LoginResults.Disabled
            : credential is not null && credential.IsLockedOut(now) ? LoginResults.Locked
            : credential is not { HasPassword: true } ? LoginResults.PasswordNotSet
            : null;
        if (refusal is not null)
        {
            hashing.VerifyDummy(password);
            return CredentialCheck.Failed(await RecordFailureAsync(user?.Id, name, refusal, AuthAuditActions.LoginFailed, user?.LoginOrganization(), cancellationToken));
        }

        var result = hashing.Verify(user!.Id, credential!.PasswordHash!, password);
        if (result == PasswordCheck.Failed)
        {
            var locked = credential.RegisterFailedLogin(now, _settings.MaxFailedLogins, _settings.LockoutDuration);
            return CredentialCheck.Failed(await RecordFailureAsync(
                user.Id,
                name,
                locked ? LoginResults.Locked : LoginResults.InvalidCredentials,
                locked ? AuthAuditActions.AccountLocked : AuthAuditActions.LoginFailed,
                user.LoginOrganization(),
                cancellationToken));
        }

        credential.ResetFailedLogins();
        if (result == PasswordCheck.SuccessRehashNeeded)
        {
            credential.Rehash(hashing.Hash(user.Id, password));
        }

        return new CredentialCheck(user, credential, null);
    }

    /// <summary>Policy, confirmation, "differs from current" and "not one of the last N passwords" (§1.2, §1.8).</summary>
    private async Task<List<PasswordRuleViolation>> CheckNewPasswordAsync(IdentityUser user, UserCredential credential, ChangePasswordInput input, CancellationToken cancellationToken)
    {
        var policy = new PasswordPolicy(_settings.PasswordMinimumLength, _settings.PasswordMaximumLength);
        var violations = policy.Check(input.NewPassword, user.Username).ToList();
        if (!string.Equals(input.NewPassword, input.ConfirmPassword, StringComparison.Ordinal))
        {
            violations.Add(new("password.confirmation_mismatch", "The new password and its confirmation do not match."));
        }

        if (string.Equals(input.NewPassword, input.CurrentPassword, StringComparison.Ordinal))
        {
            violations.Add(new("password.same_as_current", "The new password must differ from the current password."));
        }
        else if (violations.Count == 0 && await IsRecentPasswordAsync(user, credential, input.NewPassword, cancellationToken))
        {
            violations.Add(new("password.reused", $"The new password must not match any of the last {_settings.PasswordHistoryCount} passwords."));
        }

        return violations;
    }

    private async Task<bool> IsRecentPasswordAsync(IdentityUser user, UserCredential credential, string password, CancellationToken cancellationToken)
    {
        // The current password counts as the newest of the last N; the history holds the N-1 before it.
        var history = await store.GetPasswordHistoryAsync(user.Id, cancellationToken);
        var recent = history.Take(Math.Max(0, _settings.PasswordHistoryCount - 1)).Select(h => h.PasswordHash).Prepend(credential.PasswordHash!);
        return recent.Any(hash => hashing.Verify(user.Id, hash, password) != PasswordCheck.Failed);
    }

    /// <summary>Stores the new hash, moves the old one into the history and keeps only the newest entries.</summary>
    private async Task StoreNewPasswordAsync(IdentityUser user, UserCredential credential, string newPassword, CancellationToken cancellationToken)
    {
        var now = Now;
        var history = await store.GetPasswordHistoryAsync(user.Id, cancellationToken);
        var previous = credential.ChangePassword(hashing.Hash(user.Id, newPassword), now);
        var keep = Math.Max(0, _settings.PasswordHistoryCount - 1);
        if (previous is not null && keep > 0)
        {
            store.Add(new PasswordHistoryEntry(user.Id, previous, now));
            keep--;
        }

        foreach (var outdated in history.Skip(keep))
        {
            store.Remove(outdated);
        }
    }

    private async Task<AuthOutcome> CompleteForcedChangeAsync(IdentityUser user, string name, bool rememberMe, CancellationToken cancellationToken)
    {
        await AuditAsync(AuthAuditActions.PasswordChanged, AuditOutcomes.Succeeded, $"User '{user.Username}' changed the temporary password.", user.Id, user.LoginOrganization(), new Dictionary<string, object?> { ["forced"] = true }, cancellationToken);
        return await CompleteSignInAsync(user, name, rememberMe, cancellationToken);
    }

    private async Task<AuthOutcome> CompleteVoluntaryChangeAsync(IdentityUser user, Guid currentSessionId, CancellationToken cancellationToken)
    {
        var now = Now;
        var revoked = 0;
        UserSession? current = null;
        foreach (var session in await store.GetUnrevokedSessionsAsync(user.Id, cancellationToken))
        {
            if (session.Id == currentSessionId && session.IsActive(now))
            {
                current = session;
                continue;
            }

            revoked += await RevokeSessionAsync(session, SessionRevocationReasons.PasswordChanged, cancellationToken) ? 1 : 0;
        }

        await AuditAsync(AuthAuditActions.PasswordChanged, AuditOutcomes.Succeeded, $"User '{user.Username}' changed the password; {revoked} other session(s) revoked.", user.Id, current?.ActiveOrganizationId ?? user.LoginOrganization(), new Dictionary<string, object?> { ["forced"] = false, ["revokedSessions"] = revoked }, cancellationToken);
        if (current is null)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return AuthOutcome.NoContent(clearCookie: true);
        }

        // The current session continues with a fresh refresh token; earlier tokens of the session stop working.
        foreach (var token in await store.GetUnrevokedTokensAsync(current.Id, cancellationToken))
        {
            token.Revoke(now);
        }

        var (value, hash) = RefreshTokenValues.Create();
        var refresh = RefreshToken.Issue(current.Id, hash, now, current.Extend(now, IdleLifetimeOf(current)));
        store.Add(refresh);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var access = tokens.Issue(user, current, now);
        return AuthOutcome.Ok(new SignIn(access.Token, access.ExpiresIn, value, refresh.ExpiresAt));
    }

    private sealed record CredentialCheck(IdentityUser? User, UserCredential? Credential, AuthOutcome? Failure)
    {
        public static CredentialCheck Failed(AuthOutcome failure) => new(null, null, failure);
    }
}
