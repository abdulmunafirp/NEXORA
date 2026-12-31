using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Masters;

/// <summary>Kinds of item categories (InventoryMasters.md §1.3).</summary>
public static class CategoryKinds
{
    public const string Jewellery = "Jewellery";
    public const string Metal = "Metal";
    public const string Stone = "Stone";
    public const string Service = "Service";

    public static IReadOnlyList<string> All { get; } = [Jewellery, Metal, Stone, Service];

    /// <summary>Jewellery and metal categories carry a default metal and purity.</summary>
    public static bool HasMetal(string kind) => kind is Jewellery or Metal;
}

/// <summary>Bases of the making charge (P4-Q11).</summary>
public static class MakingBases
{
    public const string PerGram = "PerGram";
    public const string Fixed = "Fixed";
    public const string PercentOfMetal = "PercentOfMetal";

    public static IReadOnlyList<string> All { get; } = [PerGram, Fixed, PercentOfMetal];
}

/// <summary>The editable values of an item category.</summary>
public sealed record CategoryValues(
    string Code, string Name, string Kind, Guid? MetalId, Guid? PurityId, string MakingBasis, decimal MakingValue, decimal WastagePercent,
    decimal HallmarkCharge, bool HuidRequired, string? HsnCode, Guid? TaxCodeId, int SortOrder,
    Guid? MainCategoryId = null);

/// <summary>
/// An item category with its pricing, tax and hallmarking defaults (InventoryMasters.md §1.3). The metal / purity pair
/// (same metal, active) and the HSN / tax code (company tax configuration) are checked by the application.
/// </summary>
public sealed partial class ItemCategory : AuditableAggregateRoot<Guid>
{
    private ItemCategory()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>The main category it is a subcategory of; null = not grouped (the application checks company and status).</summary>
    public Guid? MainCategoryId { get; private set; }

    public string Kind { get; private set; } = CategoryKinds.Jewellery;

    public Guid? MetalId { get; private set; }

    public Guid? PurityId { get; private set; }

    public string MakingBasis { get; private set; } = MakingBases.PerGram;

    public decimal MakingValue { get; private set; }

    public decimal WastagePercent { get; private set; }

    public decimal HallmarkCharge { get; private set; }

    public bool HuidRequired { get; private set; }

    public string? HsnCode { get; private set; }

    public Guid? TaxCodeId { get; private set; }

    public int SortOrder { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static ItemCategory Create(Guid organizationId, CategoryValues values)
    {
        var category = new ItemCategory { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true };
        category.Apply(values);
        return category;
    }

    public void Apply(CategoryValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (!CategoryKinds.All.Contains(values.Kind))
        {
            throw new DomainException(InventoryErrors.KindInvalid, "The kind is Jewellery, Metal, Stone or Service.");
        }

        var hasMetal = CategoryKinds.HasMetal(values.Kind);
        if (hasMetal != (values.MetalId is not null && values.PurityId is not null) || (values.MetalId is null) != (values.PurityId is null))
        {
            throw new DomainException(InventoryErrors.PurityInvalid, hasMetal
                ? "Jewellery and metal categories need a default metal and purity."
                : "Stone and service categories have no metal or purity.");
        }

        CheckPricing(values);
        var hsn = values.HsnCode?.Trim();
        if (!string.IsNullOrEmpty(hsn) && !HsnPattern().IsMatch(hsn))
        {
            throw new DomainException(InventoryErrors.HsnInvalid, "An HSN / SAC code has 4 to 8 digits.");
        }

        Code = MasterText.Code(values.Code);
        Name = MasterText.Name(values.Name);
        Kind = values.Kind;
        MetalId = values.MetalId;
        PurityId = values.PurityId;
        MakingBasis = values.MakingBasis;
        MakingValue = values.MakingValue;
        WastagePercent = values.WastagePercent;
        HallmarkCharge = values.HallmarkCharge;
        HuidRequired = values.HuidRequired;
        HsnCode = string.IsNullOrEmpty(hsn) ? null : hsn;
        TaxCodeId = values.TaxCodeId;
        SortOrder = values.SortOrder;
        MainCategoryId = values.MainCategoryId;
    }

    public void SetActive(bool active) => Active = active;

    private static void CheckPricing(CategoryValues v)
    {
        if (!MakingBases.All.Contains(v.MakingBasis))
        {
            throw new DomainException(InventoryErrors.PricingInvalid, "The making basis is PerGram, Fixed or PercentOfMetal.");
        }

        var valid = v.MakingValue >= 0 && MasterText.HasScale(v.MakingValue, 4)
            && (v.MakingBasis != MakingBases.PercentOfMetal || v.MakingValue <= 100)
            && v.WastagePercent is >= 0 and <= 100 && MasterText.HasScale(v.WastagePercent, 2)
            && v.HallmarkCharge >= 0 && MasterText.HasScale(v.HallmarkCharge, 4);
        if (!valid)
        {
            throw new DomainException(InventoryErrors.PricingInvalid,
                "Making value at least 0 (at most 100 as a percentage), wastage 0 to 100 % with 2 decimals, hallmark charge at least 0.");
        }

        if (v.Kind == CategoryKinds.Service && (v.WastagePercent != 0 || v.HallmarkCharge != 0))
        {
            throw new DomainException(InventoryErrors.PricingInvalid, "Service categories carry no wastage or hallmark charge.");
        }

        if (v.HuidRequired && v.Kind != CategoryKinds.Jewellery)
        {
            throw new DomainException(InventoryErrors.PricingInvalid, "Only jewellery categories can require a HUID.");
        }
    }

    [GeneratedRegex("^[0-9]{4,8}$")]
    private static partial Regex HsnPattern();
}
