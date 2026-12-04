using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Domain.Authorization;

namespace Nexora.UserAdmin.Application.Authorization;

public static class SetRoleStatusHandler
{
    /// <summary>Deactivated roles grant nothing but keep their mappings; holders lose the access on the next request.</summary>
    public static async Task<RoleDto> Handle(
        SetRoleStatus command,
        IAuthorizationRepository repository,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        var role = await RoleMapping.RequireEditableAsync(repository, command.Id, command.RowVersion, cancellationToken);
        if (role.Active == command.Active)
        {
            throw new ConflictException(command.Active ? "role.already_active" : "role.already_inactive", command.Active ? "The role is already active." : "The role is already inactive.");
        }

        var before = RoleMapping.Snapshot(role, []);
        if (command.Active) role.Reactivate(); else role.Deactivate();
        var (previous, current) = AuditChanges.Diff(before, RoleMapping.Snapshot(role, []));
        var holders = await repository.ListRoleHoldersAsync(role.Id, cancellationToken);
        await publisher.PublishAsync(new RolePermissionsChangedV1(role.Id, holders.Select(h => h.UserId).Distinct().ToList()) { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
        await audit.RecordAsync(RoleMapping.Audit(command.Active ? "admin.role.reactivated" : "admin.role.deactivated", $"Role {role.Code} {(command.Active ? "reactivated" : "deactivated")}.", role, previous, current), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictAsync(AuthorizationRules.HolderEntries(holders), cancellationToken);
        return await RoleMapping.ToDtoAsync(role, repository, cancellationToken);
    }
}

public static class ReplaceRolePermissionsHandler
{
    /// <summary>Replaces the role's permission set (permission matrix). Only active permissions can be added.</summary>
    public static async Task<RoleDto> Handle(
        ReplaceRolePermissions command,
        IAuthorizationRepository repository,
        IIntegrationEventPublisher publisher,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        IPermissionCacheEvictor evictor,
        ICurrentUser currentUser,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var role = await RoleMapping.RequireEditableAsync(repository, command.Id, command.RowVersion, cancellationToken);
        var keys = command.PermissionKeys.Distinct(StringComparer.Ordinal).ToList();
        var permissions = await repository.ListPermissionsByKeysAsync(keys, cancellationToken);
        var granted = role.Permissions.Select(p => p.PermissionId).ToHashSet();
        var invalid = keys.Where(k => permissions.All(p => p.Key != k))
            .Concat(permissions.Where(p => !p.Active && !granted.Contains(p.Id)).Select(p => p.Key)).ToList();
        RuleViolations.ThrowIfAny(invalid.Select(k => RuleViolations.Violation("role.permission_invalid", "permissionKeys", $"'{k}' is not an active permission.")));

        var beforeKeys = await RoleMapping.KeysAsync(role, repository, cancellationToken);
        var (added, removed) = role.ReplacePermissions(permissions.Select(p => p.Id).ToList(), timeProvider.GetUtcNow(), currentUser.UserId);
        if (added.Count + removed.Count == 0)
        {
            return await RoleMapping.ToDtoAsync(role, repository, cancellationToken);
        }

        repository.Touch(role);
        var afterKeys = await RoleMapping.KeysAsync(role, repository, cancellationToken);
        var holders = await repository.ListRoleHoldersAsync(role.Id, cancellationToken);
        await publisher.PublishAsync(new RolePermissionsChangedV1(role.Id, holders.Select(h => h.UserId).Distinct().ToList()) { UserId = currentUser.UserId, OrganizationId = currentUser.OrganizationId });
        await audit.RecordAsync(RoleMapping.Audit("admin.role.permissions-changed", $"Permissions of role {role.Code} changed (+{added.Count}, -{removed.Count}).", role,
            new Dictionary<string, object?> { ["permissions"] = beforeKeys, ["removed"] = beforeKeys.Except(afterKeys).ToList() },
            new Dictionary<string, object?> { ["permissions"] = afterKeys, ["added"] = afterKeys.Except(beforeKeys).ToList() }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await evictor.EvictAsync(AuthorizationRules.HolderEntries(holders), cancellationToken);
        return await RoleMapping.ToDtoAsync(role, repository, cancellationToken);
    }
}

/// <summary>Shared steps of the role handlers.</summary>
public static class RoleMapping
{
    public static async Task<Role> RequireAsync(IAuthorizationRepository repository, Guid id, CancellationToken cancellationToken) =>
        await repository.GetRoleAsync(id, cancellationToken) ?? throw new NotFoundException("Role", id);

    /// <summary>Loads a non-system role and checks the row version up front (409 when stale, even without changes).</summary>
    public static async Task<Role> RequireEditableAsync(IAuthorizationRepository repository, Guid id, uint rowVersion, CancellationToken cancellationToken)
    {
        var role = await RequireAsync(repository, id, cancellationToken);
        if (role.IsSystem)
        {
            throw new ConflictException("role.system_protected", "System roles cannot be changed.");
        }

        if (role.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The record was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(role, rowVersion);
        return role;
    }

    public static async Task EnsureUniqueAsync(IAuthorizationRepository repository, string? code, string name, Guid? exceptRoleId, CancellationToken cancellationToken)
    {
        if (code is not null && await repository.GetRoleByCodeAsync(code, cancellationToken) is not null)
        {
            throw new ConflictException("role.code_duplicate", $"A role with code '{code}' already exists.");
        }

        if (await repository.RoleNameExistsAsync(name, exceptRoleId, cancellationToken))
        {
            throw new ConflictException("role.name_duplicate", $"A role named '{name}' already exists.");
        }
    }

    public static async Task<List<string>> KeysAsync(Role role, IAuthorizationRepository repository, CancellationToken cancellationToken)
    {
        var ids = role.Permissions.Select(p => p.PermissionId).ToHashSet();
        return (await repository.ListPermissionsAsync(cancellationToken)).Where(p => ids.Contains(p.Id)).Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    public static async Task<RoleDto> ToDtoAsync(Role role, IAuthorizationRepository repository, CancellationToken cancellationToken) =>
        new(role.Id, role.Code, role.Name, role.Description, role.IsSystem, role.GrantsAll, role.Active, await KeysAsync(role, repository, cancellationToken), role.RowVersion);

    public static Dictionary<string, object?> Snapshot(Role role, IReadOnlyList<string> keys)
    {
        var snapshot = new Dictionary<string, object?> { ["code"] = role.Code, ["name"] = role.Name, ["description"] = role.Description, ["active"] = role.Active };
        if (keys.Count > 0)
        {
            snapshot["permissions"] = keys;
        }

        return snapshot;
    }

    public static AuditEntry Audit(string action, string summary, Role role, IReadOnlyDictionary<string, object?>? previous, IReadOnlyDictionary<string, object?>? current) => new()
    {
        Category = AuditCategories.UserAdministration,
        Action = action,
        Summary = summary,
        EntityType = "Role",
        EntityId = role.Id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };
}
