namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>Published by the Accounting Engine when a customer / supplier (party) is created (ReceivablesPayables.md §1.1).</summary>
/// <param name="PartyId">The party.</param>
/// <param name="Code">Party code as typed.</param>
/// <param name="Name">Display name.</param>
/// <param name="PartyType"><c>Customer</c>, <c>Supplier</c> or <c>Both</c>.</param>
/// <param name="Category">Category code (mapping dimension), when any.</param>
/// <param name="ReceivableAccountId">Receivable control account (customers).</param>
/// <param name="PayableAccountId">Payable control account (suppliers).</param>
public sealed record PartyCreatedV1(Guid PartyId, string Code, string Name, string PartyType, string? Category, Guid? ReceivableAccountId, Guid? PayableAccountId) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when a party's details change.</summary>
/// <param name="PartyId">The party.</param>
/// <param name="Code">Current code.</param>
/// <param name="Name">Current name.</param>
/// <param name="ChangedFields">Names of the fields that changed (the tax id value is never sent).</param>
public sealed record PartyUpdatedV1(Guid PartyId, string Code, string Name, IReadOnlyList<string> ChangedFields) : IntegrationEvent;

/// <summary>Published by the Accounting Engine when a party is deactivated or reactivated.</summary>
/// <param name="PartyId">The party.</param>
/// <param name="Active">Whether the party is active after the change.</param>
public sealed record PartyStatusChangedV1(Guid PartyId, bool Active) : IntegrationEvent;
