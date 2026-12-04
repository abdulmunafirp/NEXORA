using FluentValidation;
using FluentValidation.Results;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Domain.Addresses;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Application.Organizations;

/// <summary>Permission keys of the organisation module (OrganizationManagement.md §1.4).</summary>
public static class OrganizationPermissions
{
    public const string View = "admin.organization.view";
    public const string Create = "admin.organization.create";
    public const string Edit = "admin.organization.edit";
    public const string Deactivate = "admin.organization.deactivate";
    public const string Configure = "admin.organization.configure";
    public const string Export = "admin.organization.export";

    public static IReadOnlyList<string> All { get; } = [View, Create, Edit, Deactivate, Configure, Export];
}

/// <summary>Search filters for organisation units.</summary>
public sealed record OrganizationSearch(string? Text, string? TypeCode, bool? Active, int PageNumber, int PageSize);

/// <summary>Persistence of the organisation module. Only this module reads its tables (D2 module boundary).</summary>
public interface IOrganizationRepository
{
    Task<OrganizationUnitType?> GetTypeAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationUnitType>> ListTypesAsync(CancellationToken cancellationToken);

    Task<bool> TypeCodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>Whether any unit (active or not) uses the type.</summary>
    Task<bool> IsTypeInUseAsync(Guid typeId, CancellationToken cancellationToken);

    /// <summary>Whether a unit of <paramref name="typeId"/> has a parent of <paramref name="parentTypeId"/>.</summary>
    Task<bool> IsParentTypeInUseAsync(Guid typeId, Guid parentTypeId, CancellationToken cancellationToken);

    void AddType(OrganizationUnitType type);

    Task<OrganizationUnit?> GetUnitAsync(Guid id, CancellationToken cancellationToken);

    Task<OrganizationUnit?> GetUnitByCodeAsync(string code, CancellationToken cancellationToken);

    Task<bool> UnitCodeExistsAsync(string code, CancellationToken cancellationToken);

    /// <summary>Whether an active unit of a root type exists, other than <paramref name="exceptUnitId"/>.</summary>
    Task<bool> ActiveRootUnitExistsAsync(Guid? exceptUnitId, CancellationToken cancellationToken);

    Task<bool> HasActiveChildrenAsync(Guid unitId, CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationUnitDto>> ListUnitsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationUnitDto>> ListChildrenAsync(Guid parentId, CancellationToken cancellationToken);

    /// <summary>The unit and every unit below it, ordered by path.</summary>
    Task<IReadOnlyList<OrganizationUnitDto>> ListSubtreeAsync(OrganizationUnit root, bool includeInactive, CancellationToken cancellationToken);

    Task<PagedResult<OrganizationUnitDto>> SearchAsync(OrganizationSearch search, CancellationToken cancellationToken);

    Task<OrganizationUnitDto?> GetUnitDtoAsync(Guid id, CancellationToken cancellationToken);

    void AddUnit(OrganizationUnit unit);

    /// <summary>The address types of this service's <c>address_types</c> table.</summary>
    Task<IReadOnlyList<AddressType>> ListAddressTypesAsync(CancellationToken cancellationToken);

    /// <summary>Deletes the rows of addresses no longer linked to their owner.</summary>
    void RemoveAddresses(IEnumerable<Address> addresses);

    /// <summary>Marks the unit row as changed (checks the row version and stamps the modification) when only its addresses changed.</summary>
    void MarkChanged(OrganizationUnit unit);

    Task<bool> IsActiveCurrencyAsync(string code, CancellationToken cancellationToken);

    Task<IReadOnlyList<Currency>> ListCurrenciesAsync(bool activeOnly, CancellationToken cancellationToken);

    /// <summary>Sets the row version the client last saw; saving fails with 409 when the row changed since.</summary>
    void ExpectVersion(object aggregate, uint rowVersion);
}

/// <summary>Read access to organisations for other modules (e.g. users) without touching organisation tables.</summary>
public interface IOrganizationLookup
{
    Task<OrganizationSummary?> FindByCodeAsync(string code, CancellationToken cancellationToken);

    Task<OrganizationSummary?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The unit and every unit below it (active and inactive), ordered by path; empty when the unit is unknown.</summary>
    Task<IReadOnlyList<OrganizationNode>> ListSubtreeNodesAsync(Guid rootId, CancellationToken cancellationToken);
}

/// <summary>Minimal organisation facts shared with other modules.</summary>
public sealed record OrganizationSummary(Guid Id, string Code, string Name, bool Active, bool IsFinancialEntity);

/// <summary>A unit's position in the hierarchy (<see cref="Path"/> = <c>/rootId/…/id/</c>) for subtree logic in other modules.</summary>
public sealed record OrganizationNode(Guid Id, Guid? ParentId, string Code, string Name, string Path, bool Active);

/// <summary>Implemented by the user module: whether active users are assigned to an organisation.</summary>
public interface IOrganizationAssignmentCheck
{
    Task<bool> HasActiveUserAssignmentsAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Turns domain rule violations into a 400 validation error (codes and fields preserved).</summary>
public static class RuleViolations
{
    public static void ThrowIfAny(IEnumerable<RuleViolation> violations)
    {
        var list = violations.ToList();
        if (list.Count > 0)
        {
            throw new ValidationException(list.Select(v => new ValidationFailure(v.Field, v.Message) { ErrorCode = v.Code }));
        }
    }

    public static RuleViolation Violation(string code, string field, string message) => new(code, field, message);
}
