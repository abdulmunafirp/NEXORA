namespace Nexora.Contracts.IntegrationEvents.Organizations;

/// <summary>Published by User Administration when an organisation unit is created (OrganizationManagement.md §1.4).</summary>
/// <param name="UnitId">New unit.</param>
/// <param name="ParentId">Parent unit (<c>null</c> for the root).</param>
/// <param name="TypeCode">Unit type code, e.g. <c>COMPANY</c>.</param>
/// <param name="Code">Unique unit code.</param>
/// <param name="Name">Display name.</param>
/// <param name="BaseCurrencyCode">ISO 4217 base currency (financial entities only).</param>
/// <param name="IsFinancialEntity">Whether the unit owns a base currency and accounting data.</param>
public sealed record OrganizationCreatedV1(
    Guid UnitId,
    Guid? ParentId,
    string TypeCode,
    string Code,
    string Name,
    string? BaseCurrencyCode,
    bool IsFinancialEntity) : IntegrationEvent;

/// <summary>Published by User Administration when an organisation unit's details change.</summary>
/// <param name="UnitId">Changed unit.</param>
/// <param name="Code">Unit code (immutable, for consumers' convenience).</param>
/// <param name="Name">Current display name.</param>
/// <param name="BaseCurrencyCode">Current base currency (financial entities only).</param>
/// <param name="ChangedFields">Names of the fields that changed.</param>
public sealed record OrganizationUpdatedV1(
    Guid UnitId,
    string Code,
    string Name,
    string? BaseCurrencyCode,
    IReadOnlyList<string> ChangedFields) : IntegrationEvent;

/// <summary>Published by User Administration when an organisation unit is deactivated or reactivated.</summary>
/// <param name="UnitId">Changed unit.</param>
/// <param name="Status">New status: <c>Active</c> or <c>Inactive</c>.</param>
public sealed record OrganizationStatusChangedV1(Guid UnitId, string Status) : IntegrationEvent;

/// <summary>Values of <see cref="OrganizationStatusChangedV1.Status"/> (the V1 wire format; the database stores a boolean <c>active</c>).</summary>
public static class OrganizationStatusValues
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    /// <summary>The V1 status string for an <c>active</c> flag.</summary>
    public static string From(bool active) => active ? Active : Inactive;
}
