namespace Nexora.BuildingBlocks.Domain;

/// <summary>
/// Entity that belongs to one organisation unit (branch, department, warehouse) inside its organisation
/// (DataAccessScopes.md §1.2). Users with a unit scope see only the units they are allowed. Implement together with
/// <see cref="IOrganizationScoped"/>.
/// </summary>
public interface IUnitScoped : IOrganizationScoped
{
    Guid OrganizationUnitId { get; }
}

/// <summary>
/// Entity whose creator is its owner (the existing <c>created_by</c> audit field). Users limited to their own records
/// see only rows they created (DataAccessScopes.md §1.2).
/// </summary>
public interface IOwnedRecord : IAuditableEntity
{
}

/// <summary>
/// Entity that can be assigned to one user (<c>assigned_to_user_id</c>). Users limited to assigned records see only rows
/// assigned to them (DataAccessScopes.md §1.2).
/// </summary>
public interface IAssignedRecord
{
    Guid? AssignedToUserId { get; }
}
