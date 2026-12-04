namespace Nexora.Contracts.IntegrationEvents.Sample;

/// <summary>
/// Published by the Sample service when a sample item is created.
/// Used by the platform template to prove outbox → RabbitMQ → inbox delivery.
/// </summary>
/// <param name="ItemId">Identifier of the created item.</param>
/// <param name="Name">Name of the created item.</param>
public sealed record SampleItemCreatedV1(Guid ItemId, string Name) : IntegrationEvent;
