using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Domain.Addresses;

namespace Nexora.UserAdmin.Domain.Organizations;

/// <summary>
/// One node of the organisation hierarchy (OrganizationManagement.md §1.2). Code is immutable; re-parenting is not
/// supported in Phase 1 (Q9). <see cref="Path"/> (<c>/rootId/.../id/</c>) and <see cref="Depth"/> support subtree queries.
/// </summary>
public sealed class OrganizationUnit : AuditableAggregateRoot<Guid>
{
    private readonly List<OrganizationUnitAddress> _addresses = [];

    private OrganizationUnit()
    {
    }

    public Guid TypeId { get; private set; }

    public Guid? ParentId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? LegalName { get; private set; }

    public string? RegistrationNumber { get; private set; }

    public string? BaseCurrencyCode { get; private set; }

    /// <summary>Base currency can no longer change (set by Accounting from Phase 2).</summary>
    public bool CurrencyLocked { get; private set; }

    /// <summary>The unit's addresses, at most one per address type (next_step.md 2026-11-21, NS2-4).</summary>
    public IReadOnlyCollection<OrganizationUnitAddress> Addresses => _addresses;

    public string Path { get; private set; } = string.Empty;

    public int Depth { get; private set; }

    public bool Active { get; private set; } = true;

    /// <summary>PostgreSQL <c>xmin</c> row version (optimistic concurrency).</summary>
    public uint RowVersion { get; private set; }

    /// <summary>Creates a unit after checking the placement and currency rules.</summary>
    public static OrganizationUnit Create(
        OrganizationUnitType type,
        OrganizationUnit? parent,
        string code,
        OrganizationUnitDetails details)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(details);
        ThrowIfAny(OrganizationRules.CheckPlacement(type, parent, details.BaseCurrencyCode));

        var normalisedCode = OrganizationRules.NormaliseCode(code);
        if (!OrganizationRules.IsValidCode(normalisedCode))
        {
            throw new DomainException("organization.code_invalid", "Code must be letters, digits, '-' or '_' (max 50).");
        }

        var id = Guid.CreateVersion7();
        var unit = new OrganizationUnit
        {
            Id = id,
            TypeId = type.Id,
            ParentId = parent?.Id,
            Code = normalisedCode,
            Path = (parent?.Path ?? "/") + id.ToString("D") + "/",
            Depth = parent is null ? 0 : parent.Depth + 1,
        };
        unit.ApplyDetails(details);
        return unit;
    }

    /// <summary>Updates the editable details. The base currency cannot change once locked.</summary>
    public void Update(OrganizationUnitType type, OrganizationUnitDetails details)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(details);
        ThrowIfAny(OrganizationRules.CheckCurrency(type, details.BaseCurrencyCode));
        if (CurrencyLocked && !string.Equals(BaseCurrencyCode, Normalise(details.BaseCurrencyCode)?.ToUpperInvariant(), StringComparison.Ordinal))
        {
            throw new DomainException("organization.currency_locked", "The base currency is locked and cannot be changed.");
        }

        ApplyDetails(details);
    }

    /// <summary>
    /// Replaces the address list: an address of a type that stays is updated in place, new types get a new address,
    /// and the addresses of types no longer wanted are returned so the caller deletes their rows. Type codes are
    /// compared upper-case; each type may appear once.
    /// </summary>
    public IReadOnlyList<Address> ReplaceAddresses(IReadOnlyCollection<OrganizationAddressInput> wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var byType = wanted.GroupBy(w => w.AddressTypeCode.Trim().ToUpperInvariant()).ToList();
        if (byType.Any(g => g.Count() > 1))
        {
            throw new DomainException("address.type_duplicate", "Each address type may be used only once per unit.");
        }

        var removed = _addresses.Where(l => byType.All(g => g.Key != l.AddressTypeCode)).ToList();
        _addresses.RemoveAll(removed.Contains);
        foreach (var group in byType)
        {
            var details = group.Single().Details;
            var existing = _addresses.Find(l => l.AddressTypeCode == group.Key);
            if (existing is null)
            {
                _addresses.Add(new OrganizationUnitAddress(Id, group.Key, Address.Create(details)));
            }
            else
            {
                existing.Address.Update(details);
            }
        }

        return removed.Select(l => l.Address).ToList();
    }

    /// <summary>Locks the base currency after the first posting (PostingEngine.md §1.2). Returns false when already locked.</summary>
    public bool LockCurrency()
    {
        if (CurrencyLocked)
        {
            return false;
        }

        CurrencyLocked = true;
        return true;
    }

    public void Deactivate() => Active = false;

    public void Reactivate() => Active = true;

    /// <summary>Whether <paramref name="other"/> lies inside this unit's subtree (or is this unit).</summary>
    public bool Contains(OrganizationUnit other) => other is not null && other.Path.StartsWith(Path, StringComparison.Ordinal);

    private void ApplyDetails(OrganizationUnitDetails details)
    {
        var name = details.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > OrganizationRules.NameMaxLength)
        {
            throw new DomainException("organization.name_invalid", $"Name is required (max {OrganizationRules.NameMaxLength}).");
        }

        Name = name;
        LegalName = Limit(Normalise(details.LegalName), OrganizationRules.LegalNameMaxLength, "legal name");
        RegistrationNumber = Limit(Normalise(details.RegistrationNumber), OrganizationRules.RegistrationNumberMaxLength, "registration number");
        BaseCurrencyCode = Normalise(details.BaseCurrencyCode)?.ToUpperInvariant();
    }

    private static string? Normalise(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Limit(string? value, int maxLength, string field) =>
        value is not null && value.Length > maxLength
            ? throw new DomainException("organization.field_too_long", $"The {field} must not exceed {maxLength} characters.")
            : value;

    private static void ThrowIfAny(IReadOnlyList<RuleViolation> violations)
    {
        if (violations.Count > 0)
        {
            throw new DomainException(violations[0].Code, violations[0].Message);
        }
    }
}

/// <summary>Editable details of an organisation unit.</summary>
public sealed record OrganizationUnitDetails(
    string Name,
    string? LegalName,
    string? RegistrationNumber,
    string? BaseCurrencyCode);
