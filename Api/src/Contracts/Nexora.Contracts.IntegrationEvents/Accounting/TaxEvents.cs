namespace Nexora.Contracts.IntegrationEvents.Accounting;

/// <summary>
/// Published by Accounting Configuration when a tax code or one of its rate versions changes (TaxConfiguration.md §1.3).
/// Consumers re-read the code through <c>TaxService.GetCodes</c>; the event carries no rates.
/// </summary>
/// <param name="TaxCodeId">The tax code.</param>
/// <param name="Code">Current code.</param>
/// <param name="Change"><c>Created</c>, <c>Updated</c>, <c>Deactivated</c>, <c>Reactivated</c>, <c>RateAdded</c>, <c>RateChanged</c> or <c>RateRemoved</c>.</param>
/// <param name="RateVersionId">The rate version of a rate change, otherwise null.</param>
/// <param name="EffectiveFrom">Effective-from date of that rate version, otherwise null.</param>
public sealed record TaxCodeChangedV1(Guid TaxCodeId, string Code, string Change, Guid? RateVersionId, DateOnly? EffectiveFrom) : IntegrationEvent;

/// <summary>
/// Published by Accounting Configuration when an HSN / SAC code is created, changed or (de)activated (TaxConfiguration.md §1.4,
/// Phase4_C4_Task_Plan.md W18 / R-C3-b). Consumers that cache the company's tax catalogue drop their entry and re-read it.
/// </summary>
/// <param name="HsnCodeId">The HSN / SAC code.</param>
/// <param name="Code">Current code.</param>
/// <param name="Change"><c>Created</c>, <c>Updated</c>, <c>Deactivated</c> or <c>Reactivated</c>.</param>
/// <param name="Active">Whether the code is active after the change.</param>
public sealed record HsnCodeChangedV1(Guid HsnCodeId, string Code, string Change, bool Active) : IntegrationEvent;

/// <summary>
/// Published by Accounting Configuration when a company's or branch's GST registration changes (TaxConfiguration.md §1.2).
/// The GSTIN is never sent; consumers read it through <c>TaxService.GetRegistration</c>.
/// </summary>
/// <param name="RegistrationId">The registration.</param>
/// <param name="UnitId">The company or unit it belongs to.</param>
/// <param name="Change"><c>Created</c>, <c>Updated</c>, <c>Deactivated</c> or <c>Reactivated</c>.</param>
/// <param name="Active">Whether the registration is active after the change.</param>
public sealed record TaxRegistrationChangedV1(Guid RegistrationId, Guid UnitId, string Change, bool Active) : IntegrationEvent;
