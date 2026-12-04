using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Notifications;
using Nexora.Identity.Domain.LoginHistory;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Application.Authentication;

/// <summary>Reasons of a forgot-password request (audit metadata only – never in the answer).</summary>
public static class PasswordResetReasons
{
    public const string Sent = "sent";
    public const string Unknown = "unknown";
    public const string Inactive = "inactive";
    public const string Locked = "locked";
    public const string NoPassword = "no_password";
    public const string Throttled = "throttled";
    public const string InvalidToken = "invalid_token";
    public const string Expired = "expired";
    public const string AlreadyUsed = "already_used";
    public const string Replaced = "replaced";
}

/// <summary>Notification types and messages of the reset (Phase 3 C8).</summary>
public static class PasswordResetMessages
{
    public const string ResetType = "identity.password-reset";
    public const string ChangedType = "identity.password-changed";
    public const string InvalidTokenCode = "password_reset.invalid_token";
    public const string InvalidTokenMessage = "The reset link is invalid or has expired. Request a new link.";
    public const string RequestedMessage = "If the account exists, an email with a reset link has been sent.";
    public const string ResetDoneMessage = "Your password was changed. Sign in with the new password.";
}

public sealed partial class AuthenticationService
{
    /// <summary>
    /// Forgot password (PasswordSelfServiceReset.md §1.2): the caller always gets the same answer, never before
    /// <c>MinimumResponseMilliseconds</c>; an email is requested only for an active, unlocked user with a password and
    /// below the hourly cap. Failures inside are logged and hidden (the answer must not depend on them).
    /// </summary>
    public async Task RequestPasswordResetAsync(string? usernameOrEmail, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            await RequestResetCoreAsync((usernameOrEmail ?? string.Empty).Trim(), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            store.DiscardChanges();
            LogResetRequestFailed(logger, ex);
        }

        var remaining = TimeSpan.FromMilliseconds(_reset.MinimumResponseMilliseconds) - Stopwatch.GetElapsedTime(started);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, timeProvider, cancellationToken);
        }
    }

    /// <summary>
    /// Reset password (§1.3): a usable token of an active user, the policy and history rules, then the token is claimed
    /// atomically (only one concurrent reset wins), the password stored, lockout cleared, every session revoked, the
    /// reset audited and a confirmation email requested. No sign-in (R8).
    /// </summary>
    public async Task<AuthOutcome> ResetPasswordAsync(string? token, string newPassword, string confirmPassword, CancellationToken cancellationToken)
    {
        var now = Now;
        var row = string.IsNullOrEmpty(token) ? null : await store.FindResetTokenAsync(RefreshTokenValues.Hash(token), cancellationToken);
        var user = row is null ? null : await store.GetUserAsync(row.UserId, cancellationToken);
        var credential = user is null ? null : await store.GetCredentialAsync(user.Id, cancellationToken);
        var refusal = row is null || user is null || credential is null ? PasswordResetReasons.InvalidToken
            : row.UsedAt is not null ? PasswordResetReasons.AlreadyUsed
            : row.InvalidatedAt is not null ? PasswordResetReasons.Replaced
            : row.ExpiresAt <= now ? PasswordResetReasons.Expired
            : !user.Active ? PasswordResetReasons.Inactive
            : null;
        if (refusal is not null)
        {
            return await ResetFailedAsync(user, refusal, cancellationToken);
        }

        var violations = await CheckNewPasswordAsync(user!, credential!, new ChangePasswordInput(null, string.Empty, newPassword, confirmPassword), cancellationToken);
        if (violations.Count > 0)
        {
            AddAttempt(user!.Id, user.Username, LoginResults.PasswordResetFailed, null);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return PolicyFailure(violations);
        }

        if (!await store.ClaimResetTokenAsync(row!.Id, now, cancellationToken))
        {
            return await ResetFailedAsync(user, PasswordResetReasons.AlreadyUsed, cancellationToken);
        }

        await CompleteResetAsync(user!, credential!, newPassword, cancellationToken);
        return new AuthOutcome { StatusCode = 200, Message = PasswordResetMessages.ResetDoneMessage };
    }

    private async Task RequestResetCoreAsync(string value, CancellationToken cancellationToken)
    {
        var now = Now;
        var user = await FindResetUserAsync(value, cancellationToken);
        var credential = user is null ? null : await store.GetCredentialAsync(user.Id, cancellationToken);
        var reason = user is null ? PasswordResetReasons.Unknown
            : !user.Active ? PasswordResetReasons.Inactive
            : credential is not { HasPassword: true } ? PasswordResetReasons.NoPassword
            : credential.IsLockedOut(now) ? PasswordResetReasons.Locked
            : await store.CountResetTokensSinceAsync(user.Id, now.AddHours(-1), cancellationToken) >= _reset.MaxRequestsPerHour ? PasswordResetReasons.Throttled
            : PasswordResetReasons.Sent;
        var attempted = MaskAttempt(value);
        if (reason == PasswordResetReasons.Sent)
        {
            await IssueResetTokenAsync(user!, now, cancellationToken);
        }

        AddAttempt(user?.Id, attempted, LoginResults.PasswordResetRequested, null);
        await AuditAsync(AuthAuditActions.PasswordResetRequested, reason == PasswordResetReasons.Sent ? AuditOutcomes.Succeeded : AuditOutcomes.Failed,
            reason == PasswordResetReasons.Sent ? $"Password reset link requested for '{user!.Username}'." : $"Password reset request for '{attempted}' not sent ({reason}).",
            user?.Id, null, new Dictionary<string, object?> { ["usernameAttempted"] = attempted, ["reason"] = reason }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>By username first, then by email; an address matching several users counts as unknown.</summary>
    private async Task<IdentityUser?> FindResetUserAsync(string value, CancellationToken cancellationToken)
    {
        if (value.Length is 0 or > IdentityUser.EmailMaxLength)
        {
            return null;
        }

        if (value.Length <= IdentityUser.UsernameMaxLength && await store.FindUserByUsernameAsync(IdentityUser.NormaliseUsername(value), cancellationToken) is { } byName)
        {
            return byName;
        }

        var matches = IdentityUser.NormaliseEmail(value) is { } email ? await store.FindUsersByEmailAsync(email, cancellationToken) : [];
        return matches.Count == 1 ? matches[0] : null;
    }

    private async Task IssueResetTokenAsync(IdentityUser user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var open in await store.GetOpenResetTokensAsync(user.Id, cancellationToken))
        {
            open.Invalidate(now);
        }

        var (value, hash) = RefreshTokenValues.Create();
        store.Add(new PasswordResetToken(user.Id, hash, now, TimeSpan.FromMinutes(_reset.TokenMinutes)));
        var link = $"{_reset.ResetUrl}{(_reset.ResetUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?')}token={Uri.EscapeDataString(value)}";
        var model = new Dictionary<string, string>
        {
            ["userName"] = user.DisplayName,
            ["resetLink"] = link,
            ["expiresMinutes"] = _reset.TokenMinutes.ToString(CultureInfo.InvariantCulture),
        };
        await publisher.PublishAsync(new NotificationRequestedV1(PasswordResetMessages.ResetType, [user.Id], null, model, null) { UserId = user.Id.ToString() });
    }

    private async Task CompleteResetAsync(IdentityUser user, UserCredential credential, string newPassword, CancellationToken cancellationToken)
    {
        var now = Now;
        await StoreNewPasswordAsync(user, credential, newPassword, cancellationToken);
        credential.Unlock(now);
        var revoked = 0;
        foreach (var session in await store.GetUnrevokedSessionsAsync(user.Id, cancellationToken))
        {
            if (await RevokeSessionAsync(session, SessionRevocationReasons.PasswordReset, cancellationToken))
            {
                revoked++;
            }
        }

        AddAttempt(user.Id, user.Username, LoginResults.PasswordReset, null);
        await AuditAsync(AuthAuditActions.PasswordReset, AuditOutcomes.Succeeded, $"Password of '{user.Username}' reset with an emailed link; {revoked} session(s) revoked.",
            user.Id, null, new Dictionary<string, object?> { ["sessionsRevoked"] = revoked }, cancellationToken);
        var model = new Dictionary<string, string> { ["userName"] = user.DisplayName, ["changedAt"] = now.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) };
        await publisher.PublishAsync(new NotificationRequestedV1(PasswordResetMessages.ChangedType, [user.Id], null, model, null) { UserId = user.Id.ToString() });
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<AuthOutcome> ResetFailedAsync(IdentityUser? user, string reason, CancellationToken cancellationToken)
    {
        AddAttempt(user?.Id, user?.Username ?? string.Empty, LoginResults.PasswordResetFailed, null);
        await AuditAsync(AuthAuditActions.PasswordReset, AuditOutcomes.Failed, $"Password reset refused ({reason}).", user?.Id, null,
            new Dictionary<string, object?> { ["reason"] = reason }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return AuthOutcome.Fail(400, PasswordResetMessages.InvalidTokenCode, PasswordResetMessages.InvalidTokenMessage);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A forgot-password request failed; the caller got the usual answer.")]
    private static partial void LogResetRequestFailed(ILogger logger, Exception exception);

    /// <summary>The typed value for history and audit: usernames as typed (lower-case), email addresses masked.</summary>
    private static string MaskAttempt(string value)
    {
        var lower = value.ToLowerInvariant();
        var at = lower.IndexOf('@', StringComparison.Ordinal);
        var masked = at > 0 ? $"{lower[0]}***{lower[at..]}" : lower;
        return masked.Length <= LoginAttempt.UsernameMaxLength ? masked : masked[..LoginAttempt.UsernameMaxLength];
    }
}
