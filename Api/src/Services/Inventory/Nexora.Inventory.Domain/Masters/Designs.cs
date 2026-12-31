using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Masters;

/// <summary>The editable values of a design (the code is set at creation, generated when blank).</summary>
public sealed record DesignValues(string Name, Guid CategoryId, decimal? EstNetWeightMin, decimal? EstNetWeightMax, decimal? MakingValue, decimal? WastagePercent, string? Notes);

/// <summary>A design of the catalogue (InventoryMasters.md §1.4). The category must be an active jewellery category (application rule).</summary>
public sealed class Design : AuditableAggregateRoot<Guid>
{
    public const int NotesMaxLength = 500;

    private Design()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public Guid CategoryId { get; private set; }

    public decimal? EstNetWeightMin { get; private set; }

    public decimal? EstNetWeightMax { get; private set; }

    public decimal? MakingValue { get; private set; }

    public decimal? WastagePercent { get; private set; }

    public string? Notes { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static Design Create(Guid organizationId, string code, DesignValues values)
    {
        var design = new Design { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Code = MasterText.Code(code), Active = true };
        design.Apply(values);
        return design;
    }

    public void Rename(string code) => Code = MasterText.Code(code);

    public void Apply(DesignValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.EstNetWeightMin is < 0 || values.EstNetWeightMax is < 0
            || (values.EstNetWeightMin is { } min && values.EstNetWeightMax is { } max && max < min)
            || (values.EstNetWeightMin is { } a && !MasterText.HasScale(a, 3)) || (values.EstNetWeightMax is { } b && !MasterText.HasScale(b, 3)))
        {
            throw new DomainException(InventoryErrors.WeightInvalid, "Weights are at least 0 g with up to 3 decimals, and the maximum is not below the minimum.");
        }

        if (values.MakingValue is < 0 || values.WastagePercent is < 0 or > 100
            || (values.WastagePercent is { } w && !MasterText.HasScale(w, 2)) || (values.MakingValue is { } m && !MasterText.HasScale(m, 4)))
        {
            throw new DomainException(InventoryErrors.PricingInvalid, "The making override is at least 0; the wastage override 0 to 100 % with 2 decimals.");
        }

        Name = MasterText.Name(values.Name);
        CategoryId = values.CategoryId;
        EstNetWeightMin = values.EstNetWeightMin;
        EstNetWeightMax = values.EstNetWeightMax;
        MakingValue = values.MakingValue;
        WastagePercent = values.WastagePercent;
        Notes = MasterText.Optional(values.Notes, NotesMaxLength, InventoryErrors.NotesInvalid, "The notes");
    }

    public void SetActive(bool active) => Active = active;
}
