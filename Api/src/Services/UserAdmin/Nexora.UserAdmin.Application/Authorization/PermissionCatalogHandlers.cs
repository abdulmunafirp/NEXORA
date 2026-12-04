using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.UserAdmin.Domain.Authorization;

namespace Nexora.UserAdmin.Application.Authorization;

/// <summary>Registers User Administration's own catalogue in-process at startup (RolePermissionManagement.md §1.1 step 3).</summary>
public sealed record RegisterPermissionCatalog(string ServiceName, string CatalogHash, IReadOnlyList<PermissionDeclaration> Permissions);

public static class RegisterPermissionCatalogHandler
{
    /// <returns>True when the catalogue changed and was applied.</returns>
    public static Task<bool> Handle(
        RegisterPermissionCatalog command,
        PermissionCatalogRegistrar registrar,
        CancellationToken cancellationToken) =>
        registrar.ApplyAsync(command.ServiceName, command.CatalogHash, command.Permissions, cancellationToken);
}

/// <summary>Consumes <see cref="PermissionCatalogRegisteredV1"/> from every service. Idempotent (processed events + hash).</summary>
public sealed class PermissionCatalogRegisteredHandler(PermissionCatalogRegistrar registrar, IProcessedEventStore processedEvents)
{
    public const string ConsumerName = "useradmin.permission-catalog";

    public async Task Handle(PermissionCatalogRegisteredV1 registered, CancellationToken cancellationToken)
    {
        if (await processedEvents.HasBeenProcessedAsync(registered.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        processedEvents.MarkProcessed(registered.EventId, ConsumerName);
        await registrar.ApplyAsync(registered.ServiceName, registered.CatalogHash, registered.Permissions, cancellationToken);
    }
}

/// <summary>
/// Applies a service's catalogue (§1.1 step 2): new keys are added active, keys of that service missing from the
/// catalogue become inactive (never deleted), a key owned by another service is rejected and logged. An unchanged hash
/// is ignored (S4-Q1). The save also commits a pending processed-event marker. Cached permissions of every role holder
/// are evicted after a change, because <c>grants_all</c> roles and mapped keys may have changed meaning.
/// </summary>
public sealed partial class PermissionCatalogRegistrar(
    IAuthorizationRepository repository,
    IUnitOfWork unitOfWork,
    IPermissionCacheEvictor evictor,
    TimeProvider timeProvider,
    ILogger<PermissionCatalogRegistrar> logger)
{
    public async Task<bool> ApplyAsync(string serviceName, string catalogHash, IReadOnlyList<PermissionDeclaration> declarations, CancellationToken cancellationToken)
    {
        var registration = await repository.GetRegistrationAsync(serviceName, cancellationToken);
        if (registration?.CatalogHash == catalogHash)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return false;
        }

        var now = timeProvider.GetUtcNow();
        var existing = (await repository.ListPermissionsAsync(cancellationToken)).ToDictionary(p => p.Key, StringComparer.Ordinal);
        var declared = Upsert(serviceName, declarations, existing, now);
        foreach (var retired in existing.Values.Where(p => p.OwnerService == serviceName && p.Active && !declared.Contains(p.Key)))
        {
            retired.Retire();
        }

        if (registration is null)
        {
            registration = PermissionCatalogRegistration.Create(serviceName);
            repository.Add(registration);
        }

        registration.Record(catalogHash, declared.Count, now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogApplied(logger, serviceName, declared.Count);
        await EvictAllHoldersAsync(cancellationToken);
        return true;
    }

    private HashSet<string> Upsert(string serviceName, IReadOnlyList<PermissionDeclaration> declarations, Dictionary<string, Permission> existing, DateTimeOffset now)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in declarations.Where(d => declared.Add(d.Key)))
        {
            if (!Permission.IsValidKey(declaration.Key))
            {
                LogInvalidKey(logger, serviceName, declaration.Key);
            }
            else if (!existing.TryGetValue(declaration.Key, out var permission))
            {
                repository.Add(Permission.Register(declaration.Key, declaration.Description, serviceName, now));
            }
            else if (permission.OwnerService != serviceName)
            {
                // Platform keys (dead letters) are declared by every service; the first registrant stays the owner.
                if (!permission.IsShared)
                {
                    LogForeignKey(logger, serviceName, declaration.Key, permission.OwnerService);
                }
            }
            else
            {
                permission.Refresh(declaration.Description, now);
            }
        }

        return declared;
    }

    private async Task EvictAllHoldersAsync(CancellationToken cancellationToken)
    {
        var entries = new List<(Guid, Guid)>();
        foreach (var role in await repository.ListRolesAsync(cancellationToken))
        {
            entries.AddRange(AuthorizationRules.HolderEntries(await repository.ListRoleHoldersAsync(role.Id, cancellationToken)));
        }

        await evictor.EvictAsync(entries.Distinct(), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Permission catalogue of {ServiceName} applied ({Count} permissions).")]
    private static partial void LogApplied(ILogger logger, string serviceName, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service {ServiceName} declared the invalid permission key {Key}; it was ignored.")]
    private static partial void LogInvalidKey(ILogger logger, string serviceName, string key);

    [LoggerMessage(Level = LogLevel.Error, Message = "Service {ServiceName} declared {Key}, which is owned by {OwnerService}; the registration of that key was rejected.")]
    private static partial void LogForeignKey(ILogger logger, string serviceName, string key, string ownerService);
}
