using FluentValidation;
using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.BuildingBlocks.Application.Addresses;

/// <summary>An address sent by a client for one address type of its owner.</summary>
public sealed record AddressInput(
    string AddressTypeCode,
    string? Line1,
    string? Line2,
    string? City,
    string? Region,
    string? PostalCode,
    string? CountryCode)
{
    /// <summary>The domain fields of this input.</summary>
    public AddressDetails ToDetails() => new(Line1, Line2, City, Region, PostalCode, CountryCode);
}

/// <summary>An address of an owner, with its type.</summary>
public sealed record AddressDto(
    Guid Id,
    string AddressTypeCode,
    string Line1,
    string? Line2,
    string? City,
    string? Region,
    string? PostalCode,
    string? CountryCode)
{
    public static AddressDto From(string addressTypeCode, Address address) => new(
        address.Id, addressTypeCode, address.Line1, address.Line2, address.City, address.Region, address.PostalCode, address.CountryCode);
}

/// <summary>An address type a client may choose (<c>GET …/address-types</c>).</summary>
public sealed record AddressTypeDto(string Code, string Name, int SortOrder);

/// <summary>Field rules of one address (the domain re-checks them).</summary>
public sealed class AddressInputValidator : AbstractValidator<AddressInput>
{
    public AddressInputValidator()
    {
        RuleFor(a => a.AddressTypeCode).NotEmpty().MaximumLength(AddressType.CodeMaxLength)
            .WithErrorCode("address.type_required").WithMessage("Choose an address type.");
        RuleFor(a => a.Line1).NotEmpty().WithErrorCode("address.line1_required").WithMessage("Address line 1 is required.")
            .MaximumLength(Address.LineMaxLength);
        RuleFor(a => a.Line2).MaximumLength(Address.LineMaxLength);
        RuleFor(a => a.City).MaximumLength(Address.CityMaxLength);
        RuleFor(a => a.Region).MaximumLength(Address.RegionMaxLength);
        RuleFor(a => a.PostalCode).MaximumLength(Address.PostalCodeMaxLength);
        RuleFor(a => a.CountryCode).Must(c => c!.Trim().Length == 2 && c.Trim().All(char.IsAsciiLetter)).When(a => !string.IsNullOrWhiteSpace(a.CountryCode))
            .WithErrorCode("address.country_invalid").WithMessage("The country must be a two-letter ISO 3166-1 code, e.g. AE.");
    }
}

/// <summary>Rules for the full address list of one owner.</summary>
public static class AddressListRules
{
    /// <summary>At most one address per type (case-insensitive type codes); empty entries are reported by their own rule.</summary>
    public static bool HasUniqueTypes(IReadOnlyCollection<AddressInput?>? addresses)
    {
        var codes = addresses?.Where(a => a is not null).Select(a => a!.AddressTypeCode?.Trim().ToUpperInvariant()).ToList() ?? [];
        return codes.Distinct().Count() == codes.Count;
    }
}
