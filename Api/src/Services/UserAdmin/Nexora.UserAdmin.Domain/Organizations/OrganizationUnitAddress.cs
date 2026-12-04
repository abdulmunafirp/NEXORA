using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.UserAdmin.Domain.Organizations;

/// <summary>
/// Link of an organisation unit to one of its addresses (table <c>organization_unit_addresses</c>): foreign keys to
/// the unit, the reusable <see cref="Address"/> row and the <see cref="AddressType"/>; at most one address per type per
/// unit, and each address row belongs to exactly one link.
/// </summary>
public sealed class OrganizationUnitAddress
{
    private OrganizationUnitAddress()
    {
    }

    internal OrganizationUnitAddress(Guid organizationUnitId, string addressTypeCode, Address address)
    {
        Id = Guid.CreateVersion7();
        OrganizationUnitId = organizationUnitId;
        AddressTypeCode = addressTypeCode;
        Address = address;
        AddressId = address.Id;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public string AddressTypeCode { get; private set; } = string.Empty;

    public Guid AddressId { get; private set; }

    public Address Address { get; private set; } = null!;
}

/// <summary>An address wanted for one address type of a unit (create/update input).</summary>
public sealed record OrganizationAddressInput(string AddressTypeCode, AddressDetails Details);
