using System.Security.Claims;
using System.Text.Json;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.Contracts.Protos.UserAdmin.V1;

namespace Nexora.BuildingBlocks.Security.Authorization;

/// <summary>Loads a user's effective data scope from the system of record (User Administration).</summary>
public interface IDataScopeSource
{
    /// <exception cref="PermissionSourceUnavailableException">The source could not answer.</exception>
    Task<DataScopeSnapshot> LoadAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>
/// Asks User Administration's gRPC <c>PermissionService.GetDataScope</c>, forwarding the caller's bearer token (answers
/// only for the token's own user). Every failure, including the deadline, is <see cref="PermissionSourceUnavailableException"/>.
/// </summary>
public sealed class GrpcDataScopeSource(
    PermissionService.PermissionServiceClient client,
    IHttpContextAccessor httpContextAccessor,
    IOptions<PermissionEvaluationOptions> options) : IDataScopeSource
{
    public async Task<DataScopeSnapshot> LoadAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var authorization = httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(authorization))
        {
            throw new PermissionSourceUnavailableException("The request has no bearer token to forward to the permission service.");
        }

        try
        {
            var reply = await client.GetDataScopeAsync(
                new GetDataScopeRequest { UserId = userId.ToString(), OrganizationId = organizationId.ToString() },
                new Metadata { { "Authorization", authorization } },
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds),
                cancellationToken);
            return new DataScopeSnapshot(
                reply.Granted,
                organizationId,
                reply.AllUnits,
                reply.UnitIds.Select(Guid.Parse).ToList(),
                reply.OwnOnly,
                reply.AssignedOnly,
                reply.SystemAdministrator,
                userId);
        }
        catch (RpcException ex)
        {
            throw new PermissionSourceUnavailableException($"The permission service answered {ex.StatusCode}.", ex);
        }
    }
}

/// <summary>
/// Loads the request's data scope (DataAccessScopes.md §1.2): Redis <c>nexora:scope:{userId}:{orgId}</c> → on a miss
/// <see cref="IDataScopeSource"/> (then cached for <c>Authorization:CacheTtlSeconds</c>). A Redis failure falls back to
/// the source; a source failure leaves the scope empty and reports false (the request gets 503).
/// </summary>
public sealed partial class CachedDataScopeLoader(
    IDistributedCache cache,
    IDataScopeSource source,
    IOptions<PermissionEvaluationOptions> options,
    ILogger<CachedDataScopeLoader> logger)
{
    /// <summary>The scope of the user in the token's organisation.</summary>
    /// <returns>
    /// Null when the scope could not be determined (the request is refused with 503); <see cref="DataScopeSnapshot.None"/>
    /// for a token without user or organisation (every scoped query is empty).
    /// </returns>
    public async Task<DataScopeSnapshot?> LoadAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(user.FindFirst(NexoraClaimTypes.Subject)?.Value, out var userId)
            || !Guid.TryParse(user.FindFirst(NexoraClaimTypes.Organization)?.Value, out var organizationId))
        {
            return DataScopeSnapshot.None;
        }

        return await GetCachedAsync(userId, organizationId, cancellationToken) ?? await LoadFromSourceAsync(userId, organizationId, cancellationToken);
    }

    private async Task<DataScopeSnapshot?> GetCachedAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await cache.GetAsync(DataScopeCacheKeys.For(userId, organizationId), cancellationToken)
                .WaitAsync(TimeSpan.FromMilliseconds(options.Value.CacheTimeoutMilliseconds), cancellationToken);
            return bytes is null ? null : JsonSerializer.Deserialize<DataScopeSnapshot>(bytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheReadFailed(logger, ex.GetType().Name);
            return null;
        }
    }

    private async Task<DataScopeSnapshot?> LoadFromSourceAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        DataScopeSnapshot snapshot;
        try
        {
            snapshot = await source.LoadAsync(userId, organizationId, cancellationToken);
        }
        catch (PermissionSourceUnavailableException ex)
        {
            LogSourceUnavailable(logger, userId, organizationId, ex);
            return null;
        }

        try
        {
            var entry = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(options.Value.CacheTtlSeconds) };
            await cache.SetAsync(DataScopeCacheKeys.For(userId, organizationId), JsonSerializer.SerializeToUtf8Bytes(snapshot), entry, cancellationToken)
                .WaitAsync(TimeSpan.FromMilliseconds(options.Value.CacheTimeoutMilliseconds), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheWriteFailed(logger, ex.GetType().Name);
        }

        return snapshot;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Data-scope cache read failed ({Reason}); asking the permission service.")]
    private static partial void LogCacheReadFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Data-scope cache write failed ({Reason}); the next request asks the permission service again.")]
    private static partial void LogCacheWriteFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The data scope of user {UserId} in {OrganizationId} could not be determined; the request is refused with 503.")]
    private static partial void LogSourceUnavailable(ILogger logger, Guid userId, Guid organizationId, Exception exception);
}

/// <summary>
/// Loads the data scope once per authenticated request, after authorization and before the endpoint, so the EF Core
/// query filters (synchronous) read a ready value. The scope is the request's ambient scope
/// (<see cref="DataScopeState.EnterRequest"/>), so it reaches the DI scopes Wolverine opens for the handlers. Unavailable →
/// 503 <c>AUTHORIZATION_UNAVAILABLE</c> (gRPC: <c>Unavailable</c>), as for permissions.
/// </summary>
public sealed class DataScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, CachedDataScopeLoader loader)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var snapshot = await loader.LoadAsync(context.User, context.RequestAborted);
        if (snapshot is null)
        {
            await WriteUnavailableAsync(context);
            return;
        }

        using (DataScopeState.EnterRequest(snapshot))
        {
            await next(context);
        }
    }

    private static Task WriteUnavailableAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        if (context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) == true)
        {
            return Task.CompletedTask;
        }

        var message = PermissionAuthorizationResultHandler.UnavailableMessage;
        return context.Response.WriteAsJsonAsync(
            ApiResponse.Fail(StatusCodes.Status503ServiceUnavailable, message, [new ApiError(PermissionAuthorizationResultHandler.UnavailableCode, message)]),
            context.RequestAborted);
    }
}

/// <summary>Pipeline registration of the data scope.</summary>
public static class DataScopeApplicationBuilderExtensions
{
    /// <summary>Adds <see cref="DataScopeMiddleware"/>. Call after <c>UseNexoraServiceDefaults</c> (authentication + authorization).</summary>
    public static IApplicationBuilder UseNexoraDataScope(this IApplicationBuilder app) => app.UseMiddleware<DataScopeMiddleware>();
}
