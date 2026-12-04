using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.IntegrationEvents.Authorization;

namespace Nexora.BuildingBlocks.Messaging.Authorization;

/// <summary>
/// Writes <c>authz.permission.denied</c> (RolePermissionManagement.md §1.6) through the service's outbox and commits
/// it at once: a denied request has no other pending change. Category <c>Security</c>, outcome <c>Denied</c>; the
/// user, organisation, client IP and correlation id are added by the audit publisher.
/// </summary>
public sealed class OutboxPermissionDenialRecorder(IAuditPublisher audit, IUnitOfWork unitOfWork, ICurrentUser currentUser) : IPermissionDenialRecorder
{
    public const string Action = "authz.permission.denied";

    public async Task RecordAsync(PermissionDenial denial, CancellationToken cancellationToken)
    {
        await audit.RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Security,
            Action = Action,
            Outcome = AuditOutcomes.Denied,
            Summary = $"Permission '{denial.Permission}' denied for {denial.Method} {denial.Route}.",
            EntityType = "Permission",
            EntityId = denial.Permission,
            Metadata = new Dictionary<string, object?>
            {
                ["permission"] = denial.Permission,
                ["method"] = denial.Method,
                ["route"] = denial.Route,
                ["organizationId"] = currentUser.OrganizationId,
            },
        }, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Writes <c>authz.data-scope.denied</c> (DataAccessScopes.md §1.2 step 3) through the outbox. It uses a <b>new</b> service
/// scope: the request's DbContext still tracks the rejected change and its queued events, which must never be committed.
/// Category <c>Security</c>, outcome <c>Denied</c>; user, organisation, client IP and correlation id come from the request.
/// </summary>
public sealed class OutboxDataScopeDenialRecorder(IServiceScopeFactory scopeFactory) : IDataScopeDenialRecorder
{
    public const string Action = "authz.data-scope.denied";

    public async Task RecordAsync(DataScopeDeniedException denial, string method, string route, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(denial);
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<IAuditPublisher>().RecordAsync(new AuditEntry
        {
            Category = AuditCategories.Security,
            Action = Action,
            Outcome = AuditOutcomes.Denied,
            Summary = $"Write to {denial.EntityType} outside the data scope denied for {method} {route}.",
            EntityType = denial.EntityType,
            EntityId = denial.UnitId?.ToString(),
            Metadata = new Dictionary<string, object?>
            {
                ["entityType"] = denial.EntityType,
                ["targetOrganizationId"] = denial.OrganizationId,
                ["targetUnitId"] = denial.UnitId,
                ["method"] = method,
                ["route"] = route,
            },
        }, cancellationToken);
        await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// Publishes the service's permission catalogue as <see cref="PermissionCatalogRegisteredV1"/> through the outbox
/// (RolePermissionManagement.md §1.1 step 1): after the host has started, then every
/// <c>Authorization:CatalogRepublishIntervalMinutes</c>. User Administration ignores an unchanged hash (S4-Q1); the
/// repeat covers a first start before User Administration's queue existed. Failures are logged and retried.
/// </summary>
public sealed partial class PermissionCatalogPublisher(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    IPermissionCatalog catalog,
    IOptions<PermissionEvaluationOptions> options,
    ILogger<PermissionCatalogPublisher> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await WaitForStartAsync(stoppingToken);
            var interval = TimeSpan.FromMinutes(options.Value.CatalogRepublishIntervalMinutes);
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
            var declarations = catalog.Permissions.Select(p => new PermissionDeclaration(p.Key, p.Description)).ToList();
            await publisher.PublishAsync(new PermissionCatalogRegisteredV1(catalog.ServiceName, PermissionKeys.Hash(catalog.Permissions), declarations));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
            LogPublished(logger, catalog.ServiceName, declarations.Count);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Permission catalogue of {ServiceName} published ({Count} permissions).")]
    private static partial void LogPublished(ILogger logger, string serviceName, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing the permission catalogue of {ServiceName} failed; retrying.")]
    private static partial void LogPublishFailed(ILogger logger, string serviceName, Exception exception);
}

/// <summary>Registration of a service's permission catalogue.</summary>
public static class PermissionCatalogRegistration
{
    /// <summary>
    /// Declares the permissions the service enforces (plus the platform dead-letter permissions) and publishes them to
    /// User Administration at startup. Call after <c>AddNexoraMessaging</c>. Not used by User Administration, which
    /// registers its own catalogue in-process.
    /// </summary>
    public static IHostApplicationBuilder AddNexoraPermissionCatalog(this IHostApplicationBuilder builder, string serviceName, IEnumerable<PermissionDeclaration> permissions)
    {
        var catalog = new PermissionCatalog(serviceName, permissions.Select(p => new PermissionDefinition(p.Key, p.Description)));
        var invalid = catalog.Permissions.Where(p => !PermissionKeys.IsValid(p.Key)).Select(p => p.Key).ToList();
        if (invalid.Count > 0)
        {
            throw new InvalidOperationException($"Invalid permission keys in the catalogue of {serviceName}: {string.Join(", ", invalid)}.");
        }

        builder.Services.AddSingleton<IPermissionCatalog>(catalog);
        builder.Services.AddHostedService<PermissionCatalogPublisher>();
        return builder;
    }
}
