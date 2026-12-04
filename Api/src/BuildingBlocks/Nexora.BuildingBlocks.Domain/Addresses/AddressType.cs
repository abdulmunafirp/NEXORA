namespace Nexora.BuildingBlocks.Domain.Addresses;

/// <summary>Owner kinds an address type may be used for (<see cref="AddressType.AppliesTo"/>).</summary>
public static class AddressOwnerKinds
{
    public const string Organization = "Organization";
    public const string Party = "Party";
    public const string Customer = "Customer";
}

/// <summary>Codes of the standard address types seeded in every service that stores addresses.</summary>
public static class AddressTypeCodes
{
    public const string Registered = "REGISTERED";
    public const string Billing = "BILLING";
    public const string Shipping = "SHIPPING";
    public const string Correspondence = "CORRESPONDENCE";
}

/// <summary>
/// Lookup of address purposes (table <c>address_types</c>, keyed by code). <see cref="AppliesTo"/> lists the owner
/// kinds (<see cref="AddressOwnerKinds"/>) the type may be used for, so new owners and types need no schema change.
/// </summary>
public sealed class AddressType
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;
    public const int AppliesToMaxLength = 200;

    private AddressType()
    {
    }

    public AddressType(string code, string name, string appliesTo, int sortOrder)
    {
        Code = code;
        Name = name;
        AppliesTo = appliesTo;
        SortOrder = sortOrder;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>Comma-separated owner kinds, e.g. <c>Organization,Party,Customer</c>.</summary>
    public string AppliesTo { get; private set; } = string.Empty;

    public int SortOrder { get; private set; }

    public bool Active { get; private set; } = true;

    /// <summary>Whether the type may be used for the given owner kind.</summary>
    public bool AppliesToOwner(string ownerKind) =>
        AppliesTo.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Contains(ownerKind, StringComparer.Ordinal);

    /// <summary>The standard types (all owner kinds).</summary>
    public static IReadOnlyList<AddressType> Standard { get; } =
    [
        new(AddressTypeCodes.Registered, "Registered", AllOwners, 10),
        new(AddressTypeCodes.Billing, "Billing", AllOwners, 20),
        new(AddressTypeCodes.Shipping, "Shipping", AllOwners, 30),
        new(AddressTypeCodes.Correspondence, "Correspondence", AllOwners, 40),
    ];

    private const string AllOwners = AddressOwnerKinds.Organization + "," + AddressOwnerKinds.Party + "," + AddressOwnerKinds.Customer;
}
