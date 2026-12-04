using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Users;
using Nexora.UserAdmin.Application.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Users;

/// <summary>Creates a user (UserManagement.md §1.1 step 1). Identity provisions the credential record from <c>UserCreatedV1</c>.</summary>
public sealed record CreateUser(
    string Username,
    string Email,
    string FirstName,
    string LastName,
    string? Phone,
    IReadOnlyList<Guid> OrganizationIds,
    Guid DefaultOrganizationId);

/// <summary>Edits email, names, phone and the default organisation. The username is immutable (Q8).</summary>
public sealed record UpdateUser(Guid Id, string Email, string FirstName, string LastName, string? Phone, Guid DefaultOrganizationId, uint RowVersion);

/// <summary>Replaces the organisation assignments and the default (UserManagement.md §1.2).</summary>
public sealed record ReplaceUserOrganizations(Guid Id, IReadOnlyList<Guid> OrganizationIds, Guid DefaultOrganizationId, uint RowVersion);

/// <summary>Deactivates a user; Identity revokes every session (UserManagement.md §1.3).</summary>
public sealed record DeactivateUser(Guid Id, string Reason, uint RowVersion);

/// <summary>Reactivates a user; assignments are kept.</summary>
public sealed record ReactivateUser(Guid Id, uint RowVersion);

/// <summary>The signed-in user edits their own names and phone (<c>PUT /api/v1/me</c>).</summary>
public sealed record UpdateMyProfile(string FirstName, string LastName, string? Phone, uint RowVersion);

public sealed class CreateUserValidator : AbstractValidator<CreateUser>
{
    public CreateUserValidator()
    {
        RuleFor(c => c.Username).NotEmpty()
            .Must(u => UserRules.IsValidUsername(u)).WithErrorCode("user.username_invalid")
            .WithMessage("Username must be 3-100 characters: letters, digits, '.', '_' or '-'.");
        UserRules.Profile(this, c => c.Email, c => c.FirstName, c => c.LastName, c => c.Phone);
        UserRules.Assignments(this, c => c.OrganizationIds, c => c.DefaultOrganizationId);
    }
}

public sealed class UpdateUserValidator : AbstractValidator<UpdateUser>
{
    public UpdateUserValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.DefaultOrganizationId).NotEmpty();
        UserRules.Profile(this, c => c.Email, c => c.FirstName, c => c.LastName, c => c.Phone);
    }
}

public sealed class ReplaceUserOrganizationsValidator : AbstractValidator<ReplaceUserOrganizations>
{
    public ReplaceUserOrganizationsValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        UserRules.Assignments(this, c => c.OrganizationIds, c => c.DefaultOrganizationId);
    }
}

public sealed class DeactivateUserValidator : AbstractValidator<DeactivateUser>
{
    public DeactivateUserValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty()
            .Must(r => r.Trim().Length is >= User.DeactivationReasonMinLength and <= User.DeactivationReasonMaxLength)
            .WithErrorCode("user.deactivation_reason_invalid")
            .WithMessage($"A reason of {User.DeactivationReasonMinLength}-{User.DeactivationReasonMaxLength} characters is required.");
    }
}

public sealed class ReactivateUserValidator : AbstractValidator<ReactivateUser>
{
    public ReactivateUserValidator() => RuleFor(c => c.Id).NotEmpty();
}

public sealed class UpdateMyProfileValidator : AbstractValidator<UpdateMyProfile>
{
    public UpdateMyProfileValidator()
    {
        RuleFor(c => c.FirstName).NotEmpty().MaximumLength(User.NamePartMaxLength);
        RuleFor(c => c.LastName).NotEmpty().MaximumLength(User.NamePartMaxLength);
        RuleFor(c => c.Phone).MaximumLength(User.PhoneMaxLength);
    }
}

public static class CreateUserHandler
{
    public static async Task<UserDto> Handle(
        CreateUser command,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        await UserRules.CheckAssignmentsAsync(organizations, command.OrganizationIds, cancellationToken);
        var username = command.Username.Trim().ToLowerInvariant();
        if (await users.UsernameExistsAsync(username, cancellationToken))
        {
            throw new ConflictException("user.username_duplicate", $"Username '{username}' is already taken.");
        }

        if (await users.EmailExistsAsync(command.Email.Trim(), cancellationToken))
        {
            throw new ConflictException("user.email_duplicate", "The email address is already used by another user.");
        }

        var user = User.Create(username, command.Email, command.FirstName, command.LastName, command.OrganizationIds, command.DefaultOrganizationId, systemDefined: false);
        user.UpdateOwnProfile(command.FirstName, command.LastName, command.Phone);
        users.Add(user);

        await publisher.PublishAsync(new UserCreatedV1(
            user.Id, user.Username, user.Email, user.FirstName, user.LastName, user.DisplayName,
            user.DefaultOrganizationId, UserMapping.OrganizationIds(user), IsBootstrap: false)
        {
            UserId = currentUser.UserId,
            OrganizationId = currentUser.OrganizationId,
        });
        var created = UserMapping.Snapshot(user);
        created["organizationIds"] = UserMapping.OrganizationIds(user);
        await audit.RecordAsync(UserRules.Audit("admin.user.created", $"User '{user.Username}' created.", user, null, created), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await UserMapping.ToDtoAsync(user, organizations, cancellationToken);
    }
}

public static class UpdateUserHandler
{
    public static async Task<UserDto> Handle(
        UpdateUser command,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(command.Id, cancellationToken) ?? throw new NotFoundException("User", command.Id);
        UserRules.ExpectVersion(users, user, command.RowVersion);
        if (user.Organizations.All(o => o.OrganizationId != command.DefaultOrganizationId))
        {
            RuleViolations.ThrowIfAny([RuleViolations.Violation("user.default_organization_not_assigned", "defaultOrganizationId", "The default organisation must be one of the user's organisations.")]);
        }

        if (await users.EmailExistsAsync(command.Email.Trim(), cancellationToken, user.Id))
        {
            throw new ConflictException("user.email_duplicate", "The email address is already used by another user.");
        }

        var before = UserMapping.Snapshot(user);
        user.UpdateProfile(command.Email, command.FirstName, command.LastName, command.Phone, command.DefaultOrganizationId);
        var (previous, current) = AuditChanges.Diff(before, UserMapping.Snapshot(user));
        if (current is { Count: > 0 })
        {
            await publisher.PublishAsync(UserMapping.UpdatedEvent(user) with { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
            await audit.RecordAsync(UserRules.Audit("admin.user.updated", $"User '{user.Username}' updated ({string.Join(", ", current.Keys)}).", user, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await UserMapping.ToDtoAsync(user, organizations, cancellationToken);
    }
}

public static class ReplaceUserOrganizationsHandler
{
    public static async Task<UserDto> Handle(
        ReplaceUserOrganizations command,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(command.Id, cancellationToken) ?? throw new NotFoundException("User", command.Id);
        UserRules.ExpectVersion(users, user, command.RowVersion);
        await UserRules.CheckAssignmentsAsync(organizations, command.OrganizationIds, cancellationToken);

        var previousOrganizations = user.Organizations.Select(o => o.OrganizationId).ToList();
        var before = new Dictionary<string, object?> { ["organizationIds"] = UserMapping.OrganizationIds(user), ["defaultOrganizationId"] = user.DefaultOrganizationId };
        user.ReplaceOrganizations(command.OrganizationIds, command.DefaultOrganizationId);
        var after = new Dictionary<string, object?> { ["organizationIds"] = UserMapping.OrganizationIds(user), ["defaultOrganizationId"] = user.DefaultOrganizationId };
        var (previous, current) = AuditChanges.Diff(before, after);
        if (current is { Count: > 0 })
        {
            users.Touch(user);
            await publisher.PublishAsync(UserMapping.UpdatedEvent(user) with { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
            await audit.RecordAsync(UserRules.Audit("admin.user.organizations-changed", $"Organisation assignments of '{user.Username}' changed.", user, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            // A removed assignment ends the permissions there (RolePermissionManagement.md §1.5).
            await evictor.EvictAsync(UserRoleRules.CacheEntries(user.Id, previousOrganizations.Concat(command.OrganizationIds)), cancellationToken);
        }

        return await UserMapping.ToDtoAsync(user, organizations, cancellationToken);
    }
}

public static class DeactivateUserHandler
{
    public static async Task<UserDto> Handle(
        DeactivateUser command,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IAuthorizationRepository authorization,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (string.Equals(currentUser.UserId, command.Id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("user.self_deactivation", "You cannot deactivate your own account.");
        }

        var user = await users.GetAsync(command.Id, cancellationToken) ?? throw new NotFoundException("User", command.Id);
        UserRules.ExpectVersion(users, user, command.RowVersion);
        if (!user.Active)
        {
            throw new ConflictException("user.already_inactive", "The user is already inactive.");
        }

        await UserRoleRules.EnsureNotLastSystemAdministratorOnDeactivationAsync(authorization, user.Id, cancellationToken);
        var before = UserMapping.Snapshot(user);
        user.Deactivate(command.Reason, timeProvider.GetUtcNow());
        var (previous, current) = AuditChanges.Diff(before, UserMapping.Snapshot(user));
        await publisher.PublishAsync(new UserDeactivatedV1(user.Id) { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
        await audit.RecordAsync(UserRules.Audit("admin.user.deactivated", $"User '{user.Username}' deactivated.", user, previous, current), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Still-valid tokens of the user are refused from the next request on (empty permissions, §1.5).
        await evictor.EvictAsync(UserRoleRules.CacheEntries(user.Id, user.Organizations.Select(o => o.OrganizationId)), cancellationToken);
        return await UserMapping.ToDtoAsync(user, organizations, cancellationToken);
    }
}

public static class ReactivateUserHandler
{
    public static async Task<UserDto> Handle(
        ReactivateUser command,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(command.Id, cancellationToken) ?? throw new NotFoundException("User", command.Id);
        UserRules.ExpectVersion(users, user, command.RowVersion);
        if (user.Active)
        {
            throw new ConflictException("user.already_active", "The user is already active.");
        }

        var before = UserMapping.Snapshot(user);
        user.Reactivate();
        var (previous, current) = AuditChanges.Diff(before, UserMapping.Snapshot(user));
        await publisher.PublishAsync(new UserReactivatedV1(user.Id) { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
        await audit.RecordAsync(UserRules.Audit("admin.user.reactivated", $"User '{user.Username}' reactivated.", user, previous, current), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictAsync(UserRoleRules.CacheEntries(user.Id, user.Organizations.Select(o => o.OrganizationId)), cancellationToken);
        return await UserMapping.ToDtoAsync(user, organizations, cancellationToken);
    }
}

public static class UpdateMyProfileHandler
{
    public static async Task<MyProfileDto> Handle(
        UpdateMyProfile command,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var user = await MyProfileQueries.RequireCurrentUserAsync(users, currentUser, cancellationToken);
        UserRules.ExpectVersion(users, user, command.RowVersion);
        var before = UserMapping.Snapshot(user);
        user.UpdateOwnProfile(command.FirstName, command.LastName, command.Phone);
        var (previous, current) = AuditChanges.Diff(before, UserMapping.Snapshot(user));
        if (current is { Count: > 0 })
        {
            await publisher.PublishAsync(UserMapping.UpdatedEvent(user) with { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
            await audit.RecordAsync(UserRules.Audit("admin.user.profile-updated", $"User '{user.Username}' updated their own profile.", user, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await MyProfileQueries.ToProfileAsync(user, currentUser, organizations, cancellationToken);
    }
}

/// <summary>Shared rules of the user commands (UserManagement.md §1.1–§1.2).</summary>
public static class UserRules
{
    public static bool IsValidUsername(string? username) =>
        System.Text.RegularExpressions.Regex.IsMatch(username?.Trim().ToLowerInvariant() ?? string.Empty, "^[a-z0-9._-]{3,100}$");

    public static void Profile<T>(
        AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, string>> email,
        System.Linq.Expressions.Expression<Func<T, string>> firstName,
        System.Linq.Expressions.Expression<Func<T, string>> lastName,
        System.Linq.Expressions.Expression<Func<T, string?>> phone)
    {
        validator.RuleFor(email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress().WithErrorCode("user.email_invalid");
        validator.RuleFor(firstName).NotEmpty().MaximumLength(User.NamePartMaxLength);
        validator.RuleFor(lastName).NotEmpty().MaximumLength(User.NamePartMaxLength);
        validator.RuleFor(phone).MaximumLength(User.PhoneMaxLength);
    }

    public static void Assignments<T>(
        AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, IReadOnlyList<Guid>>> organizationIds,
        System.Linq.Expressions.Expression<Func<T, Guid>> defaultOrganizationId)
    {
        validator.RuleFor(organizationIds).NotEmpty().WithErrorCode("user.organization_required").WithMessage("At least one organisation is required.");
        validator.RuleFor(defaultOrganizationId).NotEmpty();
        var ids = organizationIds.Compile();
        var defaultId = defaultOrganizationId.Compile();
        validator.RuleFor(c => c).Must(c => ids(c)?.Contains(defaultId(c)) == true)
            .WithName("defaultOrganizationId").OverridePropertyName("defaultOrganizationId")
            .WithErrorCode("user.default_organization_not_assigned").WithMessage("The default organisation must be one of the assigned organisations.");
    }

    /// <summary>
    /// Optimistic concurrency (Phase1_Overview §4.1): a request based on an older row version is refused with 409 even
    /// when it would change nothing; a concurrent change between this check and the save is caught by the database.
    /// </summary>
    public static void ExpectVersion(IUserRepository users, User user, uint rowVersion)
    {
        if (user.RowVersion != rowVersion)
        {
            throw new ConflictException(ConcurrencyConflictCode, "The record was changed by someone else. Reload it and try again.");
        }

        users.ExpectVersion(user, rowVersion);
    }

    /// <summary>Same code as the outbox unit of work uses for a stale save.</summary>
    public const string ConcurrencyConflictCode = "concurrency_conflict";

    /// <summary>Only active financial-entity units can be assigned (UserManagement.md §1.2) → 400 otherwise.</summary>
    public static async Task CheckAssignmentsAsync(IOrganizationLookup organizations, IEnumerable<Guid> organizationIds, CancellationToken cancellationToken)
    {
        var violations = new List<RuleViolation>();
        foreach (var id in organizationIds.Distinct())
        {
            var unit = await organizations.FindByIdAsync(id, cancellationToken);
            if (unit is not { Active: true, IsFinancialEntity: true })
            {
                violations.Add(RuleViolations.Violation("user.organization_invalid", "organizationIds", $"Organisation '{id}' is not an active financial entity."));
            }
        }

        RuleViolations.ThrowIfAny(violations);
    }

    public static AuditEntry Audit(string action, string summary, User user, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) =>
        new()
        {
            Category = AuditCategories.UserAdministration,
            Action = action,
            Summary = summary,
            EntityType = "User",
            EntityId = user.Id.ToString(),
            PreviousValues = previous,
            NewValues = current,
        };
}
