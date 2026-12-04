namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>Published by Accounting Configuration when an event mapping rule is created, changed, deactivated or reactivated (AccountingEventMapping.md §1.2).</summary>
/// <param name="MappingId">The rule.</param>
/// <param name="EventCode">Event the rule maps.</param>
/// <param name="Component">Component of the rule.</param>
/// <param name="Side"><c>Dr</c> or <c>Cr</c>.</param>
/// <param name="Change"><c>Created</c>, <c>Updated</c>, <c>Deactivated</c> or <c>Reactivated</c>.</param>
public sealed record AccountingMappingChangedV1(Guid MappingId, string EventCode, string Component, string Side, string Change) : IntegrationEvent;
