using Nexora.BuildingBlocks.Application.Addresses;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Application.Organizations;

/// <summary>Organisation unit with its type and audit fields. <c>RowVersion</c> must be sent back on updates.</summary>
public sealed record OrganizationUnitDto(
    Guid Id,
    Guid TypeId,
    string TypeCode,
    string TypeName,
    bool IsFinancialEntity,
    Guid? ParentId,
    string Code,
    string Name,
    string? LegalName,
    string? RegistrationNumber,
    string? BaseCurrencyCode,
    bool CurrencyLocked,
    IReadOnlyList<AddressDto> Addresses,
    string Path,
    int Depth,
    bool Active,
    uint RowVersion,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    DateTimeOffset? ModifiedAt,
    string? ModifiedBy);

/// <summary>Node of the organisation tree.</summary>
public sealed record OrganizationTreeNode(
    Guid Id,
    Guid? ParentId,
    string Code,
    string Name,
    string TypeCode,
    string TypeName,
    bool IsFinancialEntity,
    string? BaseCurrencyCode,
    bool Active,
    IReadOnlyList<OrganizationTreeNode> Children);

/// <summary>Organisation unit type with its allowed parent types.</summary>
public sealed record OrganizationUnitTypeDto(
    Guid Id,
    string Code,
    string Name,
    bool IsRoot,
    bool IsFinancialEntity,
    int SortOrder,
    bool Active,
    IReadOnlyList<Guid> AllowedParentTypeIds,
    uint RowVersion)
{
    public static OrganizationUnitTypeDto From(OrganizationUnitType type) => new(
        type.Id,
        type.Code,
        type.Name,
        type.IsRoot,
        type.IsFinancialEntity,
        type.SortOrder,
        type.Active,
        type.AllowedParents.Select(p => p.ParentTypeId).OrderBy(id => id).ToList(),
        type.RowVersion);
}

/// <summary>ISO 4217 currency.</summary>
public sealed record CurrencyDto(string Code, string Name, short MinorUnits, bool Active);

/// <summary>Audit snapshots: the fields compared for previous/new values.</summary>
internal static class OrganizationSnapshots
{
    public static Dictionary<string, object?> Of(OrganizationUnit unit, string typeCode) => new()
    {
        ["code"] = unit.Code,
        ["typeCode"] = typeCode,
        ["parentId"] = unit.ParentId,
        ["name"] = unit.Name,
        ["legalName"] = unit.LegalName,
        ["registrationNumber"] = unit.RegistrationNumber,
        ["baseCurrencyCode"] = unit.BaseCurrencyCode,
        ["addresses"] = OrganizationAddresses.Summary(unit),
        ["active"] = unit.Active,
    };

    public static Dictionary<string, object?> Of(OrganizationUnitType type) => new()
    {
        ["code"] = type.Code,
        ["name"] = type.Name,
        ["isRoot"] = type.IsRoot,
        ["isFinancialEntity"] = type.IsFinancialEntity,
        ["sortOrder"] = type.SortOrder,
        ["active"] = type.Active,
        ["allowedParentTypeIds"] = type.AllowedParents.Select(p => p.ParentTypeId).OrderBy(id => id).ToList(),
    };
}
