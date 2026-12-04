using System.Security.Claims;
using System.Text.Json;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.Contracts.Protos.UserAdmin.V1;

namespace Nexora.BuildingBlocks.Security.Authorization;

/// <summary>Runtime authorization settings (section <c>Authorization</c>, RolePermissionManagement.md §1.5).</summary>
public sealed class PermissionEvaluationOptions
{
    public const string SectionName = "Authorization";

    /// <summary>gRPC address of User Administration's <c>PermissionService</c> (not used by User Administration itself).</summary>
    public string? PermissionServiceAddress { get; set; }

    /// <summary>Lifetime of a cached permission set; also bounds staleness when an eviction fails.</summary>
    public int CacheTtlSeconds { get; set; } = 600;

    /// <summary>Longest wait for Redis before the permission service is asked instead.</summary>
    public int CacheTimeoutMilliseconds { get; set; } = 1000;

    /// <summary>Deadline of the gRPC call to the permission service.</summary>
    public int CallTimeoutSeconds { get; set; } = 3;

    /// <summary>How often each service publishes its permission catalogue again after the startup publication.</summary>
    public int CatalogRepublishIntervalMinutes { get; set; } = 60;
}

/// <summary>
/// Redis keys of effective permissions, shared by every service and User Administration's eviction. They deliberately
/// bypass the per-service cache prefix (<c>Cache:KeyPrefix</c>): one entry per user and organisation for all services.
/// </summary>
public static class PermissionCacheKeys
{
    public static string For(Guid userId, Guid organizationId) => $"nexora:perm:{userId}:{organizationId}";
}

/// <summary>
/// Shared Redis key of a user's effective data scope in one organisation (DataAccessScopes.md §1.2). Fixed (not under a
/// service's <c>Cache:KeyPrefix</c>) for the same reason as <see cref="PermissionCacheKeys"/>: User Administration
/// evicts it for every service.
/// </summary>
public static class DataScopeCacheKeys
{
    public static string For(Guid userId, Guid organizationId) => $"nexora:scope:{userId}:{organizationId}";
}

/// <summary>Loads effective permissions from the system of record (User Administration).</summary>
public interface IPermissionSource
{
    /// <summary>Sorted permission keys; empty when the user holds none there.</summary>
    /// <exception cref="PermissionSourceUnavailableException">The source could not answer.</exception>
    Task<IReadOnlyList<string>> LoadAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>The permission source could not answer (service down, deadline exceeded, database unavailable).</summary>
public sealed class PermissionSourceUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Effective permissions over the Redis cache (RolePermissionManagement.md §1.5): request memo → Redis
/// <c>nexora:perm:{userId}:{orgId}</c> → <see cref="IPermissionSource"/> (then cached for <c>CacheTtlSeconds</c>).
/// A Redis failure falls back to the source; a source failure is <see cref="PermissionDecision.Unavailable"/>
/// (fail closed, nothing cached). Scoped: one memo per request.
/// </summary>
public sealed partial class CachedPermissionEvaluator(
    IDistributedCache cache,
    IPermissionSource source,
    IOptions<PermissionEvaluationOptions> options,
    ILogger<CachedPermissionEvaluator> logger) : IPermissionEvaluator
{
    private readonly Dictionary<(Guid, Guid), HashSet<string>> _memo = [];

    public async Task<PermissionDecision> EvaluateAsync(ClaimsPrincipal user, string permission, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(user.FindFirst(NexoraClaimTypes.Subject)?.Value, out var userId)
            || !Guid.TryParse(user.FindFirst(NexoraClaimTypes.Organization)?.Value, out var organizationId))
        {
            return PermissionDecision.Denied;
        }

        if (!_memo.TryGetValue((userId, organizationId), out var granted))
        {
            var keys = await GetCachedAsync(userId, organizationId, cancellationToken) ?? await LoadAsync(userId, organizationId, cancellationToken);
            if (keys is null)
            {
                return PermissionDecision.Unavailable;
            }

            granted = keys.ToHashSet(StringComparer.Ordinal);
            _memo[(userId, organizationId)] = granted;
        }

        return granted.Contains(permission) ? PermissionDecision.Granted : PermissionDecision.Denied;
    }

    private async Task<IReadOnlyList<string>?> GetCachedAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await cache.GetAsync(PermissionCacheKeys.For(userId, organizationId), cancellationToken)
                .WaitAsync(TimeSpan.FromMilliseconds(options.Value.CacheTimeoutMilliseconds), cancellationToken);
            return bytes is null ? null : JsonSerializer.Deserialize<string[]>(bytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheReadFailed(logger, ex.GetType().Name);
            return null;
        }
    }

    private async Task<IReadOnlyList<string>?> LoadAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> keys;
        try
        {
            keys = await source.LoadAsync(userId, organizationId, cancellationToken);
        }
        catch (PermissionSourceUnavailableException ex)
        {
            LogSourceUnavailable(logger, userId, organizationId, ex);
            return null;
        }

        try
        {
            var entry = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(options.Value.CacheTtlSeconds) };
            await cache.SetAsync(PermissionCacheKeys.For(userId, organizationId), JsonSerializer.SerializeToUtf8Bytes(keys), entry, cancellationToken)
                .WaitAsync(TimeSpan.FromMilliseconds(options.Value.CacheTimeoutMilliseconds), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheWriteFailed(logger, ex.GetType().Name);
        }

        return keys;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Permission cache read failed ({Reason}); asking the permission service.")]
    private static partial void LogCacheReadFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Permission cache write failed ({Reason}); the next request asks the permission service again.")]
    private static partial void LogCacheWriteFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Permissions of user {UserId} in {OrganizationId} could not be determined; the request is refused with 503.")]
    private static partial void LogSourceUnavailable(ILogger logger, Guid userId, Guid organizationId, Exception exception);
}

/// <summary>
/// Asks User Administration's gRPC <c>PermissionService</c>, forwarding the caller's bearer token (the service answers
/// only for the token's own user). Every failure, including the deadline, is <see cref="PermissionSourceUnavailableException"/>.
/// </summary>
public sealed class GrpcPermissionSource(
    PermissionService.PermissionServiceClient client,
    IHttpContextAccessor httpContextAccessor,
    IOptions<PermissionEvaluationOptions> options) : IPermissionSource
{
    public async Task<IReadOnlyList<string>> LoadAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var authorization = httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(authorization))
        {
            throw new PermissionSourceUnavailableException("The request has no bearer token to forward to the permission service.");
        }

        try
        {
            var reply = await client.GetEffectivePermissionsAsync(
                new GetEffectivePermissionsRequest { UserId = userId.ToString(), OrganizationId = organizationId.ToString() },
                new Metadata { { "Authorization", authorization } },
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds),
                cancellationToken);
            return reply.PermissionKeys.ToList();
        }
        catch (RpcException ex)
        {
            throw new PermissionSourceUnavailableException($"The permission service answered {ex.StatusCode}.", ex);
        }
    }
}
