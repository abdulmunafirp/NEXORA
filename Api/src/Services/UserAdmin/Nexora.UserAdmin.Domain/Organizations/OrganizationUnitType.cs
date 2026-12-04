using Nexora.BuildingBlocks.Domain;

namespace Nexora.UserAdmin.Domain.Organizations;

/// <summary>
/// A configurable level of the organisation hierarchy (OrganizationManagement.md §1.1), e.g. Company or Branch.
/// The root type has no allowed parents; every other type has at least one.
/// </summary>
public sealed class OrganizationUnitType : AuditableAggregateRoot<Guid>
{
    private readonly List<OrganizationUnitTypeParent> _allowedParents = [];

    private OrganizationUnitType()
    {
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public bool IsRoot { get; private set; }

    public bool IsFinancialEntity { get; private set; }

    public int SortOrder { get; private set; }

    public bool Active { get; private set; } = true;

    /// <summary>PostgreSQL <c>xmin</c> row version (optimistic concurrency).</summary>
    public uint RowVersion { get; private set; }

    public IReadOnlyCollection<OrganizationUnitTypeParent> AllowedParents => _allowedParents;

    public bool AllowsParentType(Guid parentTypeId) => _allowedParents.Any(p => p.ParentTypeId == parentTypeId);

    /// <summary>Creates a type. <paramref name="allowedParentTypeIds"/> empty = root type.</summary>
    public static OrganizationUnitType Create(
        string code,
        string name,
        bool isFinancialEntity,
        int sortOrder,
        IReadOnlyCollection<Guid> allowedParentTypeIds,
        Guid? id = null)
    {
        var normalised = OrganizationRules.NormaliseCode(code);
        if (!OrganizationRules.IsValidCode(normalised))
        {
            throw new DomainException("organization.type_code_invalid", "Type code must be letters, digits, '-' or '_' (max 50).");
        }

        var type = new OrganizationUnitType
        {
            Id = id ?? Guid.CreateVersion7(),
            Code = normalised,
            IsRoot = allowedParentTypeIds.Count == 0,
            IsFinancialEntity = isFinancialEntity,
        };
        type.Rename(name, sortOrder);
        type.SetAllowedParents(allowedParentTypeIds);
        return type;
    }

    public void Rename(string name, int sortOrder)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > OrganizationRules.NameMaxLength)
        {
            throw new DomainException("organization.type_name_invalid", $"Type name is required (max {OrganizationRules.NameMaxLength}).");
        }

        Name = trimmed;
        SortOrder = sortOrder;
    }

    /// <summary>Replaces the allowed parent types. The root type keeps none; other types need at least one.</summary>
    public void SetAllowedParents(IReadOnlyCollection<Guid> parentTypeIds)
    {
        ArgumentNullException.ThrowIfNull(parentTypeIds);
        var distinct = parentTypeIds.Distinct().ToList();
        if (IsRoot && distinct.Count > 0)
        {
            throw new DomainException("organization.root_type_has_no_parents", "The root type cannot have parent types.");
        }

        if (!IsRoot && distinct.Count == 0)
        {
            throw new DomainException("organization.type_parent_required", "A non-root type needs at least one allowed parent type.");
        }

        if (distinct.Contains(Id))
        {
            throw new DomainException("organization.type_self_parent", "A type cannot be its own parent type.");
        }

        _allowedParents.RemoveAll(p => !distinct.Contains(p.ParentTypeId));
        foreach (var parentTypeId in distinct.Where(p => !AllowsParentType(p)))
        {
            _allowedParents.Add(new OrganizationUnitTypeParent(Id, parentTypeId));
        }
    }

    /// <summary>Changes the financial-entity flag (the caller checks that the type is not in use).</summary>
    public void SetFinancialEntity(bool isFinancialEntity) => IsFinancialEntity = isFinancialEntity;

    public void Deactivate() => Active = false;

    public void Reactivate() => Active = true;
}

/// <summary>Allowed parent type of a unit type (table <c>organization_unit_type_parents</c>).</summary>
public sealed class OrganizationUnitTypeParent
{
    private OrganizationUnitTypeParent()
    {
    }

    public OrganizationUnitTypeParent(Guid typeId, Guid parentTypeId)
    {
        TypeId = typeId;
        ParentTypeId = parentTypeId;
    }

    public Guid TypeId { get; private set; }

    public Guid ParentTypeId { get; private set; }
}
