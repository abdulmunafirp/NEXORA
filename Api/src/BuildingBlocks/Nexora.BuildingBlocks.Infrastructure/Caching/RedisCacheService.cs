using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.BuildingBlocks.Infrastructure.Caching;

/// <summary>Distributed cache settings (section <c>Cache</c>).</summary>
public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    /// <summary>Prefix applied to every key, normally <c>nexora:{service}:</c>, so services never collide.</summary>
    public string KeyPrefix { get; set; } = "nexora:";

    /// <summary>Time to live used when the caller does not provide one.</summary>
    public int DefaultTimeToLiveSeconds { get; set; } = 300;
}

/// <summary>
/// <see cref="ICacheService"/> backed by Redis through <see cref="IDistributedCache"/>, with JSON serialisation.
/// Redis is a cache only; callers must be able to rebuild every entry from the system of record.
/// </summary>
public sealed class RedisCacheService(IDistributedCache cache, IOptions<CacheOptions> options) : ICacheService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken)
    {
        var bytes = await cache.GetAsync(BuildKey(key), cancellationToken);
        return bytes is null ? default : JsonSerializer.Deserialize<T>(bytes, SerializerOptions);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? timeToLive, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions);
        var entryOptions = new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = timeToLive ?? TimeSpan.FromSeconds(options.Value.DefaultTimeToLiveSeconds),
        };
        return cache.SetAsync(BuildKey(key), bytes, entryOptions, cancellationToken);
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken) =>
        cache.RemoveAsync(BuildKey(key), cancellationToken);

    private string BuildKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return options.Value.KeyPrefix + key;
    }
}
