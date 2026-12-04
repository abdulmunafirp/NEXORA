using System.Text.Json;
using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.Protos.Config.V1;

namespace Nexora.BuildingBlocks.Infrastructure.Settings;

/// <summary>Settings client configuration (section <c>Settings</c>).</summary>
public sealed class SettingsProviderOptions
{
    public const string SectionName = "Settings";

    /// <summary>gRPC address of the Configuration service.</summary>
    public string? ServiceAddress { get; set; }

    /// <summary>Lifetime of a cached layer (ConfigurationSettings.md §1.2: 10 minutes).</summary>
    public int CacheTtlSeconds { get; set; } = 600;

    public int CacheTimeoutMilliseconds { get; set; } = 1000;

    public int CallTimeoutSeconds { get; set; } = 3;
}

/// <summary>
/// Shared Redis keys of the setting layers, evicted by the Configuration service after every change: the global layer
/// (definitions with defaults and global values) and one layer per organisation (its own values).
/// </summary>
public static class SettingsCacheKeys
{
    public const string Global = "nexora:cfg:global";

    public static string For(Guid organizationId) => $"nexora:cfg:{organizationId}";
}

/// <summary>One cached entry of a setting layer.</summary>
public sealed record SettingLayerEntry(string Key, string? ValueJson, string? DefaultJson, string DataType);

/// <summary>
/// <see cref="ISettingsProvider"/> over the two Redis layers; a missing layer is loaded through gRPC
/// (<c>SettingsService.GetSettingLayer</c>, bearer forwarded) and cached. Resolution: organisation → global → default.
/// When neither Redis nor the Configuration service can answer, <see cref="InvalidOperationException"/> reports the
/// outage to the caller (settings are never guessed).
/// </summary>
public sealed partial class CachedSettingsProvider(
    IDistributedCache cache,
    SettingsService.SettingsServiceClient client,
    IHttpContextAccessor httpContextAccessor,
    IServiceProvider services,
    IOptions<SettingsProviderOptions> options,
    ILogger<CachedSettingsProvider> logger) : ISettingsProvider
{
    public async Task<IReadOnlyDictionary<string, EffectiveSettingValue>> GetAsync(Guid organizationId, IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        var global = await LayerAsync(SettingsCacheKeys.Global, string.Empty, cancellationToken);
        var organization = (await LayerAsync(SettingsCacheKeys.For(organizationId), organizationId.ToString(), cancellationToken))
            .ToDictionary(e => e.Key, StringComparer.Ordinal);
        var result = new Dictionary<string, EffectiveSettingValue>(StringComparer.Ordinal);
        foreach (var entry in global.Where(e => keys.Count == 0 || keys.Contains(e.Key)))
        {
            result[entry.Key] = organization.TryGetValue(entry.Key, out var own) && own.ValueJson is { } value
                ? new EffectiveSettingValue(entry.Key, value, "Organization")
                : entry.ValueJson is { } globalValue
                    ? new EffectiveSettingValue(entry.Key, globalValue, "Global")
                    : new EffectiveSettingValue(entry.Key, entry.DefaultJson ?? "null", "Default");
        }

        return result;
    }

    private async Task<IReadOnlyList<SettingLayerEntry>> LayerAsync(string cacheKey, string organizationId, CancellationToken cancellationToken)
    {
        if (await ReadCacheAsync(cacheKey, cancellationToken) is { } cached)
        {
            return cached;
        }

        var layer = await LoadAsync(organizationId, cancellationToken);
        try
        {
            var entry = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(options.Value.CacheTtlSeconds) };
            await cache.SetAsync(cacheKey, JsonSerializer.SerializeToUtf8Bytes(layer), entry, cancellationToken)
                .WaitAsync(TimeSpan.FromMilliseconds(options.Value.CacheTimeoutMilliseconds), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheFailed(logger, ex.GetType().Name);
        }

        return layer;
    }

    private async Task<IReadOnlyList<SettingLayerEntry>?> ReadCacheAsync(string cacheKey, CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await cache.GetAsync(cacheKey, cancellationToken)
                .WaitAsync(TimeSpan.FromMilliseconds(options.Value.CacheTimeoutMilliseconds), cancellationToken);
            return bytes is null ? null : JsonSerializer.Deserialize<List<SettingLayerEntry>>(bytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCacheFailed(logger, ex.GetType().Name);
            return null;
        }
    }

    private async Task<IReadOnlyList<SettingLayerEntry>> LoadAsync(string organizationId, CancellationToken cancellationToken)
    {
        var authorization = await AuthorizationAsync(cancellationToken);
        try
        {
            var headers = string.IsNullOrEmpty(authorization) ? new Metadata() : new Metadata { { "Authorization", authorization } };
            var reply = await client.GetSettingLayerAsync(
                new GetSettingLayerRequest { OrganizationId = organizationId },
                headers,
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds),
                cancellationToken);
            return reply.Entries
                .Select(e => new SettingLayerEntry(e.Key, NullIfEmpty(e.ValueJson), NullIfEmpty(e.DefaultJson), e.DataType))
                .ToList();
        }
        catch (RpcException ex)
        {
            throw new InvalidOperationException($"The Configuration service answered {ex.StatusCode}; settings are unavailable.", ex);
        }
    }

    /// <summary>The caller's bearer token; without a request (message consumers) the service's own token when it has one (P2B-Q17).</summary>
    private async Task<string?> AuthorizationAsync(CancellationToken cancellationToken)
    {
        var authorization = httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();
        if (!string.IsNullOrEmpty(authorization) || services.GetService<IServiceTokenProvider>() is not { } tokens)
        {
            return authorization;
        }

        try
        {
            return $"Bearer {await tokens.GetTokenAsync(cancellationToken)}";
        }
        catch (DependencyUnavailableException ex)
        {
            throw new InvalidOperationException("No service token for the Configuration service; settings are unavailable.", ex);
        }
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Settings cache access failed ({Reason}); using the Configuration service.")]
    private static partial void LogCacheFailed(ILogger logger, string reason);
}

/// <summary>Registration of the settings client.</summary>
public static class SettingsProviderRegistration
{
    /// <summary>
    /// Registers <see cref="ISettingsProvider"/> (Redis + <c>Settings:ServiceAddress</c>). The service must register
    /// Redis (<c>AddNexoraRedisCache</c>).
    /// </summary>
    public static IHostApplicationBuilder AddNexoraSettingsProvider(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(SettingsProviderOptions.SectionName);
        var address = section.Get<SettingsProviderOptions>()?.ServiceAddress;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"'{SettingsProviderOptions.SectionName}:ServiceAddress' must be configured.");
        }

        builder.Services.AddOptions<SettingsProviderOptions>().Bind(section);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddGrpcClient<SettingsService.SettingsServiceClient>(client => client.Address = uri);
        builder.Services.TryAddScoped<ISettingsProvider, CachedSettingsProvider>();
        return builder;
    }
}
