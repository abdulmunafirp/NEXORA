namespace Nexora.BuildingBlocks.Application.Abstractions;

/// <summary>The user on whose behalf the current request or message is processed.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>User identifier (token <c>sub</c> claim).</summary>
    string? UserId { get; }

    /// <summary>Active organisation (token <c>org</c> claim).</summary>
    Guid? OrganizationId { get; }

    /// <summary>Login session identifier (token <c>sid</c> claim).</summary>
    string? SessionId { get; }

    /// <summary>Client id of a registered internal service (service token, P2B-Q17); null for users.</summary>
    string? ClientId => null;
}

/// <summary>A bearer token of the service's own identity (P2B-Q17) for calls made without a user, e.g. in message consumers.</summary>
public interface IServiceTokenProvider
{
    /// <exception cref="Exceptions.DependencyUnavailableException">The Identity Service did not issue a token.</exception>
    Task<string> GetTokenAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A permission check inside a use case, for rules that depend on the request (e.g. a setting's scope decides between
/// two permissions). Same decision and auditing as <c>[HasPermission]</c>: denied → one <c>authz.permission.denied</c>
/// record and <see cref="Exceptions.ForbiddenAccessException"/> (403); undeterminable →
/// <see cref="Exceptions.AuthorizationUnavailableException"/> (503).
/// </summary>
public interface IPermissionGuard
{
    Task EnsureAsync(string permission, CancellationToken cancellationToken);
}

/// <summary>An effective business setting (ConfigurationSettings.md §1.2): organisation → global → default.</summary>
/// <param name="Key">Setting key.</param>
/// <param name="ValueJson">JSON-encoded value.</param>
/// <param name="Source"><c>Organization</c>, <c>Global</c> or <c>Default</c>.</param>
public sealed record EffectiveSettingValue(string Key, string ValueJson, string Source);

/// <summary>
/// Business settings for an organisation, read from the Configuration service (Redis first, gRPC fallback). Services
/// never query the Configuration database (ConfigurationSettings.md). Unknown or inactive keys are absent.
/// </summary>
public interface ISettingsProvider
{
    Task<IReadOnlyDictionary<string, EffectiveSettingValue>> GetAsync(Guid organizationId, IReadOnlyCollection<string> keys, CancellationToken cancellationToken);
}

/// <summary>Correlation id of the operation being processed (the request's <c>X-Correlation-ID</c>).</summary>
public interface ICorrelationContext
{
    /// <summary>The current correlation id, or <c>null</c> outside a correlated request.</summary>
    string? CorrelationId { get; }
}

/// <summary>
/// Commits all changes made in the current use case in one local transaction,
/// together with any integration events queued through <see cref="IIntegrationEventPublisher"/> (transactional outbox).
/// </summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Queues integration events for publishing. Events are stored in the outbox and are only sent
/// after <see cref="IUnitOfWork.SaveChangesAsync"/> commits the business data.
/// </summary>
public interface IIntegrationEventPublisher
{
    /// <summary>
    /// Queues an integration event in the outbox. Events without a correlation id are stamped with the
    /// correlation id of the current request (<c>X-Correlation-ID</c>).
    /// </summary>
    ValueTask PublishAsync<TEvent>(TEvent integrationEvent)
        where TEvent : class;
}

/// <summary>
/// Records which integration events a consumer has already handled, so redelivered messages
/// are not processed twice (idempotent consumers).
/// </summary>
public interface IProcessedEventStore
{
    Task<bool> HasBeenProcessedAsync(Guid eventId, string consumer, CancellationToken cancellationToken);

    /// <summary>Marks the event as processed. Persisted with the next <see cref="IUnitOfWork.SaveChangesAsync"/>.</summary>
    void MarkProcessed(Guid eventId, string consumer);
}

/// <summary>Distributed cache (Redis). Never the system of record.</summary>
public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken);

    Task SetAsync<T>(string key, T value, TimeSpan? timeToLive, CancellationToken cancellationToken);

    Task RemoveAsync(string key, CancellationToken cancellationToken);
}
