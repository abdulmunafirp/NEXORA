using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Domain.Chart;

/// <summary>
/// A node of a company's chart tree (ChartOfAccounts.md §1.3). A root group chooses its account type; descendants inherit
/// it. Groups never take postings. Rules that need other rows (unique codes, depth limit, active children) are checked by
/// the use cases; this entity keeps its own invariants.
/// </summary>
public sealed class AccountGroup : AuditableAggregateRoot<Guid>, IOrganizationScoped
{
    public const int NameMaxLength = 200;
    public const int PathMaxLength = 1000;

    private AccountGroup()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid? ParentId { get; private set; }

    public string AccountTypeCode { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public int SortOrder { get; private set; }

    /// <summary>Materialised path <c>/rootId/.../id/</c>.</summary>
    public string Path { get; private set; } = string.Empty;

    /// <summary>Level in the tree; a root group is 1.</summary>
    public int Depth { get; private set; }

    public bool Active { get; private set; }

    public uint RowVersion { get; private set; }

    public static AccountGroup CreateRoot(Guid organizationId, string accountTypeCode, string code, string name, int sortOrder)
    {
        var group = New(organizationId, code, name, sortOrder);
        group.AccountTypeCode = accountTypeCode;
        group.Path = $"/{group.Id}/";
        group.Depth = 1;
        return group;
    }

    public static AccountGroup CreateChild(AccountGroup parent, string code, string name, int sortOrder)
    {
        ArgumentNullException.ThrowIfNull(parent);
        var group = New(parent.OrganizationId, code, name, sortOrder);
        group.ParentId = parent.Id;
        group.AccountTypeCode = parent.AccountTypeCode;
        group.Path = $"{parent.Path}{group.Id}/";
        group.Depth = parent.Depth + 1;
        return group;
    }

    public void Update(string code, string name, int sortOrder)
    {
        Code = ChartCodes.Normalize(code);
        Name = name.Trim();
        SortOrder = sortOrder;
    }

    public void SetActive(bool active) => Active = active;

    /// <summary>Whether <paramref name="path"/> (a group's path) lies inside this group's subtree, including itself.</summary>
    public bool Contains(string path) => path.StartsWith(Path, StringComparison.Ordinal);

    private static AccountGroup New(Guid organizationId, string code, string name, int sortOrder) => new()
    {
        Id = Guid.CreateVersion7(),
        OrganizationId = organizationId,
        Code = ChartCodes.Normalize(code),
        Name = name.Trim(),
        SortOrder = sortOrder,
        Active = true,
    };
}
