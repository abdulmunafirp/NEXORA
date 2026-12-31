using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Tax;

/// <summary>Intra-state GST components of a region (TaxConfiguration.md §1.1).</summary>
public static class IntraStateComponents
{
    public const string Sgst = "SGST";
    public const string Utgst = "UTGST";

    public static IReadOnlyList<string> All { get; } = [Sgst, Utgst];
}

/// <summary>
/// A tax region: a GST state or union territory code of a country (TaxConfiguration.md §1.1, Phase4_Database_Design.md §5.2).
/// Global reference data, maintained only by the seed file; a code missing from the file is set inactive, never deleted.
/// </summary>
public sealed class TaxRegion
{
    public const int CodeMaxLength = 10;
    public const int NameMaxLength = 100;

    private TaxRegion()
    {
        CountryCode = string.Empty;
        Code = string.Empty;
        Name = string.Empty;
        IntraStateComponent = IntraStateComponents.Sgst;
    }

    public Guid Id { get; private set; }

    public string CountryCode { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string IntraStateComponent { get; private set; }

    public bool Active { get; private set; } = true;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ModifiedAt { get; private set; }

    public uint RowVersion { get; private set; }

    public static TaxRegion Create(string countryCode, string code, string name, string intraStateComponent, bool active, DateTimeOffset at)
    {
        var region = new TaxRegion
        {
            Id = Guid.CreateVersion7(),
            CountryCode = Required(countryCode, 2, "country code").ToUpperInvariant(),
            Code = Required(code, CodeMaxLength, "code"),
            CreatedAt = at,
        };
        region.Apply(name, intraStateComponent, active, at);
        region.ModifiedAt = null;
        return region;
    }

    /// <summary>Applies the seed file's values; returns true when anything changed.</summary>
    public bool UpdateFromSeed(string name, string intraStateComponent, bool active, DateTimeOffset at)
    {
        if (Name == name.Trim() && IntraStateComponent == intraStateComponent && Active == active)
        {
            return false;
        }

        Apply(name, intraStateComponent, active, at);
        return true;
    }

    /// <summary>The code is no longer in the seed file.</summary>
    public bool Retire(DateTimeOffset at)
    {
        if (!Active)
        {
            return false;
        }

        Active = false;
        ModifiedAt = at;
        return true;
    }

    private void Apply(string name, string intraStateComponent, bool active, DateTimeOffset at)
    {
        if (!IntraStateComponents.All.Contains(intraStateComponent))
        {
            throw new DomainException("tax.region_component_invalid", "The intra-state component must be SGST or UTGST.");
        }

        Name = Required(name, NameMaxLength, "name");
        IntraStateComponent = intraStateComponent;
        Active = active;
        ModifiedAt = at;
    }

    private static string Required(string? value, int maxLength, string what)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > maxLength)
        {
            throw new DomainException("tax.region_invalid", $"The tax region {what} is required (at most {maxLength} characters).");
        }

        return trimmed;
    }
}
