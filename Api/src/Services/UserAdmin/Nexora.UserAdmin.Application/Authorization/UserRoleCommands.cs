using FluentValidation;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Users;
using Nexora.UserAdmin.Domain.Authorization;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>One role of a user in one organisation.</summary>
public sealed record UserRoleDto(Guid OrganizationId, string OrganizationCode, string OrganizationName, Guid RoleId, string RoleCode, string RoleName, bool RoleActive, bool GrantsAll);

/// <summary>Roles of a user, optionally only in one organisation.</summary>
public sealed record GetUserRoles(Guid UserId, Guid? OrganizationId);

/// <summary>Replaces the user's roles in one organisation (RolePermissionManagement.md §1.4).</summary>
public sealed record ReplaceUserRoles(Guid UserId, Guid OrganizationId, IReadOnlyList<Guid> RoleIds);

public sealed class ReplaceUserRolesValidator : AbstractValidator<ReplaceUserRoles>
{
    public ReplaceUserRolesValidator()
    {
        RuleFor(c => c.UserId).NotEmpty();
        RuleFor(c => c.OrganizationId).NotEmpty();
        RuleFor(c => c.RoleIds).NotNull();
    }
}

public static class GetUserRolesHandler
{
    public static async Task<IReadOnlyList<UserRoleDto>> Handle(GetUserRoles query, IAuthorizationRepository repository, IUserRepository users, IOrganizationLookup organizations, CancellationToken cancellationToken)
    {
        _ = await users.GetAsync(query.UserId, cancellationToken) ?? throw new NotFoundException("User", query.UserId);
        var result = new List<UserRoleDto>();
        foreach (var assignment in await repository.ListUserRolesAsync(query.UserId, query.OrganizationId, cancellationToken))
        {
            var role = await repository.GetRoleAsync(assignment.RoleId, cancellationToken);
            var unit = await organizations.FindByIdAsync(assignment.OrganizationId, cancellationToken);
            if (role is not null)
            {
                result.Add(new UserRoleDto(assignment.OrganizationId, unit?.Code ?? string.Empty, unit?.Name ?? string.Empty, role.Id, role.Code, role.Name, role.Active, role.GrantsAll));
            }
        }

        return result.OrderBy(r => r.OrganizationCode, StringComparer.Ordinal).ThenBy(r => r.RoleName, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

public static class ReplaceUserRolesHandler
{
    public static async Task<IReadOnlyList<UserRoleDto>> Handle(
        ReplaceUserRoles command,
        IAuthorizationRepository repository,
        IUserRepository users,
        IOrganizationLookup organizations,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var user = await users.GetAsync(command.UserId, cancellationToken) ?? throw new NotFoundException("User", command.UserId);
        UserRoleRules.EnsureAllowed(user, command, currentUser);
        var current = await repository.ListUserRolesAsync(user.Id, command.OrganizationId, cancellationToken);
        var wanted = command.RoleIds.Distinct().ToList();
        var roles = await UserRoleRules.LoadRolesAsync(repository, wanted, current, cancellationToken);
        await UserRoleRules.EnsureNotLastSystemAdministratorAsync(repository, user.Id, current, wanted, roles, cancellationToken);

        var beforeCodes = await UserRoleRules.CodesAsync(repository, current.Select(c => c.RoleId), cancellationToken);
        foreach (var removed in current.Where(c => !wanted.Contains(c.RoleId)))
        {
            repository.Remove(removed);
        }

        foreach (var roleId in wanted.Where(id => current.All(c => c.RoleId != id)))
        {
            repository.Add(new UserRole(user.Id, roleId, command.OrganizationId));
        }

        var afterCodes = roles.Values.Select(r => r.Code).OrderBy(c => c, StringComparer.Ordinal).ToList();
        if (!beforeCodes.SequenceEqual(afterCodes))
        {
            await publisher.PublishAsync(new UserRolesChangedV1(user.Id, command.OrganizationId) { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
            await audit.RecordAsync(UserRoleRules.Audit(user, command.OrganizationId, beforeCodes, afterCodes), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await evictor.EvictAsync([(user.Id, command.OrganizationId)], cancellationToken);
        }

        return await GetUserRolesHandler.Handle(new GetUserRoles(user.Id, command.OrganizationId), repository, users, organizations, cancellationToken);
    }
}

/// <summary>Rules of user-role changes (RolePermissionManagement.md §1.4).</summary>
public static class UserRoleRules
{
    public const string LastSystemAdministratorCode = "role.last_system_administrator";

    /// <summary>The organisation must be one of the user's assignments; nobody changes their own roles.</summary>
    public static void EnsureAllowed(User user, ReplaceUserRoles command, ICurrentUser currentUser)
    {
        if (string.Equals(currentUser.UserId, user.Id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ConflictException("role.self_assignment", "You cannot change your own roles.");
        }

        if (user.Organizations.All(o => o.OrganizationId != command.OrganizationId))
        {
            RuleViolations.ThrowIfAny([RuleViolations.Violation("role.organization_not_assigned", "organizationId", "The user is not assigned to this organisation.")]);
        }
    }

    /// <summary>All requested roles must exist; newly granted roles must be active.</summary>
    public static async Task<Dictionary<Guid, Role>> LoadRolesAsync(IAuthorizationRepository repository, IReadOnlyList<Guid> wanted, IReadOnlyList<UserRole> current, CancellationToken cancellationToken)
    {
        var roles = new Dictionary<Guid, Role>();
        var violations = new List<RuleViolation>();
        foreach (var id in wanted)
        {
            var role = await repository.GetRoleAsync(id, cancellationToken);
            if (role is null || (!role.Active && current.All(c => c.RoleId != id)))
            {
                violations.Add(RuleViolations.Violation("role.role_invalid", "roleIds", $"Role '{id}' does not exist or is inactive."));
                continue;
            }

            roles[id] = role;
        }

        RuleViolations.ThrowIfAny(violations);
        return roles;
    }

    /// <summary>Removing System Administrator from its last active holder (installation-wide, S4-Q4) → 409.</summary>
    public static async Task EnsureNotLastSystemAdministratorAsync(IAuthorizationRepository repository, Guid userId, IReadOnlyList<UserRole> current, IReadOnlyList<Guid> wanted, Dictionary<Guid, Role> roles, CancellationToken cancellationToken)
    {
        var losesHere = false;
        foreach (var removed in current.Where(c => !wanted.Contains(c.RoleId)))
        {
            losesHere |= await repository.GetRoleAsync(removed.RoleId, cancellationToken) is { GrantsAll: true, Active: true };
        }

        if (!losesHere || roles.Values.Any(r => r.GrantsAll && r.Active))
        {
            return;
        }

        var elsewhere = (await repository.ListUserRolesAsync(userId, null, cancellationToken)).Where(r => current.All(c => c.Id != r.Id));
        foreach (var other in elsewhere)
        {
            if (await repository.GetRoleAsync(other.RoleId, cancellationToken) is { GrantsAll: true, Active: true })
            {
                return;
            }
        }

        if (await repository.CountOtherSystemAdministratorsAsync(userId, cancellationToken) == 0)
        {
            throw new ConflictException(LastSystemAdministratorCode, "This is the last active System Administrator; grant the role to another user first.");
        }
    }

    /// <summary>
    /// Deactivating the last active user who holds the active System Administrator role (installation-wide, S4-Q4)
    /// → 409 (UserManagement.md §1.3, deferred from Sprint 3).
    /// </summary>
    public static async Task EnsureNotLastSystemAdministratorOnDeactivationAsync(IAuthorizationRepository repository, Guid userId, CancellationToken cancellationToken)
    {
        var holds = false;
        foreach (var assignment in await repository.ListUserRolesAsync(userId, null, cancellationToken))
        {
            holds |= await repository.GetRoleAsync(assignment.RoleId, cancellationToken) is { GrantsAll: true, Active: true };
        }

        if (holds && await repository.CountOtherSystemAdministratorsAsync(userId, cancellationToken) == 0)
        {
            throw new ConflictException(LastSystemAdministratorCode, "This user is the last active System Administrator; grant the role to another user first.");
        }
    }

    /// <summary>Cache entries of a user in the given organisations (evicted after status or assignment changes).</summary>
    public static IEnumerable<(Guid UserId, Guid OrganizationId)> CacheEntries(Guid userId, IEnumerable<Guid> organizationIds) =>
        organizationIds.Distinct().Select(organizationId => (userId, organizationId));

    public static async Task<List<string>> CodesAsync(IAuthorizationRepository repository, IEnumerable<Guid> roleIds, CancellationToken cancellationToken)
    {
        var codes = new List<string>();
        foreach (var id in roleIds)
        {
            if (await repository.GetRoleAsync(id, cancellationToken) is { } role)
            {
                codes.Add(role.Code);
            }
        }

        return codes.OrderBy(c => c, StringComparer.Ordinal).ToList();
    }

    public static AuditEntry Audit(User user, Guid organizationId, IReadOnlyList<string> before, IReadOnlyList<string> after) => new()
    {
        Category = AuditCategories.UserAdministration,
        Action = "admin.user.roles-changed",
        Summary = $"Roles of '{user.Username}' changed.",
        EntityType = "User",
        EntityId = user.Id.ToString(),
        PreviousValues = new Dictionary<string, object?> { ["organizationId"] = organizationId, ["roles"] = before },
        NewValues = new Dictionary<string, object?> { ["organizationId"] = organizationId, ["roles"] = after },
    };
}

/// <summary>
/// Startup safety net (UserManagement.md §1.5): when no active user holds System Administrator, the bootstrap
/// administrator receives it in its default organisation. Never re-grants while another holder exists.
/// </summary>
public sealed record EnsureSystemAdministratorHolder;

public static partial class EnsureSystemAdministratorHolderHandler
{
    public static async Task<bool> Handle(
        EnsureSystemAdministratorHolder command,
        IAuthorizationRepository repository,
        IUserRepository users,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ILogger<EnsureSystemAdministratorHolder> logger,
        CancellationToken cancellationToken)
    {
        var role = await repository.GetRoleByCodeAsync(Role.SystemAdministratorCode, cancellationToken);
        var admin = await users.GetBootstrapUserAsync(cancellationToken);
        if (role is null || admin is not { Active: true, DefaultOrganizationId: { } organizationId }
            || await repository.CountOtherSystemAdministratorsAsync(null, cancellationToken) > 0)
        {
            return false;
        }

        repository.Add(new UserRole(admin.Id, role.Id, organizationId));
        await publisher.PublishAsync(new UserRolesChangedV1(admin.Id, organizationId) { OrganizationId = organizationId });
        await audit.RecordAsync(UserRoleRules.Audit(admin, organizationId, [], [role.Code]) with { Summary = $"System Administrator granted to the bootstrap administrator '{admin.Username}'." }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictAsync([(admin.Id, organizationId)], cancellationToken);
        LogGranted(logger, admin.Username);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "System Administrator granted to the bootstrap administrator {Username} (no other holder).")]
    private static partial void LogGranted(ILogger logger, string username);
}
