using Nexora.BuildingBlocks.Domain;

namespace Nexora.Inventory.Domain.Masters;

/// <summary>
/// A main category (InventoryMasters.md §1.10), e.g. Gold or Diamond: groups item categories – its subcategories – and carries no
/// pricing or tax of its own. Never deleted.
/// </summary>
public sealed class MainCategory : AuditableAggregateRoot<Guid>
{
    private MainCategory()
    {
    }

    public Guid OrganizationId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public int SortOrder { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static MainCategory Create(Guid organizationId, string code, string name, int sortOrder)
    {
        var category = new MainCategory { Id = Guid.CreateVersion7(), OrganizationId = organizationId, Active = true };
        category.Apply(code, name, sortOrder);
        return category;
    }

    public void Apply(string code, string name, int sortOrder)
    {
        Code = MasterText.Code(code);
        Name = MasterText.Name(name);
        SortOrder = sortOrder;
    }

    public void SetActive(bool active) => Active = active;
}
