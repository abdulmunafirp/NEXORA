using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Identity;
using Nexora.Contracts.IntegrationEvents.Users;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Application.Provisioning;

/// <summary>
/// <c>UserCreatedV1</c> → the local user copy and an empty credential record (§1.9), then
/// <c>UserIdentityProvisionedV1</c>. For the bootstrap administrator the initial temporary password comes from the
/// Identity Service's own secret <c>Bootstrap:AdminInitialPassword</c>; for the temporary first-time setup account
/// from <c>Bootstrap:SetupAccountInitialPassword</c> (TemporarySetupAccount.md). Idempotent: a user that already exists is
/// announced as provisioned again (User Administration ignores the repeat) and nothing else changes.
/// </summary>
public sealed partial class UserCreatedHandler(
    IIdentityStore store,
    IPasswordHashing hashing,
    IProcessedEventStore processedEvents,
    IIntegrationEventPublisher publisher,
    IUnitOfWork unitOfWork,
    IOptions<BootstrapPasswordOptions> bootstrap,
    TimeProvider timeProvider,
    ILogger<UserCreatedHandler> logger)
{
    public const string ConsumerName = "identity.user-created";

    public async Task Handle(UserCreatedV1 created, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(created.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        if (await store.GetUserAsync(created.TargetUserId, cancellationToken) is null)
        {
            var user = IdentityUser.Create(created.TargetUserId, created.Username, created.DisplayName, created.DefaultOrganizationId, created.OrganizationIds, created.IsTemporarySetup);
            user.SetEmail(created.Email); // Phase 3 C8: password reset by email
            var credential = UserCredential.CreateFor(user.Id);
            if (created.IsBootstrap)
            {
                SetBootstrapPassword(user, credential);
            }
            else if (created.IsTemporarySetup)
            {
                SetSetupAccountPassword(user, credential);
            }

            store.Add(user);
            store.Add(credential);
            LogProvisioned(logger, user.Username, user.Id);
        }

        await publisher.PublishAsync(new UserIdentityProvisionedV1(created.TargetUserId)
        {
            CorrelationId = created.CorrelationId,
            OrganizationId = created.OrganizationId,
        });
        processedEvents.MarkProcessed(created.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private void SetBootstrapPassword(IdentityUser user, UserCredential credential)
    {
        var initial = bootstrap.Value.AdminInitialPassword;
        if (string.IsNullOrEmpty(initial))
        {
            // Provisioned without a password: login answers AUTH_FAILED (PasswordNotSet) until one is set.
            LogBootstrapPasswordMissing(logger, user.Username);
            return;
        }

        credential.SetTemporaryPassword(hashing.Hash(user.Id, initial), timeProvider.GetUtcNow());
    }

    private void SetSetupAccountPassword(IdentityUser user, UserCredential credential)
    {
        var initial = bootstrap.Value.SetupAccountInitialPassword;
        if (string.IsNullOrEmpty(initial))
        {
            // Provisioned without a password: login answers AUTH_FAILED (PasswordNotSet) until one is set.
            LogSetupPasswordMissing(logger, user.Username);
            return;
        }

        credential.SetTemporaryPassword(hashing.Hash(user.Id, initial), timeProvider.GetUtcNow());
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Bootstrap:SetupAccountInitialPassword is not configured; temporary setup account {Username} has no password and cannot log in.")]
    private static partial void LogSetupPasswordMissing(ILogger logger, string username);

    [LoggerMessage(Level = LogLevel.Information, Message = "Identity provisioned for user {Username} ({UserId}).")]
    private static partial void LogProvisioned(ILogger logger, string username, Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Bootstrap:AdminInitialPassword is not configured; bootstrap administrator {Username} has no password and cannot log in.")]
    private static partial void LogBootstrapPasswordMissing(ILogger logger, string username);
}

/// <summary>
/// <c>UserUpdatedV1</c> → display name and organisation assignments (§1.9). A session whose active organisation was
/// removed switches to the user's login organisation (effective at the next refresh); without any assignment the
/// session is revoked.
/// </summary>
public sealed class UserUpdatedHandler(IIdentityStore store, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public const string ConsumerName = "identity.user-updated";

    public async Task Handle(UserUpdatedV1 updated, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(updated.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var user = await ProvisioningGuard.RequireUserAsync(store, updated.TargetUserId, nameof(UserUpdatedV1), cancellationToken);
        user.UpdateProfile(updated.DisplayName, updated.DefaultOrganizationId, updated.OrganizationIds);
        user.SetEmail(updated.Email);
        var now = timeProvider.GetUtcNow();
        foreach (var session in await store.GetUnrevokedSessionsAsync(user.Id, cancellationToken))
        {
            if (user.IsAssignedTo(session.ActiveOrganizationId))
            {
                continue;
            }

            if (user.LoginOrganization() is { } fallback)
            {
                session.ActivateOrganization(fallback);
            }
            else
            {
                await ProvisioningGuard.RevokeAsync(store, session, SessionRevocationReasons.AdminRevoked, now, cancellationToken);
            }
        }

        processedEvents.MarkProcessed(updated.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary><c>UserDeactivatedV1</c> → inactive, every session revoked and audited (§1.9).</summary>
public sealed class UserDeactivatedHandler(
    IIdentityStore store,
    IProcessedEventStore processedEvents,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public const string ConsumerName = "identity.user-deactivated";

    public async Task Handle(UserDeactivatedV1 deactivated, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(deactivated.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var user = await ProvisioningGuard.RequireUserAsync(store, deactivated.TargetUserId, nameof(UserDeactivatedV1), cancellationToken);
        user.Deactivate();
        var now = timeProvider.GetUtcNow();
        var revoked = 0;
        foreach (var session in await store.GetUnrevokedSessionsAsync(user.Id, cancellationToken))
        {
            revoked += await ProvisioningGuard.RevokeAsync(store, session, SessionRevocationReasons.UserDeactivated, now, cancellationToken) ? 1 : 0;
        }

        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Security,
                Action = "auth.sessions.revoked",
                Summary = $"User '{user.Username}' deactivated; {revoked} session(s) revoked.",
                EntityType = "User",
                EntityId = user.Id.ToString(),
                UserId = deactivated.UserId,
                OrganizationId = deactivated.OrganizationId,
                Metadata = new Dictionary<string, object?> { ["reason"] = SessionRevocationReasons.UserDeactivated, ["revokedSessions"] = revoked },
            },
            cancellationToken);
        processedEvents.MarkProcessed(deactivated.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary><c>UserReactivatedV1</c> → active again (§1.9). Revoked sessions stay revoked.</summary>
public sealed class UserReactivatedHandler(IIdentityStore store, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "identity.user-reactivated";

    public async Task Handle(UserReactivatedV1 reactivated, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(reactivated.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var user = await ProvisioningGuard.RequireUserAsync(store, reactivated.TargetUserId, nameof(UserReactivatedV1), cancellationToken);
        user.Reactivate();
        processedEvents.MarkProcessed(reactivated.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// <c>UserRemovedV1</c> → the user is deleted with credential, password history, sessions, refresh and reset tokens and
/// login attempts (database cascade). Sent only for the temporary first-time setup account (TemporarySetupAccount.md,
/// decision D1). Audited. Idempotent: an unknown user (never provisioned, or already removed) only marks the event.
/// </summary>
public sealed partial class UserRemovedHandler(
    IIdentityStore store,
    IProcessedEventStore processedEvents,
    IAuditPublisher audit,
    IUnitOfWork unitOfWork,
    ILogger<UserRemovedHandler> logger)
{
    public const string ConsumerName = "identity.user-removed";

    public async Task Handle(UserRemovedV1 removed, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(removed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        if (await store.GetUserAsync(removed.TargetUserId, cancellationToken) is { } user)
        {
            store.Remove(user);
            await audit.RecordAsync(
                new AuditEntry
                {
                    Category = AuditCategories.Security,
                    Action = "auth.user.removed",
                    Summary = $"Identity of '{user.Username}' removed with its credential and sessions.",
                    EntityType = "User",
                    EntityId = user.Id.ToString(),
                    UserId = removed.UserId,
                    OrganizationId = removed.OrganizationId,
                    Metadata = new Dictionary<string, object?> { ["temporarySetup"] = user.TemporarySetup },
                },
                cancellationToken);
            LogRemoved(logger, user.Username, user.Id);
        }

        processedEvents.MarkProcessed(removed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Identity removed for user {Username} ({UserId}).")]
    private static partial void LogRemoved(ILogger logger, string username, Guid userId);
}

/// <summary>Shared steps of the provisioning consumers.</summary>
public static class ProvisioningGuard
{
    /// <summary>
    /// Loads the user or throws a (retried) error: a change can arrive before the creation event because every event
    /// type has its own queue. Retries, then dead letter and replay apply (§1.9, F7).
    /// </summary>
    public static async Task<IdentityUser> RequireUserAsync(IIdentityStore store, Guid userId, string eventName, CancellationToken cancellationToken) =>
        await store.GetUserAsync(userId, cancellationToken)
        ?? throw new InvalidOperationException($"{eventName} for user {userId} arrived before the user was provisioned.");

    /// <summary>Revokes a session and all its refresh tokens. Returns <c>false</c> when it was already revoked.</summary>
    public static async Task<bool> RevokeAsync(IIdentityStore store, UserSession session, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var token in await store.GetUnrevokedTokensAsync(session.Id, cancellationToken))
        {
            token.Revoke(now);
        }

        return session.Revoke(now, reason);
    }
}
