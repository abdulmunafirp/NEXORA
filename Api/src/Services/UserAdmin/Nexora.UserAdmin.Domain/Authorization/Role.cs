using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.UserAdmin.Domain.Authorization;

/// <summary>
/// A named set of permissions (RolePermissionManagement.md §1.3). System roles are protected; System Administrator
/// (<see cref="GrantsAll"/>) holds every active permission without mapping rows. A deactivated role grants nothing but
/// keeps its mappings.
/// </summary>
public sealed partial class Role : AuditableAggregateRoot<Guid>
{
    public const string SystemAdministratorCode = "SYSTEM_ADMINISTRATOR";
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 500;

    private readonly List<RolePermission> _permissions = [];

    private Role()
    {
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public bool IsSystem { get; private set; }

    public bool GrantsAll { get; private set; }

    public bool Active { get; private set; } = true;

    public uint RowVersion { get; private set; }

    public IReadOnlyCollection<RolePermission> Permissions => _permissions;

    /// <summary>Letters, digits, '-' and '_', starting with a letter; surrounding spaces removed, letter case kept (unique ignoring case).</summary>
    public static string NormaliseCode(string? code) => (code ?? string.Empty).Trim();

    public static bool IsValidCode(string code) => CodePattern().IsMatch(code);

    public static Role Create(string code, string name, string? description) => new()
    {
        Id = Guid.CreateVersion7(),
        Code = ValidCode(code),
        Name = ValidName(name),
        Description = Clean(description),
    };

    /// <summary>The seeded System Administrator: protected and granting every active permission.</summary>
    public static Role SystemAdministrator() => new()
    {
        Id = Guid.CreateVersion7(),
        Code = SystemAdministratorCode,
        Name = "System Administrator",
        Description = "Full access to every function. Seeded and protected.",
        IsSystem = true,
        GrantsAll = true,
    };

    public void Rename(string name, string? description)
    {
        EnsureEditable();
        Name = ValidName(name);
        Description = Clean(description);
    }

    /// <summary>Replaces the granted permissions; returns the added and removed permission ids.</summary>
    public (IReadOnlyList<Guid> Added, IReadOnlyList<Guid> Removed) ReplacePermissions(IReadOnlyCollection<Guid> permissionIds, DateTimeOffset now, string? by)
    {
        EnsureEditable();
        var wanted = permissionIds.Distinct().ToHashSet();
        var removed = _permissions.Where(p => !wanted.Contains(p.PermissionId)).Select(p => p.PermissionId).ToList();
        var added = wanted.Where(id => _permissions.All(p => p.PermissionId != id)).ToList();
        _permissions.RemoveAll(p => removed.Contains(p.PermissionId));
        _permissions.AddRange(added.Select(id => new RolePermission(Id, id, now, by ?? "system")));
        return (added, removed);
    }

    public void Deactivate()
    {
        EnsureEditable();
        Active = false;
    }

    public void Reactivate()
    {
        EnsureEditable();
        Active = true;
    }

    private void EnsureEditable()
    {
        if (IsSystem)
        {
            throw new DomainException("role.system_protected", "System roles cannot be changed.");
        }
    }

    private static string ValidCode(string code)
    {
        var normalised = NormaliseCode(code);
        return IsValidCode(normalised) ? normalised : throw new DomainException("role.code_invalid", "Role code must be 2-50 letters, digits, '-' or '_', starting with a letter.");
    }

    private static string ValidName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        return trimmed.Length is > 0 and <= NameMaxLength ? trimmed : throw new DomainException("role.name_invalid", $"Role name is required (max {NameMaxLength}).");
    }

    private static string? Clean(string? description)
    {
        var trimmed = description?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length <= DescriptionMaxLength ? trimmed : trimmed[..DescriptionMaxLength];
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{1,49}$")]
    private static partial Regex CodePattern();
}

/// <summary>A permission granted by a role (table <c>role_permissions</c>).</summary>
public sealed class RolePermission
{
    private RolePermission()
    {
    }

    public RolePermission(Guid roleId, Guid permissionId, DateTimeOffset grantedAt, string grantedBy)
    {
        RoleId = roleId;
        PermissionId = permissionId;
        GrantedAt = grantedAt;
        GrantedBy = grantedBy;
    }

    public Guid RoleId { get; private set; }

    public Guid PermissionId { get; private set; }

    public DateTimeOffset GrantedAt { get; private set; }

    public string GrantedBy { get; private set; } = string.Empty;
}

/// <summary>A role granted to a user within one organisation (table <c>user_roles</c>, Q6).</summary>
public sealed class UserRole : IAuditableEntity
{
    private UserRole()
    {
    }

    public UserRole(Guid userId, Guid roleId, Guid organizationId)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        RoleId = roleId;
        OrganizationId = organizationId;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid RoleId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public DateTimeOffset? ModifiedAt { get; private set; }

    public string? ModifiedBy { get; private set; }

    void IAuditableEntity.MarkCreated(DateTimeOffset at, string? by)
    {
        CreatedAt = at;
        CreatedBy = by;
    }

    void IAuditableEntity.MarkModified(DateTimeOffset at, string? by)
    {
        ModifiedAt = at;
        ModifiedBy = by;
    }
}
