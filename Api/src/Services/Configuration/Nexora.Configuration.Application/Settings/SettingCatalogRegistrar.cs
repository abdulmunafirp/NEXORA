using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Configuration.Domain.Settings;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.Configuration.Application.Settings;

/// <summary>Registers the Configuration service's own catalogue in-process at startup (ConfigurationSettings.md §1.1).</summary>
public sealed record RegisterSettingCatalog(string ServiceName, string CatalogHash, IReadOnlyList<SettingDeclaration> Definitions);

public static class RegisterSettingCatalogHandler
{
    /// <returns>True when the catalogue changed and was applied.</returns>
    public static Task<bool> Handle(RegisterSettingCatalog command, SettingCatalogRegistrar registrar, CancellationToken cancellationToken) =>
        registrar.ApplyAsync(command.ServiceName, command.CatalogHash, command.Definitions, cancellationToken);
}

/// <summary>Consumes <see cref="SettingCatalogRegisteredV1"/> of other services. Idempotent (processed events + hash).</summary>
public sealed class SettingCatalogRegisteredHandler(SettingCatalogRegistrar registrar, IProcessedEventStore processedEvents)
{
    public const string ConsumerName = "config.setting-catalog";

    public async Task Handle(SettingCatalogRegisteredV1 registered, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(registered.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        processedEvents.MarkProcessed(registered.EventId, ConsumerName);
        await registrar.ApplyAsync(registered.ServiceName, registered.CatalogHash, registered.Definitions, cancellationToken);
    }
}

/// <summary>
/// Applies a service's setting catalogue (ConfigurationSettings.md §1.1 step 2): new definitions are added, existing ones
/// of that service refreshed, missing ones marked inactive (values kept). Rejected and logged as errors: sensitive
/// definitions, invalid keys/types/rules/defaults, and keys owned by another service. An unchanged hash is ignored
/// (S5-Q4). The save also commits a pending processed-event marker; the global cache layer is evicted after a change.
/// </summary>
public sealed partial class SettingCatalogRegistrar(
    ISettingRepository repository,
    IUnitOfWork unitOfWork,
    ISettingsCacheEvictor evictor,
    TimeProvider timeProvider,
    ILogger<SettingCatalogRegistrar> logger)
{
    public async Task<bool> ApplyAsync(string serviceName, string catalogHash, IReadOnlyList<SettingDeclaration> declarations, CancellationToken cancellationToken)
    {
        var registration = await repository.GetRegistrationAsync(serviceName, cancellationToken);
        if (registration?.CatalogHash == catalogHash)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return false;
        }

        var existing = (await repository.ListDefinitionsAsync(cancellationToken)).ToDictionary(d => d.Key, StringComparer.Ordinal);
        var declared = Upsert(serviceName, declarations, existing);
        foreach (var retired in existing.Values.Where(d => d.OwnerService == serviceName && d.Active && !declared.Contains(d.Key)))
        {
            retired.Retire();
        }

        if (registration is null)
        {
            registration = SettingCatalogRegistration.Create(serviceName);
            repository.Add(registration);
        }

        registration.Record(catalogHash, declared.Count, timeProvider.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogApplied(logger, serviceName, declared.Count);
        await evictor.EvictGlobalAsync(cancellationToken);
        return true;
    }

    private HashSet<string> Upsert(string serviceName, IReadOnlyList<SettingDeclaration> declarations, Dictionary<string, SettingDefinition> existing)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in declarations.Where(d => !declared.Contains(d.Key)))
        {
            var data = new SettingDeclarationData(declaration.Key, declaration.DataType, declaration.DefaultValueJson, declaration.ValidationJson,
                declaration.AllowGlobal, declaration.AllowOrganization, declaration.Description, declaration.IsSensitive);
            if (existing.TryGetValue(declaration.Key, out var definition))
            {
                if (definition.OwnerService != serviceName)
                {
                    LogForeignKey(logger, serviceName, declaration.Key, definition.OwnerService);
                    continue;
                }

                // An invalid update keeps the current definition (still declared, so it is not retired).
                if (definition.Refresh(data) is { } refreshError)
                {
                    LogRejected(logger, serviceName, declaration.Key, refreshError);
                }

                declared.Add(declaration.Key);
                continue;
            }

            var (created, error) = SettingDefinition.TryDeclare(data, serviceName);
            if (created is not null)
            {
                repository.Add(created);
            }

            Report(serviceName, declaration.Key, error, declared);
        }

        return declared;
    }

    private void Report(string serviceName, string key, string? error, HashSet<string> declared)
    {
        if (error is null)
        {
            declared.Add(key);
            return;
        }

        LogRejected(logger, serviceName, key, error);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Setting catalogue of {ServiceName} applied ({Count} definitions).")]
    private static partial void LogApplied(ILogger logger, string serviceName, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service {ServiceName} declared the setting {Key}, which was rejected: {Reason}.")]
    private static partial void LogRejected(ILogger logger, string serviceName, string key, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service {ServiceName} declared {Key}, which is owned by {OwnerService}; the declaration was rejected.")]
    private static partial void LogForeignKey(ILogger logger, string serviceName, string key, string ownerService);
}
