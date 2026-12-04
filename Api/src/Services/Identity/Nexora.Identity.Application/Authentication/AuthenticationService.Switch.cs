using Microsoft.Extensions.DependencyInjection;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Identity.Domain.Sessions;

namespace Nexora.Identity.Application.Authentication;

public sealed partial class AuthenticationService
{
    public const string OrganizationNotAssignedCode = "ORGANIZATION_NOT_ASSIGNED";

    /// <summary>
    /// Organisation switch (IdentityAndAuthentication.md §1.12). The bearer token identifies the user and session; the
    /// refresh cookie must belong to that same session. The organisation must be in Identity's local copy of the user's
    /// assignments (no remote call). Only the current session changes (Q4). The refresh token is rotated with the same
    /// reuse protection as <see cref="RefreshAsync"/> and a new access token carries the new <c>org</c>.
    /// </summary>
    public async Task<AuthOutcome> SwitchOrganizationAsync(AuthenticatedCaller caller, string? refreshToken, Guid organizationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken)
            || await store.FindRefreshTokenAsync(RefreshTokenValues.Hash(refreshToken), cancellationToken) is not { } token
            || token.SessionId != caller.SessionId)
        {
            return AuthOutcome.SessionExpired();
        }

        if (token.IsConsumed)
        {
            return await HandleReuseAsync(token.SessionId, cancellationToken);
        }

        var now = Now;
        var session = await store.GetSessionAsync(token.SessionId, cancellationToken);
        var user = await store.GetUserAsync(caller.UserId, cancellationToken);
        if (!token.IsUsable(now) || session is null || session.UserId != caller.UserId || !session.IsActive(now) || user is not { Active: true })
        {
            return AuthOutcome.SessionExpired();
        }

        if (!user.IsAssignedTo(organizationId))
        {
            return AuthOutcome.Fail(403, OrganizationNotAssignedCode, "You are not assigned to this organisation.");
        }

        var previous = session.ActiveOrganizationId;
        session.ActivateOrganization(organizationId);
        var (value, hash) = RefreshTokenValues.Create();
        var successor = RefreshToken.Issue(session.Id, hash, now, session.Extend(now, _settings.SessionIdleLifetime));
        token.ConsumeFor(successor, now);
        store.Add(successor);
        await AuditAsync(
            "auth.organization.switched",
            AuditOutcomes.Succeeded,
            $"User '{user.Username}' switched the active organisation.",
            user.Id,
            organizationId,
            new Dictionary<string, object?> { ["sessionId"] = session.Id, ["previousOrganizationId"] = previous, ["organizationId"] = organizationId },
            cancellationToken);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConflictException)
        {
            // The token was used concurrently (refresh or another switch): reuse (§1.5). The reuse is recorded in a new
            // scope (own DbContext and outbox), so the switch audit record queued above is discarded with this scope
            // instead of being sent with the reuse transaction.
            await using var scope = scopeFactory.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AuthenticationService>().HandleReuseAsync(session.Id, cancellationToken);
        }

        var access = tokens.Issue(user, session, now);
        return AuthOutcome.Ok(new SignIn(access.Token, access.ExpiresIn, value, successor.ExpiresAt));
    }
}
