using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Configuration.Application;
using Nexora.Configuration.Application.Settings;
using Nexora.Configuration.Infrastructure.Persistence;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Wolverine;

namespace Nexora.Configuration.Infrastructure;

/// <summary>Configuration service settings (section <c>Configuration</c>).</summary>
public sealed class ConfigurationServiceOptions
{
    public const string SectionName = "Configuration";

    /// <summary>gRPC address of User Administration's <c>OrganizationService</c>.</summary>
    public string? OrganizationServiceAddress { get; set; }

    public int CallTimeoutSeconds { get; set; } = 3;
}

/// <summary>
/// Removes the shared settings cache layers (<see cref="SettingsCacheKeys"/>) after a committed change. Redis is never
/// the system of record: a failure is logged and the layer expires with its TTL (10 minutes).
/// </summary>
public sealed partial class RedisSettingsCacheEvictor(IDistributedCache cache, ILogger<RedisSettingsCacheEvictor> logger) : ISettingsCacheEvictor
{
    public Task EvictGlobalAsync(CancellationToken cancellationToken) => EvictAsync(SettingsCacheKeys.Global, cancellationToken);

    public Task EvictOrganizationAsync(Guid organizationId, CancellationToken cancellationToken) => EvictAsync(SettingsCacheKeys.For(organizationId), cancellationToken);

    private async Task EvictAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await cache.RemoveAsync(key, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogEvictionFailed(logger, key, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Settings cache entry {Key} could not be evicted; it expires with the cache TTL.")]
    private static partial void LogEvictionFailed(ILogger logger, string key, Exception exception);
}

/// <summary>
/// Organisation facts from User Administration's gRPC <c>OrganizationService</c> (caller's bearer token forwarded). The
/// client comes from the request's services: gRPC clients are registered by a factory, which Wolverine's generated
/// handler code cannot construct.
/// </summary>
public sealed class GrpcOrganizationDirectory(IHttpContextAccessor httpContextAccessor, IOptions<ConfigurationServiceOptions> options) : IOrganizationDirectory
{
    public async Task<OrganizationFacts?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext ?? throw new ForbiddenAccessException("No authenticated request.");
        var client = context.RequestServices.GetRequiredService<OrganizationService.OrganizationServiceClient>();
        var authorization = context.Request.Headers.Authorization.ToString();
        try
        {
            var reply = await client.GetOrganizationAsync(
                new GetOrganizationRequest { OrganizationId = organizationId.ToString() },
                new Metadata { { "Authorization", authorization ?? string.Empty } },
                DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds),
                cancellationToken);
            return new OrganizationFacts(organizationId, reply.Code, reply.IsFinancialEntity, reply.Active);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException ex)
        {
            throw new AuthorizationUnavailableException($"The organisation could not be checked (User Administration answered {ex.StatusCode}).", ex);
        }
    }
}

/// <summary>
/// Registers the service's own setting catalogue in-process after the host (and Wolverine) has started, so the change is
/// committed through the outbox like any other (ConfigurationSettings.md §1.1). Retries until it succeeds.
/// </summary>
public sealed partial class SettingCatalogStartupRegistration(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<SettingCatalogStartupRegistration> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
            {
                await started.Task.WaitAsync(stoppingToken);
            }

            while (!await TryRegisterAsync(stoppingToken))
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    private async Task<bool> TryRegisterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var definitions = ConfigurationSettingCatalog.Definitions;
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync<bool>(
                new RegisterSettingCatalog(ConfigurationSettingCatalog.ServiceName, ConfigurationSettingCatalog.Hash(definitions), definitions), cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(logger, ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Registering the own setting catalogue failed; retrying.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Configuration database (migrations at startup), Redis (settings cache layers), the repositories,
    /// the User Administration organisation client and the own catalogue registration. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddConfigurationInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<ConfigurationDbContext>();
        builder.AddNexoraRedisCache();

        var section = builder.Configuration.GetSection(ConfigurationServiceOptions.SectionName);
        builder.Services.AddOptions<ConfigurationServiceOptions>().Bind(section);
        var address = section.Get<ConfigurationServiceOptions>()?.OrganizationServiceAddress;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException($"'{ConfigurationServiceOptions.SectionName}:OrganizationServiceAddress' must be configured.");
        }

        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(client => client.Address = uri);

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        builder.Services.AddScoped<ISettingRepository, SettingRepository>();
        builder.Services.AddScoped<ISettingsCacheEvictor, RedisSettingsCacheEvictor>();
        builder.Services.AddScoped<IOrganizationDirectory, GrpcOrganizationDirectory>();
        builder.Services.AddScoped<SettingCatalogRegistrar>();
        builder.Services.AddScoped<SettingChangeRules>();
        builder.Services.AddHostedService<SettingCatalogStartupRegistration>();
        return builder;
    }
}
