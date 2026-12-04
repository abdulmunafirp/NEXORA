using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.Protos.Workflow.V1;

namespace Nexora.BuildingBlocks.Infrastructure.Users;

/// <summary>User name lookup configuration (section <c>UserNames</c>).</summary>
public sealed class UserNameOptions
{
    public const string SectionName = "UserNames";

    /// <summary>gRPC address of User Administration (<c>ApproverCheck.GetUserNames</c>).</summary>
    public string? ServiceAddress { get; set; }

    /// <summary>How long a resolved name is reused (a renamed user shows the new name after this time).</summary>
    public int CacheSeconds { get; set; } = 60;

    public int CallTimeoutSeconds { get; set; } = 3;

    /// <summary>Ids per gRPC call (User Administration answers at most 500).</summary>
    public int MaxIdsPerCall { get; set; } = 500;
}

/// <summary>
/// <see cref="IUserNameResolver"/> over User Administration's <c>ApproverCheck.GetUserNames</c> (bearer forwarded; the
/// client is resolved from the request's services because it is factory-registered). Found names are cached in memory
/// per company and user; an unanswered call labels the ids <see cref="UserNameLabels.Unavailable"/> and logs a warning.
/// </summary>
public sealed partial class GrpcUserNameResolver(
    IHttpContextAccessor httpContextAccessor,
    IMemoryCache cache,
    IOptions<UserNameOptions> options,
    ILogger<GrpcUserNameResolver> logger) : IUserNameResolver
{
    public async Task<IReadOnlyDictionary<string, string>> ResolveAsync(Guid organizationId, IEnumerable<string?> references, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<Guid>();
        foreach (var reference in references.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).Distinct(StringComparer.Ordinal))
        {
            if (!Guid.TryParse(reference, out var id))
            {
                result[reference] = UserNameLabels.ForSystem(reference);
            }
            else if (cache.TryGetValue(CacheKey(organizationId, id), out string? cached) && cached is not null)
            {
                result[reference] = cached;
            }
            else
            {
                missing.Add(id);
            }
        }

        await LoadAsync(organizationId, missing, result, cancellationToken);
        return result;
    }

    private async Task LoadAsync(Guid organizationId, List<Guid> ids, Dictionary<string, string> result, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var found = await FetchAsync(organizationId, ids, cancellationToken);
        var lifetime = TimeSpan.FromSeconds(Math.Max(1, options.Value.CacheSeconds));
        foreach (var id in ids)
        {
            if (found is null)
            {
                result[id.ToString()] = UserNameLabels.Unavailable;
            }
            else if (found.TryGetValue(id, out var name))
            {
                result[id.ToString()] = cache.Set(CacheKey(organizationId, id), name, lifetime);
            }
            else
            {
                result[id.ToString()] = UserNameLabels.Unknown;
            }
        }
    }

    /// <returns>The names User Administration knows, or null when it did not answer.</returns>
    private async Task<Dictionary<Guid, string>?> FetchAsync(Guid organizationId, List<Guid> ids, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null)
        {
            LogUnavailable(logger, "no authenticated request");
            return null;
        }

        try
        {
            var client = context.RequestServices.GetRequiredService<ApproverCheck.ApproverCheckClient>();
            var headers = new Metadata { { "Authorization", context.Request.Headers.Authorization.ToString() } };
            var names = new Dictionary<Guid, string>();
            foreach (var chunk in ids.Chunk(Math.Clamp(options.Value.MaxIdsPerCall, 1, 500)))
            {
                var request = new GetUserNamesRequest { OrganizationId = organizationId.ToString() };
                request.UserIds.AddRange(chunk.Select(id => id.ToString()));
                var reply = await client.GetUserNamesAsync(request, headers, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds), cancellationToken);
                foreach (var user in reply.Users)
                {
                    names[Guid.Parse(user.UserId)] = user.DisplayName;
                }
            }

            return names;
        }
        catch (RpcException ex)
        {
            LogUnavailable(logger, ex.StatusCode.ToString());
            return null;
        }
    }

    private static string CacheKey(Guid organizationId, Guid userId) => $"nexora:username:{organizationId:N}:{userId:N}";

    [LoggerMessage(Level = LogLevel.Warning, Message = "User names are not shown ({Reason}); records show 'Name unavailable'.")]
    private static partial void LogUnavailable(ILogger logger, string reason);
}

/// <summary>Registration of the user name lookup.</summary>
public static class UserNameRegistration
{
    /// <summary>Registers <see cref="IUserNameResolver"/> (<c>UserNames:ServiceAddress</c>, in-memory cache).</summary>
    public static IHostApplicationBuilder AddNexoraUserNames(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(UserNameOptions.SectionName);
        if (!Uri.TryCreate(section.Get<UserNameOptions>()?.ServiceAddress, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"'{UserNameOptions.SectionName}:ServiceAddress' must be configured.");
        }

        builder.Services.AddOptions<UserNameOptions>().Bind(section);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddMemoryCache();
        builder.Services.AddGrpcClient<ApproverCheck.ApproverCheckClient>(client => client.Address = uri);
        builder.Services.TryAddScoped<IUserNameResolver, GrpcUserNameResolver>();
        return builder;
    }
}
