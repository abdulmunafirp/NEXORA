namespace Nexora.AccountingConfig.Domain.Tax;

/// <summary>
/// What one item category of Inventory uses of the tax configuration (InventoryMasters.md §1.6): a projection fed by
/// <c>ItemCategoryChangedV1</c>. The last event per category wins by its time; the deactivation of a tax code or an HSN / SAC
/// code reads the active rows.
/// </summary>
public sealed class TaxCodeUsage
{
    private TaxCodeUsage()
    {
    }

    /// <summary>The item category (Inventory's id).</summary>
    public Guid CategoryId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string? HsnCode { get; private set; }

    public Guid? TaxCodeId { get; private set; }

    public bool Active { get; private set; }

    /// <summary>Time of the event the row was last taken from.</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    public static TaxCodeUsage From(Guid categoryId, Guid organizationId, string? hsnCode, Guid? taxCodeId, bool active, DateTimeOffset occurredAt)
    {
        var usage = new TaxCodeUsage { CategoryId = categoryId, OrganizationId = organizationId };
        usage.Apply(hsnCode, taxCodeId, active, occurredAt);
        return usage;
    }

    /// <summary>Takes the event's values unless the row already holds a newer event; returns whether it changed.</summary>
    public bool Apply(string? hsnCode, Guid? taxCodeId, bool active, DateTimeOffset occurredAt)
    {
        if (OccurredAt != default && occurredAt <= OccurredAt)
        {
            return false;
        }

        HsnCode = string.IsNullOrWhiteSpace(hsnCode) ? null : hsnCode.Trim();
        TaxCodeId = taxCodeId;
        Active = active;
        OccurredAt = occurredAt;
        return true;
    }
}
