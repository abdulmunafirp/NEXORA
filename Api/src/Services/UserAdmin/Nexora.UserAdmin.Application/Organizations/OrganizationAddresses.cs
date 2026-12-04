using System.Text.Encodings.Web;
using System.Text.Json;
using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Application.Organizations;

/// <summary>Address types offered for organisation units (<c>GET /api/v1/organizations/address-types</c>).</summary>
public sealed record ListOrganizationAddressTypes;

/// <summary>Applies a client's address list to a unit (next_step.md 2026-11-21, NS2-2/NS2-4).</summary>
internal static class OrganizationAddresses
{
    /// <summary>
    /// Checks every type code against the active address types for organisations (400 <c>address.type_unknown</c>),
    /// replaces the unit's addresses and schedules the rows of removed addresses for deletion.
    /// </summary>
    public static async Task ApplyAsync(OrganizationUnit unit, IReadOnlyList<AddressInput> inputs, IOrganizationRepository repository, CancellationToken cancellationToken)
    {
        // Types the unit already uses stay allowed even if they were deactivated since, so unrelated edits keep working.
        var allowed = (await repository.ListAddressTypesAsync(cancellationToken))
            .Where(t => t.Active && t.AppliesToOwner(AddressOwnerKinds.Organization))
            .Select(t => t.Code)
            .Concat(unit.Addresses.Select(a => a.AddressTypeCode))
            .ToHashSet(StringComparer.Ordinal);
        var unknown = inputs.Select(i => i.AddressTypeCode.Trim().ToUpperInvariant()).FirstOrDefault(code => !allowed.Contains(code));
        if (unknown is not null)
        {
            RuleViolations.ThrowIfAny([RuleViolations.Violation("address.type_unknown", "addresses", $"'{unknown}' is not an address type for organisation units.")]);
        }

        var removed = unit.ReplaceAddresses(inputs.Select(i => new OrganizationAddressInput(i.AddressTypeCode, i.ToDetails())).ToList());
        repository.RemoveAddresses(removed);
    }

    private static readonly JsonSerializerOptions SummaryJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Audit value of the address list: every field of every address as JSON, ordered by type (null when there is
    /// none). Field-exact on purpose: the update handler saves only when the audit snapshot changes, so moving a value
    /// from one field to another (e.g. line 2 → city) must change it.
    /// </summary>
    public static string? Summary(OrganizationUnit unit) =>
        unit.Addresses.Count == 0
            ? null
            : JsonSerializer.Serialize(
                unit.Addresses.OrderBy(a => a.AddressTypeCode, StringComparer.Ordinal).Select(a => new
                {
                    type = a.AddressTypeCode,
                    line1 = a.Address.Line1,
                    line2 = a.Address.Line2,
                    city = a.Address.City,
                    region = a.Address.Region,
                    postalCode = a.Address.PostalCode,
                    countryCode = a.Address.CountryCode,
                }),
                SummaryJson);
}

/// <summary>Query handler of <see cref="ListOrganizationAddressTypes"/>.</summary>
public static class ListOrganizationAddressTypesHandler
{
    public static async Task<IReadOnlyList<AddressTypeDto>> Handle(ListOrganizationAddressTypes query, IOrganizationRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListAddressTypesAsync(cancellationToken))
            .Where(t => t.Active && t.AppliesToOwner(AddressOwnerKinds.Organization))
            .OrderBy(t => t.SortOrder)
            .Select(t => new AddressTypeDto(t.Code, t.Name, t.SortOrder))
            .ToList();
}
