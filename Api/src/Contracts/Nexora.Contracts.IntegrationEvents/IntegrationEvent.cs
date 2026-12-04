namespace Nexora.Contracts.IntegrationEvents;

/// <summary>
/// Marker and metadata contract for every integration event published between NEXORA services.
/// </summary>
/// <remarks>
/// Versioning rules:
/// <list type="bullet">
/// <item>Event type names end with a version suffix (<c>V1</c>, <c>V2</c>).</item>
/// <item>Additive, optional fields may be added to an existing version.</item>
/// <item>Any breaking change creates a new version; publishers emit both versions until all consumers move.</item>
/// </list>
/// </remarks>
public interface IIntegrationEvent
{
    /// <summary>Unique event identifier. Consumers use it to discard duplicates.</summary>
    Guid EventId { get; }

    /// <summary>When the business fact occurred (UTC).</summary>
    DateTimeOffset OccurredAt { get; }

    /// <summary>Correlation identifier of the originating request, for end-to-end tracing.</summary>
    string? CorrelationId { get; }

    /// <summary>Organisation the event belongs to, when applicable.</summary>
    Guid? OrganizationId { get; }

    /// <summary>User who triggered the event, when applicable.</summary>
    string? UserId { get; }
}

/// <summary>Base record for integration events, providing the standard metadata.</summary>
public abstract record IntegrationEvent : IIntegrationEvent
{
    public Guid EventId { get; init; } = Guid.CreateVersion7();

    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;

    public string? CorrelationId { get; init; }

    public Guid? OrganizationId { get; init; }

    public string? UserId { get; init; }
}
