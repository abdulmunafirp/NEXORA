using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.UserAdmin.Domain.Authorization;

/// <summary>
/// A permission declared by a service (RolePermissionManagement.md §1.1, table <c>permissions</c>). Never deleted:
/// a key missing from its owner's latest catalogue becomes inactive, so role history stays readable.
/// </summary>
public sealed partial class Permission : Entity<Guid>
{
    public const int KeyMaxLength = 150;
    public const int SegmentMaxLength = 50;
    public const int DescriptionMaxLength = 300;
    public const int ServiceMaxLength = 100;

    private Permission()
    {
    }

    public string Key { get; private set; } = string.Empty;

    public string Module { get; private set; } = string.Empty;

    public string Resource { get; private set; } = string.Empty;

    public string Action { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public string OwnerService { get; private set; } = string.Empty;

    public bool Active { get; private set; } = true;

    public DateTimeOffset RegisteredAt { get; private set; }

    /// <summary>
    /// Module whose keys every service declares (dead-letter endpoints of the messaging building block). Declaring a
    /// shared key is not an ownership conflict.
    /// </summary>
    public const string SharedModule = "platform";

    public bool IsShared => Module == SharedModule;

    /// <summary>Lower-case, three dot-separated segments <c>[a-z][a-z0-9-]*</c>, at most 150 characters, each segment at most 50.</summary>
    public static bool IsValidKey(string? key) =>
        key is { Length: > 0 and <= KeyMaxLength } && KeyPattern().IsMatch(key) && key.Split('.').All(s => s.Length <= SegmentMaxLength);

    public static Permission Register(string key, string description, string ownerService, DateTimeOffset now)
    {
        if (!IsValidKey(key))
        {
            throw new DomainException("permission.key_invalid", $"'{key}' is not a valid permission key.");
        }

        var segments = key.Split('.');
        return new Permission
        {
            Id = Guid.CreateVersion7(),
            Key = key,
            Module = segments[0],
            Resource = segments[1],
            Action = segments[2],
            Description = Limit(description),
            OwnerService = ownerService,
            RegisteredAt = now,
        };
    }

    /// <summary>The owner declared the key again: active, description refreshed.</summary>
    public void Refresh(string description, DateTimeOffset now)
    {
        Description = Limit(description);
        Active = true;
        RegisteredAt = now;
    }

    /// <summary>The key is no longer in the owner's catalogue.</summary>
    public void Retire() => Active = false;

    private static string Limit(string description)
    {
        var trimmed = (description ?? string.Empty).Trim();
        return trimmed.Length <= DescriptionMaxLength ? trimmed : trimmed[..DescriptionMaxLength];
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*\\.[a-z][a-z0-9-]*\\.[a-z][a-z0-9-]*$")]
    private static partial Regex KeyPattern();
}

/// <summary>Last catalogue registered by a service (table <c>permission_catalog_registrations</c>).</summary>
public sealed class PermissionCatalogRegistration
{
    private PermissionCatalogRegistration()
    {
    }

    public string ServiceName { get; private set; } = string.Empty;

    public string CatalogHash { get; private set; } = string.Empty;

    public int PermissionCount { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    public static PermissionCatalogRegistration Create(string serviceName) => new() { ServiceName = serviceName };

    public void Record(string catalogHash, int permissionCount, DateTimeOffset now)
    {
        CatalogHash = catalogHash;
        PermissionCount = permissionCount;
        RegisteredAt = now;
    }
}
