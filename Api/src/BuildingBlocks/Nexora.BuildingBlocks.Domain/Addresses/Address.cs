using System.Text.RegularExpressions;

namespace Nexora.BuildingBlocks.Domain.Addresses;

/// <summary>Editable fields of an address as entered (before trimming and validation).</summary>
public sealed record AddressDetails(
    string? Line1,
    string? Line2,
    string? City,
    string? Region,
    string? PostalCode,
    string? CountryCode);

/// <summary>
/// A postal address (next_step.md 2026-11-21, NS2-2/NS2-4): a reusable entity stored in each service's own
/// <c>addresses</c> table. Owners (organisation units now; parties and customers later) link to it through their own
/// link table, which also carries the address type, so one address row belongs to exactly one owner.
/// </summary>
public sealed partial class Address : Entity<Guid>, IAuditableEntity
{
    public const int LineMaxLength = 200;
    public const int CityMaxLength = 100;
    public const int RegionMaxLength = 100;
    public const int PostalCodeMaxLength = 20;
    public const int CountryCodeLength = 2;

    private Address()
    {
    }

    public string Line1 { get; private set; } = string.Empty;

    public string? Line2 { get; private set; }

    public string? City { get; private set; }

    /// <summary>State, province, emirate or region.</summary>
    public string? Region { get; private set; }

    public string? PostalCode { get; private set; }

    /// <summary>ISO 3166-1 alpha-2 country code (upper case), optional.</summary>
    public string? CountryCode { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public DateTimeOffset? ModifiedAt { get; private set; }

    public string? ModifiedBy { get; private set; }

    /// <summary>Creates a validated address.</summary>
    public static Address Create(AddressDetails details)
    {
        var address = new Address { Id = Guid.CreateVersion7() };
        address.Update(details);
        return address;
    }

    /// <summary>Replaces every field; line 1 is required, the country (when given) must be two letters.</summary>
    public void Update(AddressDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        Line1 = Optional(details.Line1, LineMaxLength, "line 1")
            ?? throw new DomainException("address.line1_required", "Address line 1 is required.");
        Line2 = Optional(details.Line2, LineMaxLength, "line 2");
        City = Optional(details.City, CityMaxLength, "city");
        Region = Optional(details.Region, RegionMaxLength, "state / region");
        PostalCode = Optional(details.PostalCode, PostalCodeMaxLength, "postal code");
        CountryCode = Country(details.CountryCode);
    }

    /// <summary>Whether the stored fields equal <paramref name="details"/> after normalisation.</summary>
    public bool Matches(AddressDetails details)
    {
        var other = Create(details);
        return (Line1, Line2, City, Region, PostalCode, CountryCode) == (other.Line1, other.Line2, other.City, other.Region, other.PostalCode, other.CountryCode);
    }

    /// <summary>One-line text for summaries and audit values, e.g. "Line 1, Line 2, City, Region 12345, AE".</summary>
    public string ToSingleLine() =>
        string.Join(", ", new[] { Line1, Line2, City, string.Join(' ', new[] { Region, PostalCode }.Where(p => p is not null)), CountryCode }
            .Where(p => !string.IsNullOrEmpty(p)));

    void IAuditableEntity.MarkCreated(DateTimeOffset at, string? by)
    {
        CreatedAt = at;
        CreatedBy = by;
    }

    void IAuditableEntity.MarkModified(DateTimeOffset at, string? by)
    {
        ModifiedAt = at;
        ModifiedBy = by;
    }

    private static string? Optional(string? value, int maxLength, string field)
    {
        var trimmed = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return trimmed is not null && trimmed.Length > maxLength
            ? throw new DomainException("address.field_too_long", $"The address {field} must not exceed {maxLength} characters.")
            : trimmed;
    }

    private static string? Country(string? value)
    {
        var code = string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();
        return code is null || CountryPattern().IsMatch(code)
            ? code
            : throw new DomainException("address.country_invalid", "The country must be a two-letter ISO 3166-1 code, e.g. AE.");
    }

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryPattern();
}
