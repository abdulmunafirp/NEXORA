using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.UserAdmin.Application.Authorization;

namespace Nexora.UserAdmin.Infrastructure.Authorization;

/// <summary>
/// Removes a user's cached effective permissions and data scope from Redis after a committed change. The keys are the
/// shared <see cref="PermissionCacheKeys"/> and <see cref="DataScopeCacheKeys"/> read by every service. Redis is never
/// the system of record: a failure is logged and the entries expire with their TTL (10 minutes).
/// </summary>
public sealed partial class RedisPermissionCacheEvictor(IDistributedCache cache, ILogger<RedisPermissionCacheEvictor> logger) : IPermissionCacheEvictor
{
    public async Task EvictAsync(IEnumerable<(Guid UserId, Guid OrganizationId)> entries, CancellationToken cancellationToken)
    {
        foreach (var (userId, organizationId) in entries.Distinct())
        {
            try
            {
                await cache.RemoveAsync(PermissionCacheKeys.For(userId, organizationId), cancellationToken);
                await cache.RemoveAsync(DataScopeCacheKeys.For(userId, organizationId), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogEvictionFailed(logger, userId, organizationId, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cached permissions or data scope of user {UserId} in {OrganizationId} could not be evicted; they expire with the cache TTL.")]
    private static partial void LogEvictionFailed(ILogger logger, Guid userId, Guid organizationId, Exception exception);
}

/// <summary>
/// User Administration's own permission source (RolePermissionManagement.md §1.5): the effective permissions are read
/// from its database in-process instead of calling its own gRPC service. A database failure makes the decision
/// unavailable (503), never a denial.
/// </summary>
public sealed class InProcessPermissionSource(EffectivePermissionsService permissions) : IPermissionSource
{
    public async Task<IReadOnlyList<string>> LoadAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            return await permissions.GetAsync(userId, organizationId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new PermissionSourceUnavailableException("The User Administration database could not be read.", ex);
        }
    }
}

/// <summary>
/// The frontend route registry, read from the embedded copy of <c>App/src/app/routes.json</c> (S4-Q2).
/// </summary>
public sealed class EmbeddedRouteRegistry : IRouteRegistry
{
    private const string ResourceName = "Nexora.UserAdmin.Navigation.routes.json";
    private readonly HashSet<string> _routes;

    public EmbeddedRouteRegistry()
    {
        using var stream = typeof(EmbeddedRouteRegistry).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        using var document = JsonDocument.Parse(stream);
        _routes = document.RootElement.GetProperty("routes").EnumerateArray()
            .Select(route => route.GetProperty("path").GetString() ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
    }

    public bool Contains(string route) => _routes.Contains(route);
}
