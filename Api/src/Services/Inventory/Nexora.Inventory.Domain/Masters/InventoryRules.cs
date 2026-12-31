using System.Text.RegularExpressions;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Masters;

/// <summary>Error codes of the Inventory service (InventoryMasters.md, BoardRates.md).</summary>
public static class InventoryErrors
{
    public const string CodeInvalid = "inventory.code_invalid";
    public const string NameInvalid = "inventory.name_invalid";
    public const string CodeDuplicate = "inventory.code_duplicate";
    public const string PurityInvalid = "inventory.purity_invalid";
    public const string BasisRequired = "inventory.basis_required";
    public const string PurityInUse = "inventory.purity_in_use";
    public const string MetalInUse = "inventory.metal_in_use";
    public const string MetalInvalid = "inventory.metal_invalid";
    public const string KindInvalid = "inventory.kind_invalid";
    public const string PricingInvalid = "inventory.pricing_invalid";
    public const string HsnInvalid = "inventory.hsn_invalid";
    public const string TaxCodeInvalid = "inventory.tax_code_invalid";
    public const string CategoryInUse = "inventory.category_in_use";
    public const string CategoryInvalid = "inventory.category_invalid";
    public const string MainCategoryInUse = "inventory.main_category_in_use";
    public const string MainCategoryInvalid = "inventory.main_category_invalid";
    public const string WeightInvalid = "inventory.weight_invalid";
    public const string UnitInvalid = "inventory.unit_invalid";
    public const string PartyInvalid = "inventory.party_invalid";
    public const string LocationTypeInvalid = "inventory.location_type_invalid";
    public const string LocationDuplicate = "inventory.location_duplicate";
    public const string LocationInUse = "inventory.location_in_use";
    public const string WarehouseInvalid = "inventory.warehouse_invalid";
    public const string NotesInvalid = "inventory.notes_invalid";
}

/// <summary>Shared field rules of the masters (codes, names, decimals).</summary>
public static partial class MasterText
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;

    /// <summary>A code: letters, digits, '.', '-', '_' (as every NEXORA code), trimmed, 1–30 characters.</summary>
    public static string Code(string? value)
    {
        var code = value?.Trim() ?? string.Empty;
        return code.Length is > 0 and <= CodeMaxLength && CodePattern().IsMatch(code)
            ? code
            : throw new DomainException(InventoryErrors.CodeInvalid, $"A code has 1 to {CodeMaxLength} letters, digits, '.', '-' or '_'.");
    }

    public static string Name(string? value, int maxLength = NameMaxLength)
    {
        var name = value?.Trim() ?? string.Empty;
        return name.Length is > 0 && name.Length <= maxLength
            ? name
            : throw new DomainException(InventoryErrors.NameInvalid, $"A name has 1 to {maxLength} characters.");
    }

    public static string? Optional(string? value, int maxLength, string code, string what)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length <= maxLength ? text : throw new DomainException(code, $"{what} has at most {maxLength} characters.");
    }

    /// <summary>Whether a decimal has at most <paramref name="decimals"/> decimal places.</summary>
    public static bool HasScale(decimal value, int decimals) => decimal.Round(value, decimals) == value;

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex CodePattern();
}
