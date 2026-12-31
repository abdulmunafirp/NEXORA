using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Tax;

/// <summary>Registration types of a GST registration (TaxConfiguration.md §1.2).</summary>
public static class TaxRegistrationTypes
{
    public const string Regular = "Regular";
    public const string Composition = "Composition";

    public static IReadOnlyList<string> All { get; } = [Regular, Composition];
}

/// <summary>Kinds of a tax code (TaxConfiguration.md §1.3).</summary>
public static class TaxCodeKinds
{
    public const string Goods = "Goods";
    public const string Service = "Service";

    public static IReadOnlyList<string> All { get; } = [Goods, Service];
}

/// <summary>Treatments of a tax code: only <c>Taxable</c> codes produce components (TaxConfiguration.md §1.3).</summary>
public static class TaxTreatments
{
    public const string Taxable = "Taxable";
    public const string Exempt = "Exempt";
    public const string NilRated = "NilRated";
    public const string NonGst = "NonGst";

    public static IReadOnlyList<string> All { get; } = [Taxable, Exempt, NilRated, NonGst];
}

/// <summary>Kinds of a classification code: HSN (goods) or SAC (services, codes starting with 99) – TaxConfiguration.md §1.4.</summary>
public static class HsnKinds
{
    public const string Hsn = "HSN";
    public const string Sac = "SAC";

    public static IReadOnlyList<string> All { get; } = [Hsn, Sac];

    /// <summary>The tax-code kind an HSN / SAC kind requires.</summary>
    public static string TaxCodeKindFor(string kind) => kind == Sac ? TaxCodeKinds.Service : TaxCodeKinds.Goods;
}

/// <summary>Error codes raised by the tax domain (answered 400 by the application, TaxConfiguration.md §1.2–§1.4).</summary>
public static class TaxDomainErrors
{
    public const string RegistrationInvalid = "tax.registration_invalid";
    public const string CodeInvalid = "tax.code_invalid";
    public const string RateInvalid = "tax.rate_invalid";
    public const string RateNotZero = "tax.rate_not_zero";
    public const string HsnInvalid = "tax.hsn_invalid";
}

/// <summary>
/// The company's own GST registration for a state, assigned to the company or a unit below it (TaxConfiguration.md §1.2,
/// Phase4_Database_Design.md §5.3). The GSTIN and the unit never change; a new GSTIN is a new registration. Never deleted.
/// </summary>
public sealed class TaxRegistration : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int NameMaxLength = 200;

    private TaxRegistration()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid UnitId { get; private set; }

    /// <summary>Sensitive: masked in lists and audit values.</summary>
    public string Gstin { get; private set; } = string.Empty;

    public Guid RegionId { get; private set; }

    public string RegistrationType { get; private set; } = TaxRegistrationTypes.Regular;

    public string LegalName { get; private set; } = string.Empty;

    public string? TradeName { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    public DateOnly? EffectiveTo { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    /// <remarks>The GSTIN is normalised and already validated (pattern, check character, active region) by the application.</remarks>
    public static TaxRegistration Create(Guid organizationId, Guid unitId, string gstin, Guid regionId, string registrationType, string legalName,
        string? tradeName, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        var registration = new TaxRegistration
        {
            Id = Guid.CreateVersion7(),
            OrganizationId = organizationId,
            UnitId = unitId,
            Gstin = gstin,
            RegionId = regionId,
            Active = true,
        };
        registration.Apply(registrationType, legalName, tradeName, effectiveFrom, effectiveTo);
        return registration;
    }

    public void Apply(string registrationType, string legalName, string? tradeName, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        if (!TaxRegistrationTypes.All.Contains(registrationType))
        {
            throw new DomainException(TaxDomainErrors.RegistrationInvalid, "The registration type must be Regular or Composition.");
        }

        if (effectiveTo is { } to && to < effectiveFrom)
        {
            throw new DomainException(TaxDomainErrors.RegistrationInvalid, "The effective-to date cannot be before the effective-from date.");
        }

        RegistrationType = registrationType;
        LegalName = Text(legalName, NameMaxLength, "legal name") ?? throw new DomainException(TaxDomainErrors.RegistrationInvalid, "The legal name is required.");
        TradeName = Text(tradeName, NameMaxLength, "trade name");
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
    }

    public void SetActive(bool active) => Active = active;

    /// <summary>Whether the registration applies on <paramref name="date"/> (active and inside its dates).</summary>
    public bool InForceOn(DateOnly date) => Active && EffectiveFrom <= date && (EffectiveTo is null || EffectiveTo >= date);

    /// <summary>Whether the date ranges of two registrations overlap (both inclusive; an open end is infinity).</summary>
    public static bool Overlaps(DateOnly fromA, DateOnly? toA, DateOnly fromB, DateOnly? toB) =>
        fromA <= (toB ?? DateOnly.MaxValue) && fromB <= (toA ?? DateOnly.MaxValue);

    internal static string? Text(string? value, int maxLength, string what)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= maxLength ? trimmed : throw new DomainException(TaxDomainErrors.RegistrationInvalid, $"The {what} may have at most {maxLength} characters.");
    }
}

/// <summary>
/// A GST rate code of a company (TaxConfiguration.md §1.3, Phase4_Database_Design.md §5.4) with its dated rate versions.
/// Holds no ledger accounts: tax accounts come from the accounting-event mappings.
/// </summary>
public sealed class TaxCode : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;

    private readonly List<TaxRateVersion> _rates = [];

    private TaxCode()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string Kind { get; private set; } = TaxCodeKinds.Goods;

    public string Treatment { get; private set; } = TaxTreatments.Taxable;

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public IReadOnlyList<TaxRateVersion> Rates => _rates;

    public bool IsTaxable => Treatment == TaxTreatments.Taxable;

    public static TaxCode Create(Guid organizationId, string code, string name, string kind, string treatment, DateOnly firstEffectiveFrom, decimal ratePercent, decimal? cessPercent)
    {
        var taxCode = new TaxCode { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true };
        taxCode.Apply(code, name, kind, treatment);
        taxCode.AddRate(firstEffectiveFrom, ratePercent, cessPercent);
        return taxCode;
    }

    /// <summary>Applies the editable attributes. A treatment change must keep every rate valid for it.</summary>
    public void Apply(string code, string name, string kind, string treatment)
    {
        var trimmedCode = (code ?? string.Empty).Trim();
        if (trimmedCode.Length == 0 || trimmedCode.Length > CodeMaxLength || !trimmedCode.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
        {
            throw new DomainException(TaxDomainErrors.CodeInvalid, "The tax code must be 1-30 letters, digits, '_', '-' or '.'.");
        }

        var trimmedName = (name ?? string.Empty).Trim();
        if (trimmedName.Length == 0 || trimmedName.Length > NameMaxLength)
        {
            throw new DomainException(TaxDomainErrors.CodeInvalid, $"The name is required (at most {NameMaxLength} characters).");
        }

        if (!TaxCodeKinds.All.Contains(kind))
        {
            throw new DomainException(TaxDomainErrors.CodeInvalid, "The kind must be Goods or Service.");
        }

        if (!TaxTreatments.All.Contains(treatment))
        {
            throw new DomainException(TaxDomainErrors.CodeInvalid, $"The treatment must be one of {string.Join(", ", TaxTreatments.All)}.");
        }

        if (treatment != TaxTreatments.Taxable && _rates.Any(r => r.RatePercent != 0 || (r.CessPercent ?? 0) != 0))
        {
            throw new DomainException(TaxDomainErrors.RateNotZero, "Exempt, nil-rated and non-GST codes have rate 0; their rate versions must be 0.");
        }

        Code = trimmedCode.ToUpperInvariant();
        Name = trimmedName;
        Kind = kind;
        Treatment = treatment;
    }

    public void SetActive(bool active) => Active = active;

    public TaxRateVersion AddRate(DateOnly effectiveFrom, decimal ratePercent, decimal? cessPercent)
    {
        CheckRate(ratePercent, cessPercent);
        if (_rates.Any(r => r.EffectiveFrom == effectiveFrom))
        {
            throw new DomainException(TaxDomainErrors.RateInvalid, "A rate version with this effective-from date already exists.");
        }

        var version = TaxRateVersion.Create(Id, effectiveFrom, ratePercent, cessPercent);
        _rates.Add(version);
        return version;
    }

    /// <summary>Changes a future version (the application has checked that it is not in effect yet).</summary>
    public void ChangeRate(TaxRateVersion version, DateOnly effectiveFrom, decimal ratePercent, decimal? cessPercent)
    {
        ArgumentNullException.ThrowIfNull(version);
        CheckRate(ratePercent, cessPercent);
        if (_rates.Any(r => r.Id != version.Id && r.EffectiveFrom == effectiveFrom))
        {
            throw new DomainException(TaxDomainErrors.RateInvalid, "A rate version with this effective-from date already exists.");
        }

        version.Change(effectiveFrom, ratePercent, cessPercent);
    }

    /// <summary>Removes a future version; the last remaining version cannot be removed.</summary>
    public void RemoveRate(TaxRateVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (_rates.Count <= 1)
        {
            throw new DomainException(TaxDomainErrors.RateInvalid, "A tax code keeps at least one rate version.");
        }

        _rates.Remove(version);
    }

    /// <summary>The version in force on <paramref name="date"/>: the latest with effective-from on or before it.</summary>
    public TaxRateVersion? RateOn(DateOnly date) => _rates.Where(r => r.EffectiveFrom <= date).MaxBy(r => r.EffectiveFrom);

    private void CheckRate(decimal ratePercent, decimal? cessPercent)
    {
        if (ratePercent is < 0 or > 100 || decimal.Round(ratePercent, 4) != ratePercent
            || cessPercent is < 0 or > 100 || (cessPercent is { } cess && decimal.Round(cess, 4) != cess))
        {
            throw new DomainException(TaxDomainErrors.RateInvalid, "Rates are percentages from 0 to 100 with at most 4 decimals.");
        }

        if (Treatment != TaxTreatments.Taxable && (ratePercent != 0 || (cessPercent ?? 0) != 0))
        {
            throw new DomainException(TaxDomainErrors.RateNotZero, "Exempt, nil-rated and non-GST codes have rate 0.");
        }
    }
}

/// <summary>
/// A dated GST rate of a tax code (Phase4_Database_Design.md §5.5). A version in effect (effective-from on or before the
/// company's today) is immutable – the database trigger <c>tax_rate_versions_guard</c> is the backstop.
/// </summary>
public sealed class TaxRateVersion : IAuditableEntity
{
    private TaxRateVersion()
    {
    }

    public Guid Id { get; private set; }

    public Guid TaxCodeId { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    public decimal RatePercent { get; private set; }

    public decimal? CessPercent { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    /// <summary>Not stored: the table keeps the creation pair only.</summary>
    public DateTimeOffset? ModifiedAt { get; private set; }

    /// <summary>Not stored: the table keeps the creation pair only.</summary>
    public string? ModifiedBy { get; private set; }

    internal static TaxRateVersion Create(Guid taxCodeId, DateOnly effectiveFrom, decimal ratePercent, decimal? cessPercent) => new()
    {
        Id = Guid.CreateVersion7(),
        TaxCodeId = taxCodeId,
        EffectiveFrom = effectiveFrom,
        RatePercent = ratePercent,
        CessPercent = cessPercent is 0 ? null : cessPercent,
    };

    internal void Change(DateOnly effectiveFrom, decimal ratePercent, decimal? cessPercent)
    {
        EffectiveFrom = effectiveFrom;
        RatePercent = ratePercent;
        CessPercent = cessPercent is 0 ? null : cessPercent;
    }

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
}

/// <summary>
/// An HSN (goods) or SAC (services) code of a company with its default tax code (TaxConfiguration.md §1.4,
/// Phase4_Database_Design.md §5.6).
/// </summary>
public sealed class HsnCode : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int DescriptionMaxLength = 300;

    private HsnCode()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Kind { get; private set; } = HsnKinds.Hsn;

    public string Description { get; private set; } = string.Empty;

    public Guid DefaultTaxCodeId { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static bool IsValidCode(string? code) => code is { Length: >= 4 and <= 8 } && code.All(char.IsAsciiDigit);

    public static HsnCode Create(Guid organizationId, string code, string kind, string description, TaxCode defaultTaxCode)
    {
        var hsn = new HsnCode { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true };
        hsn.Apply(code, kind, description, defaultTaxCode);
        return hsn;
    }

    /// <summary>Applies the attributes; the default tax code must match the kind (the application answers 400 <c>tax.hsn_kind_mismatch</c> first).</summary>
    public void Apply(string code, string kind, string description, TaxCode defaultTaxCode)
    {
        ArgumentNullException.ThrowIfNull(defaultTaxCode);
        var trimmed = (code ?? string.Empty).Trim();
        if (!IsValidCode(trimmed))
        {
            throw new DomainException(TaxDomainErrors.HsnInvalid, "HSN / SAC codes are 4-8 digits.");
        }

        if (!HsnKinds.All.Contains(kind) || (kind == HsnKinds.Sac && !trimmed.StartsWith("99", StringComparison.Ordinal)))
        {
            throw new DomainException(TaxDomainErrors.HsnInvalid, "The kind must be HSN or SAC; SAC codes start with 99.");
        }

        var text = (description ?? string.Empty).Trim();
        if (text.Length == 0 || text.Length > DescriptionMaxLength)
        {
            throw new DomainException(TaxDomainErrors.HsnInvalid, $"The description is required (at most {DescriptionMaxLength} characters).");
        }

        Code = trimmed;
        Kind = kind;
        Description = text;
        DefaultTaxCodeId = defaultTaxCode.Id;
    }

    public void SetActive(bool active) => Active = active;
}
