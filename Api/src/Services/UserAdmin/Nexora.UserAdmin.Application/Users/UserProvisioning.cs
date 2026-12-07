using FluentValidation;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Identity;
using Nexora.Contracts.IntegrationEvents.Users;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Users;

/// <summary>
/// Seeds the initial administrator (UserManagement.md §1.5): assigned to <see cref="OrganizationCode"/> (an active
/// financial entity). Publishes <c>UserCreatedV1</c> (Identity provisions it and sets the initial temporary password
/// from its own secret) and an audit record in the same transaction. No-op when a bootstrap user already exists.
/// The System Administrator role is granted when roles exist (Sprint 4).
/// </summary>
public sealed record CreateBootstrapAdministrator(string Username, string Email, string FirstName, string LastName, string OrganizationCode);

public sealed class CreateBootstrapAdministratorValidator : AbstractValidator<CreateBootstrapAdministrator>
{
    public CreateBootstrapAdministratorValidator()
    {
        RuleFor(c => c.Username).NotEmpty().MaximumLength(User.UsernameMaxLength);
        RuleFor(c => c.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress();
        RuleFor(c => c.FirstName).NotEmpty().MaximumLength(User.NamePartMaxLength);
        RuleFor(c => c.LastName).NotEmpty().MaximumLength(User.NamePartMaxLength);
        RuleFor(c => c.OrganizationCode).NotEmpty().MaximumLength(OrganizationRules.CodeMaxLength);
    }
}

public static class CreateBootstrapAdministratorHandler
{
    /// <returns>The new user id, or <c>null</c> when a bootstrap user already exists.</returns>
    public static async Task<Guid?> Handle(
        CreateBootstrapAdministrator command,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        if (await users.BootstrapUserExistsAsync(cancellationToken))
        {
            return null;
        }

        var organization = await organizations.FindByCodeAsync(OrganizationRules.NormaliseCode(command.OrganizationCode), cancellationToken);
        if (organization is null || !organization.Active || !organization.IsFinancialEntity)
        {
            RuleViolations.ThrowIfAny([RuleViolations.Violation(
                "user.bootstrap_organization_invalid",
                "organizationCode",
                $"Bootstrap organisation '{command.OrganizationCode}' must be an existing, active financial entity.")]);
        }

        var username = command.Username.Trim().ToLowerInvariant();
        if (await users.UsernameExistsAsync(username, cancellationToken))
        {
            throw new ConflictException("user.username_duplicate", $"Username '{username}' is already taken.");
        }

        if (await users.EmailExistsAsync(command.Email.Trim(), cancellationToken))
        {
            throw new ConflictException("user.email_duplicate", "The email address is already used by another user.");
        }

        var user = User.Create(username, command.Email, command.FirstName, command.LastName, [organization!.Id], organization.Id, systemDefined: true);
        users.Add(user);

        await publisher.PublishAsync(new UserCreatedV1(
            user.Id, user.Username, user.Email, user.FirstName, user.LastName, user.DisplayName,
            user.DefaultOrganizationId, user.Organizations.Select(o => o.OrganizationId).ToList(), IsBootstrap: true)
        {
            OrganizationId = organization.Id,
        });
        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.UserAdministration,
                Action = "admin.user.created",
                Summary = $"Bootstrap administrator '{user.Username}' created.",
                EntityType = "User",
                EntityId = user.Id.ToString(),
                NewValues = new Dictionary<string, object?>
                {
                    ["username"] = user.Username,
                    ["email"] = user.Email,
                    ["firstName"] = user.FirstName,
                    ["lastName"] = user.LastName,
                    ["active"] = user.Active,
                    ["defaultOrganizationId"] = user.DefaultOrganizationId,
                    ["organizationIds"] = user.Organizations.Select(o => o.OrganizationId).ToList(),
                    ["systemDefined"] = true,
                },
                OrganizationId = organization.Id,
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return user.Id;
    }
}

/// <summary>
/// Announces active users whose identity is still <c>Pending</c> again with <c>UserCreatedV1</c>. A creation event
/// is lost when it is published before the Identity Service has declared its queue (first deployment, or Identity
/// added after users existed); this closes that gap. Identity's consumer is idempotent and answers with
/// <c>UserIdentityProvisionedV1</c>, which ends the repetition. Never carries a password.
/// </summary>
/// <param name="Limit">Maximum number of users announced per run.</param>
public sealed record RepublishPendingIdentities(int Limit = 100);

public static class RepublishPendingIdentitiesHandler
{
    /// <returns>The number of users announced.</returns>
    public static async Task<int> Handle(
        RepublishPendingIdentities command,
        IUserRepository users,
        IIntegrationEventPublisher publisher,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var pending = await users.ListPendingIdentityAsync(command.Limit, cancellationToken);
        foreach (var user in pending)
        {
            var organizationIds = user.Organizations.Select(o => o.OrganizationId).ToList();
            await publisher.PublishAsync(new UserCreatedV1(
                user.Id, user.Username, user.Email, user.FirstName, user.LastName, user.DisplayName,
                user.DefaultOrganizationId, organizationIds, IsBootstrap: user.SystemDefined, IsTemporarySetup: user.TemporarySetup)
            {
                OrganizationId = user.DefaultOrganizationId,
            });
        }

        if (pending.Count > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return pending.Count;
    }
}

/// <summary>Whether a user is assigned to an organisation (gRPC <c>IsUserAssigned</c>).</summary>
public sealed record IsUserAssigned(Guid UserId, Guid OrganizationId);

public static class IsUserAssignedHandler
{
    /// <summary>True only for an active user assigned to an active financial-entity organisation.</summary>
    public static async Task<bool> Handle(IsUserAssigned query, IUserRepository users, IOrganizationLookup organizations, CancellationToken cancellationToken)
    {
        var organization = await organizations.FindByIdAsync(query.OrganizationId, cancellationToken);
        return organization is { Active: true, IsFinancialEntity: true }
            && await users.IsAssignedAsync(query.UserId, query.OrganizationId, cancellationToken);
    }
}

/// <summary>Identity created the credential record: <c>identity_status = Provisioned</c>. Idempotent.</summary>
public sealed partial class UserIdentityProvisionedHandler(
    IUserRepository users,
    IProcessedEventStore processedEvents,
    IUnitOfWork unitOfWork,
    ILogger<UserIdentityProvisionedHandler> logger)
{
    public const string ConsumerName = "useradmin.identity-provisioned";

    public async Task Handle(UserIdentityProvisionedV1 provisioned, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(provisioned.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var user = await users.GetAsync(provisioned.TargetUserId, cancellationToken);
        if (user is null)
        {
            LogUnknownUser(logger, provisioned.TargetUserId, provisioned.EventId);
        }
        else
        {
            user.MarkProvisioned();
        }

        processedEvents.MarkProcessed(provisioned.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "UserIdentityProvisionedV1 {IntegrationEventId} refers to unknown user {UserId}.")]
    private static partial void LogUnknownUser(ILogger logger, Guid userId, Guid integrationEventId);
}

/// <summary>Keeps the <c>last_login_at</c> projection from Identity's <c>UserLoginRecordedV1</c>. Idempotent.</summary>
public sealed class UserLoginRecordedHandler(IUserRepository users, IProcessedEventStore processedEvents, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "useradmin.login-recorded";

    public async Task Handle(UserLoginRecordedV1 recorded, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(recorded.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var user = await users.GetAsync(recorded.TargetUserId, cancellationToken);
        user?.RecordLogin(recorded.LoggedInAt);
        processedEvents.MarkProcessed(recorded.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
