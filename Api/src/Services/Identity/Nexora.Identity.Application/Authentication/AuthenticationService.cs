using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.Contracts.IntegrationEvents.Identity;
using Nexora.Identity.Domain.LoginHistory;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Application.Authentication;

/// <summary>The caller of an authenticated (voluntary) password change, from the validated access token.</summary>
/// <param name="UserId">Token <c>sub</c>.</param>
/// <param name="SessionId">Token <c>sid</c>.</param>
public sealed record AuthenticatedCaller(Guid UserId, Guid SessionId);

/// <summary>
/// Change-password input. <see cref="Username"/> and <see cref="RememberMe"/> are used only in the forced
/// (unauthenticated) flow, which signs the user in.
/// </summary>
public sealed record ChangePasswordInput(string? Username, string CurrentPassword, string NewPassword, string ConfirmPassword, bool RememberMe = false);

/// <summary>
/// Login, refresh, logout and change password (IdentityAndAuthentication.md §1.4–§1.8). Called directly by the API
/// layer, never through the message bus, so plain passwords only exist in the request being processed and can never
/// be serialised or logged as a message. Every outcome writes the login history and the security audit record in
/// the same transaction (outbox) as the state change.
/// </summary>
public sealed partial class AuthenticationService(
    IIdentityStore store,
    IPasswordHashing hashing,
    IAccessTokenIssuer tokens,
    IClientContext client,
    IAuditPublisher audit,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    IOptions<IdentityOptions> options,
    TimeProvider timeProvider,
    IServiceScopeFactory scopeFactory,
    IOptions<PasswordResetOptions> resetOptions,
    ILogger<AuthenticationService> logger)
{
    private readonly IdentityOptions _settings = options.Value;

    private readonly PasswordResetOptions _reset = resetOptions.Value;

    private DateTimeOffset Now => timeProvider.GetUtcNow();

    /// <summary>Forms login (§1.4). <paramref name="rememberMe"/> starts a session with the longer lifetimes (§1.5).</summary>
    public async Task<AuthOutcome> LoginAsync(string username, string password, bool rememberMe, CancellationToken cancellationToken)
    {
        var name = IdentityUser.NormaliseUsername(username);
        var check = await CheckCredentialsAsync(name, password, cancellationToken);
        if (check.Failure is { } failure)
        {
            return failure;
        }

        var (user, credential) = (check.User!, check.Credential!);
        if (credential.MustChangePassword)
        {
            AddAttempt(user.Id, name, LoginResults.PasswordChangeRequired, null);
            await AuditAsync(AuthAuditActions.LoginFailed, AuditOutcomes.Failed, $"Login of '{name}' requires a password change.", user.Id, user.LoginOrganization(), Reason(name, LoginResults.PasswordChangeRequired), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return AuthOutcome.Fail(403, AuthErrors.PasswordChangeRequired, AuthErrors.PasswordChangeRequiredMessage);
        }

        return await CompleteSignInAsync(user, name, rememberMe, cancellationToken);
    }

    /// <summary>Refresh-token rotation with reuse detection (§1.5).</summary>
    public async Task<AuthOutcome> RefreshAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken)
            || await store.FindRefreshTokenAsync(RefreshTokenValues.Hash(refreshToken), cancellationToken) is not { } token)
        {
            return AuthOutcome.SessionExpired();
        }

        if (token.IsConsumed)
        {
            return await HandleReuseAsync(token.SessionId, cancellationToken);
        }

        var now = Now;
        var session = await store.GetSessionAsync(token.SessionId, cancellationToken);
        var user = session is null ? null : await store.GetUserAsync(session.UserId, cancellationToken);
        if (!token.IsUsable(now) || session is null || !session.IsActive(now) || user is not { Active: true })
        {
            return AuthOutcome.SessionExpired();
        }

        var (value, hash) = RefreshTokenValues.Create();
        var successor = RefreshToken.Issue(session.Id, hash, now, session.Extend(now, IdleLifetimeOf(session)));
        token.ConsumeFor(successor, now);
        store.Add(successor);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConflictException)
        {
            // The same token was exchanged concurrently by another request: that is reuse (§1.5).
            store.DiscardChanges();
            return await HandleReuseAsync(session.Id, cancellationToken);
        }

        var access = tokens.Issue(user, session, now);
        return AuthOutcome.Ok(new SignIn(access.Token, access.ExpiresIn, value, successor.ExpiresAt));
    }

    /// <summary>Logout (§1.6): always 204, the cookie is always cleared.</summary>
    public async Task<AuthOutcome> LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken)
            || await store.FindRefreshTokenAsync(RefreshTokenValues.Hash(refreshToken), cancellationToken) is not { } token
            || await store.GetSessionAsync(token.SessionId, cancellationToken) is not { RevokedAt: null } session)
        {
            return AuthOutcome.NoContent(clearCookie: true);
        }

        var user = await store.GetUserAsync(session.UserId, cancellationToken);
        await RevokeSessionAsync(session, SessionRevocationReasons.Logout, cancellationToken);
        AddAttempt(session.UserId, user?.Username ?? string.Empty, LoginResults.LoggedOut, session.Id);
        await AuditAsync(AuthAuditActions.Logout, AuditOutcomes.Succeeded, $"User '{user?.Username}' logged out.", session.UserId, session.ActiveOrganizationId, new Dictionary<string, object?> { ["sessionId"] = session.Id }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return AuthOutcome.NoContent(clearCookie: true);
    }

    /// <summary>A refresh, logout or organisation switch without the CSRF header or from a foreign origin (§1.5).</summary>
    public async Task RecordCsrfRejectionAsync(string endpoint, string? origin, CancellationToken cancellationToken)
    {
        await AuditAsync(
            AuthAuditActions.CsrfRejected,
            AuditOutcomes.Denied,
            $"Request to {endpoint} rejected: missing CSRF header or origin not allowed.",
            null,
            null,
            new Dictionary<string, object?> { ["endpoint"] = endpoint, ["origin"] = origin },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The refresh token was presented again: revoke the whole session (§1.5).</summary>
    private async Task<AuthOutcome> HandleReuseAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await store.GetSessionAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return AuthOutcome.SessionExpired();
        }

        var user = await store.GetUserAsync(session.UserId, cancellationToken);
        await RevokeSessionAsync(session, SessionRevocationReasons.RefreshReuse, cancellationToken);
        AddAttempt(session.UserId, user?.Username ?? string.Empty, LoginResults.RefreshReuseDetected, session.Id);
        await AuditAsync(AuthAuditActions.RefreshReuseDetected, AuditOutcomes.Denied, $"Refresh token reuse detected for '{user?.Username}'; the session was revoked.", session.UserId, session.ActiveOrganizationId, new Dictionary<string, object?> { ["sessionId"] = session.Id }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return AuthOutcome.SessionExpired();
    }

    /// <summary>
    /// Creates the session and the first refresh token, records the successful login and signs the access token
    /// (§1.4 step 4). Fails with <c>NoOrganization</c> when the user has no assigned organisation – except the temporary
    /// first-time setup account while it has none (TemporarySetupAccount.md): it gets a setup session (organisation
    /// <see cref="Guid.Empty"/>, token without <c>org</c>, with <c>nexora_setup</c>) that only the setup API accepts.
    /// </summary>
    private async Task<AuthOutcome> CompleteSignInAsync(IdentityUser user, string attemptedName, bool rememberMe, CancellationToken cancellationToken)
    {
        Guid organizationId;
        if (user.LoginOrganization() is { } assigned)
        {
            organizationId = assigned;
        }
        else if (user.InSetup)
        {
            organizationId = Guid.Empty;
        }
        else
        {
            return await RecordFailureAsync(user.Id, attemptedName, LoginResults.NoOrganization, AuthAuditActions.LoginFailed, null, cancellationToken);
        }

        var setupSession = organizationId == Guid.Empty;
        Guid? auditOrganizationId = setupSession ? null : organizationId;
        var remembered = rememberMe && !setupSession; // the setup account always gets the standard, short session
        var now = Now;
        var session = UserSession.Start(
            user.Id,
            organizationId,
            now,
            remembered ? _settings.RememberedSessionIdleLifetime : _settings.SessionIdleLifetime,
            remembered ? _settings.RememberedSessionAbsoluteLifetime : _settings.SessionAbsoluteLifetime,
            client.ClientIp,
            client.UserAgent);
        var (value, hash) = RefreshTokenValues.Create();
        var refresh = RefreshToken.Issue(session.Id, hash, now, session.IdleExpiresAt);
        store.Add(session);
        store.Add(refresh);
        user.RecordLogin(now);
        AddAttempt(user.Id, attemptedName, LoginResults.Succeeded, session.Id);
        var metadata = new Dictionary<string, object?> { ["sessionId"] = session.Id };
        if (setupSession)
        {
            metadata["setupSession"] = true;
        }

        if (remembered)
        {
            metadata["rememberMe"] = true;
        }

        await AuditAsync(AuthAuditActions.LoginSucceeded, AuditOutcomes.Succeeded, $"User '{user.Username}' logged in.", user.Id, auditOrganizationId, metadata, cancellationToken);
        await publisher.PublishAsync(new UserLoginRecordedV1(user.Id, now) { UserId = user.Id.ToString(), OrganizationId = auditOrganizationId });
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var access = tokens.Issue(user, session, now);
        return AuthOutcome.Ok(new SignIn(access.Token, access.ExpiresIn, value, refresh.ExpiresAt));
    }

    /// <summary>The idle window a refresh gives this session: the longer one for a "Remember me" sign-in (§1.5).</summary>
    private TimeSpan IdleLifetimeOf(UserSession session) =>
        session.IsRemembered(_settings.SessionAbsoluteLifetime) ? _settings.RememberedSessionIdleLifetime : _settings.SessionIdleLifetime;

    /// <summary>Revokes the session and every refresh token in it.</summary>
    private async Task<bool> RevokeSessionAsync(UserSession session, string reason, CancellationToken cancellationToken)
    {
        var now = Now;
        foreach (var token in await store.GetUnrevokedTokensAsync(session.Id, cancellationToken))
        {
            token.Revoke(now);
        }

        return session.Revoke(now, reason);
    }

    private async Task<AuthOutcome> RecordFailureAsync(Guid? userId, string attemptedName, string result, string action, Guid? organizationId, CancellationToken cancellationToken)
    {
        AddAttempt(userId, attemptedName, result, null);
        var summary = action == AuthAuditActions.AccountLocked
            ? $"Account '{attemptedName}' locked after repeated failed logins."
            : $"Failed login for '{attemptedName}'.";
        await AuditAsync(action, AuditOutcomes.Failed, summary, userId, organizationId, Reason(attemptedName, result), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return AuthOutcome.AuthFailed();
    }

    private void AddAttempt(Guid? userId, string attemptedName, string result, Guid? sessionId) =>
        store.Add(LoginAttempt.Record(userId, attemptedName, result, sessionId, client.ClientIp, client.UserAgent, client.CorrelationId, Now));

    private ValueTask AuditAsync(string action, string outcome, string summary, Guid? userId, Guid? organizationId, IReadOnlyDictionary<string, object?>? metadata, CancellationToken cancellationToken) =>
        audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Security,
                Action = action,
                Outcome = outcome,
                Summary = summary,
                EntityType = userId is null ? null : "User",
                EntityId = userId?.ToString(),
                UserId = userId?.ToString(),
                OrganizationId = organizationId,
                Metadata = metadata,
            },
            cancellationToken);

    private static Dictionary<string, object?> Reason(string attemptedName, string result) =>
        new() { ["usernameAttempted"] = attemptedName, ["result"] = result };

    private static AuthOutcome PolicyFailure(IEnumerable<PasswordRuleViolation> violations) =>
        AuthOutcome.Fail(
            400,
            AuthErrors.PasswordPolicy,
            AuthErrors.PasswordPolicyMessage,
            errors: violations.Select(v => new ApiError(v.Code, v.Message, "newPassword"))
                .Prepend(new ApiError(AuthErrors.PasswordPolicy, AuthErrors.PasswordPolicyMessage, "newPassword"))
                .ToList());
}
