using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Masters;

/// <summary>Rate modes of a purity (BoardRates.md §1.1).</summary>
public static class RateModes
{
    public const string Derived = "Derived";
    public const string Manual = "Manual";

    public static IReadOnlyList<string> All { get; } = [Derived, Manual];
}

/// <summary>A precious metal of a company (InventoryMasters.md §1.2). Never deleted.</summary>
public sealed class Metal : AuditableAggregateRoot<Guid>
{
    public const string DefaultWeightUnit = "g";

    private Metal()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string WeightUnit { get; private set; } = DefaultWeightUnit;

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static Metal Create(Guid organizationId, string code, string name)
    {
        var metal = new Metal { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true };
        metal.Apply(code, name);
        return metal;
    }

    public void Apply(string code, string name)
    {
        Code = MasterText.Code(code);
        Name = MasterText.Name(name);
    }

    public void SetActive(bool active) => Active = active;
}

/// <summary>
/// A purity (karat / fineness) of a metal (InventoryMasters.md §1.2): exactly one active basis purity per metal (database
/// index <c>ux_purities_basis</c>); the basis purity is always derived-mode (it is the one entered).
/// </summary>
public sealed class Purity : AuditableAggregateRoot<Guid>
{
    public const int PercentDecimals = 4;

    private Purity()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid MetalId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public decimal PurityPercent { get; private set; }

    public bool IsRateBasis { get; private set; }

    public string RateMode { get; private set; } = RateModes.Derived;

    public int SortOrder { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static Purity Create(Guid organizationId, Guid metalId, string code, string name, decimal purityPercent, string rateMode, int sortOrder)
    {
        var purity = new Purity { Id = Guid.CreateVersion7(), OrganizationId = organizationId, MetalId = metalId, Active = true };
        purity.Apply(code, name, purityPercent, rateMode, sortOrder);
        return purity;
    }

    public void Apply(string code, string name, decimal purityPercent, string rateMode, int sortOrder)
    {
        if (purityPercent is <= 0 or > 100 || !MasterText.HasScale(purityPercent, PercentDecimals))
        {
            throw new DomainException(InventoryErrors.PurityInvalid, "The purity is more than 0 and at most 100 %, with up to 4 decimals.");
        }

        if (!RateModes.All.Contains(rateMode))
        {
            throw new DomainException(InventoryErrors.PurityInvalid, "The rate mode is Derived or Manual.");
        }

        if (IsRateBasis && rateMode != RateModes.Derived)
        {
            throw new DomainException(InventoryErrors.BasisRequired, "The rate-basis purity is the rate that is entered; it cannot be Manual.");
        }

        Code = MasterText.Code(code);
        Name = MasterText.Name(name);
        PurityPercent = purityPercent;
        RateMode = rateMode;
        SortOrder = sortOrder;
    }

    public void SetBasis(bool basis)
    {
        if (basis && (RateMode != RateModes.Derived || !Active))
        {
            throw new DomainException(InventoryErrors.BasisRequired, "Only an active purity in Derived mode can be the rate basis.");
        }

        IsRateBasis = basis;
    }

    /// <summary>
    /// The basis purity may be deactivated only when it is the metal's last active purity (G3-C3 R-C3-a); it keeps its basis
    /// flag, so a reactivation restores it unless another purity became the basis meanwhile (<paramref name="otherActiveBasis"/>).
    /// </summary>
    public void SetActive(bool active, bool lastActivePurity = false, bool otherActiveBasis = false)
    {
        if (!active && IsRateBasis && !lastActivePurity)
        {
            throw new DomainException(InventoryErrors.BasisRequired, "The rate-basis purity cannot be deactivated while the metal has other active purities; make another purity the basis first.");
        }

        if (active && IsRateBasis && otherActiveBasis)
        {
            IsRateBasis = false;
        }

        Active = active;
    }

    /// <summary>Fine weight of a net weight at this purity (3 decimals, Phase4_Overview.md §4.2).</summary>
    public decimal FineWeight(decimal netWeight) => decimal.Round(netWeight * PurityPercent / 100m, 3, MidpointRounding.AwayFromZero);
}
