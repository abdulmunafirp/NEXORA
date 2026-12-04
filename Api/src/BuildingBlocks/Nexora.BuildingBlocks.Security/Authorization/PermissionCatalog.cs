using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Nexora.BuildingBlocks.Security.Authorization;

/// <summary>One permission a service enforces (RolePermissionManagement.md §1.1).</summary>
/// <param name="Key">Key <c>{module}.{resource}.{action}</c>, e.g. <c>admin.user.deactivate</c>.</param>
/// <param name="Description">Human-readable description shown in the permission matrix.</param>
public sealed record PermissionDefinition(string Key, string Description);

/// <summary>
/// The permissions a service declares next to its <c>[HasPermission]</c> usages. Registered in DI by each service;
/// the platform permissions (dead letters) are added by the building block.
/// </summary>
public interface IPermissionCatalog
{
    /// <summary>Logical service name that owns the keys, e.g. <c>nexora-sample</c>.</summary>
    string ServiceName { get; }

    IReadOnlyList<PermissionDefinition> Permissions { get; }
}

/// <summary>A catalogue built from a fixed list; the platform permissions are always included.</summary>
public sealed class PermissionCatalog(string serviceName, IEnumerable<PermissionDefinition> permissions) : IPermissionCatalog
{
    public string ServiceName { get; } = serviceName;

    public IReadOnlyList<PermissionDefinition> Permissions { get; } =
        permissions.Concat(PermissionKeys.Platform).DistinctBy(p => p.Key, StringComparer.Ordinal).ToList();
}

/// <summary>Rules for permission keys and catalogue hashing.</summary>
public static partial class PermissionKeys
{
    public const int MaxLength = 150;

    /// <summary>
    /// Module of keys every service declares (dead letters). Any service may declare them; the first registrant
    /// stays the owner and no ownership conflict is reported.
    /// </summary>
    public const string SharedModule = "platform";

    /// <summary>Platform permissions added to every service's catalogue (dead-letter endpoints).</summary>
    public static IReadOnlyList<PermissionDefinition> Platform { get; } =
    [
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];

    /// <summary>Lower-case, three dot-separated segments <c>[a-z][a-z0-9-]*</c>, at most 150 characters.</summary>
    public static bool IsValid(string? key) => key is { Length: > 0 and <= MaxLength } && KeyPattern().IsMatch(key);

    /// <summary>SHA-256 (hex) of the sorted "key\tdescription" lines; unchanged catalogues produce the same hash.</summary>
    public static string Hash(IEnumerable<PermissionDefinition> permissions)
    {
        var canonical = string.Join('\n', permissions.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}\t{p.Description}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*\\.[a-z][a-z0-9-]*\\.[a-z][a-z0-9-]*$")]
    private static partial Regex KeyPattern();
}
