using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.BuildingBlocks.Messaging.Settings;

/// <summary>Republish interval of a service's setting catalogue (section <c>SettingCatalog</c>).</summary>
public sealed class SettingCatalogOptions
{
    public const string SectionName = "SettingCatalog";

    /// <summary>Minutes between republishing (covers a first start before the Configuration service's queue existed).</summary>
    public int RepublishIntervalMinutes { get; set; } = 60;
}

/// <summary>The business settings a service declares (ConfigurationSettings.md §1.1).</summary>
public sealed record SettingCatalog(string ServiceName, IReadOnlyList<SettingDeclaration> Definitions)
{
    /// <summary>SHA-256 (hex, lower case) of the declarations sorted by key; the Configuration service ignores an unchanged hash.</summary>
    public string Hash() =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Definitions.OrderBy(d => d.Key, StringComparer.Ordinal))))).ToLowerInvariant();
}

/// <summary>
/// Publishes the service's setting catalogue as <see cref="SettingCatalogRegisteredV1"/> through the outbox after the host
/// has started, then every <see cref="SettingCatalogOptions.RepublishIntervalMinutes"/>. The Configuration service adds,
/// refreshes or retires the definitions (ConfigurationSettings.md §1.1 step 2). Failures are logged and retried.
/// </summary>
public sealed partial class SettingCatalogPublisher(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    SettingCatalog catalog,
    IOptions<SettingCatalogOptions> options,
    ILogger<SettingCatalogPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await WaitForStartAsync(stoppingToken);
            var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.RepublishIntervalMinutes));
            while (!stoppingToken.IsCancellationRequested)
            {
                var published = await TryPublishAsync(stoppingToken);
                await Task.Delay(published ? interval : RetryDelay, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown.
        }
    }

    private async Task<bool> TryPublishAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var publisher = scope.ServiceProvider.GetRequiredService<IIntegrationEventPublisher>();
            await publisher.PublishAsync(new SettingCatalogRegisteredV1(catalog.ServiceName, catalog.Hash(), catalog.Definitions));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
            LogPublished(logger, catalog.ServiceName, catalog.Definitions.Count);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPublishFailed(logger, catalog.ServiceName, ex);
            return false;
        }
    }

    private async Task WaitForStartAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await started.Task.WaitAsync(stoppingToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Setting catalogue of {ServiceName} published ({Count} definitions).")]
    private static partial void LogPublished(ILogger logger, string serviceName, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing the setting catalogue of {ServiceName} failed; retrying.")]
    private static partial void LogPublishFailed(ILogger logger, string serviceName, Exception exception);
}

/// <summary>Registration of a service's setting catalogue.</summary>
public static class SettingCatalogRegistration
{
    /// <summary>
    /// Declares the business settings the service reads (through <see cref="ISettingsProvider"/>) and publishes them to the
    /// Configuration service at startup. Call after <c>AddNexoraMessaging</c>. Not used by the Configuration service,
    /// which registers its own catalogue in-process. Sensitive definitions are refused here and by the Configuration service.
    /// </summary>
    public static IHostApplicationBuilder AddNexoraSettingCatalog(this IHostApplicationBuilder builder, string serviceName, IEnumerable<SettingDeclaration> definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        var list = definitions.ToList();
        if (list.Count == 0 || list.Any(d => d.IsSensitive))
        {
            throw new InvalidOperationException($"The setting catalogue of {serviceName} must declare at least one non-sensitive setting.");
        }

        builder.Services.AddOptions<SettingCatalogOptions>().Bind(builder.Configuration.GetSection(SettingCatalogOptions.SectionName));
        builder.Services.AddSingleton(new SettingCatalog(serviceName, list));
        builder.Services.AddHostedService<SettingCatalogPublisher>();
        return builder;
    }
}
