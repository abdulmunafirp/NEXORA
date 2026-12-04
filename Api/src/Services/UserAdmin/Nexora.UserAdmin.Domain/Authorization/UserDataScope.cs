using Nexora.BuildingBlocks.Domain;

namespace Nexora.UserAdmin.Domain.Authorization;

/// <summary>Data-scope types (DataAccessScopes.md §1.1).</summary>
public static class DataScopeTypes
{
    /// <summary>Records of a unit (and, with include-descendants, of every unit below it).</summary>
    public const string Unit = "Unit";

    /// <summary>Only records the user created.</summary>
    public const string OwnRecords = "OwnRecords";

    /// <summary>Only records explicitly assigned to the user.</summary>
    public const string AssignedRecords = "AssignedRecords";

    public static IReadOnlyList<string> All { get; } = [Unit, OwnRecords, AssignedRecords];

    /// <summary>The canonical spelling of a type (case-insensitive match), or null when unknown.</summary>
    public static string? Normalise(string? type) =>
        All.FirstOrDefault(t => string.Equals(t, type?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// One row of a user's data scope within one assigned organisation (table <c>user_data_scopes</c>,
/// DataAccessScopes.md §1.1). No rows for an organisation means the whole organisation (Q7).
/// </summary>
public sealed class UserDataScope : IAuditableEntity
{
    private UserDataScope()
    {
    }

    private UserDataScope(Guid userId, Guid organizationId, string scopeType, Guid? unitId, bool includeDescendants)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        OrganizationId = organizationId;
        ScopeType = scopeType;
        UnitId = unitId;
        IncludeDescendants = includeDescendants;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The assigned organisation (company) the scope applies to.</summary>
    public Guid OrganizationId { get; private set; }

    public string ScopeType { get; private set; } = string.Empty;

    /// <summary>The unit of a <see cref="DataScopeTypes.Unit"/> row; null otherwise.</summary>
    public Guid? UnitId { get; private set; }

    /// <summary>Whether a unit row also covers every unit below it (always false for other types).</summary>
    public bool IncludeDescendants { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public DateTimeOffset? ModifiedAt { get; private set; }

    public string? ModifiedBy { get; private set; }

    public static UserDataScope ForUnit(Guid userId, Guid organizationId, Guid unitId, bool includeDescendants) =>
        new(userId, organizationId, DataScopeTypes.Unit, unitId, includeDescendants);

    public static UserDataScope ForRecords(Guid userId, Guid organizationId, string scopeType) =>
        scopeType is DataScopeTypes.OwnRecords or DataScopeTypes.AssignedRecords
            ? new(userId, organizationId, scopeType, null, false)
            : throw new DomainException("data_scope.type_invalid", $"'{scopeType}' is not a record scope.");

    /// <summary>The row's unique key within the user's organisation scope: type + unit (table unique index).</summary>
    public string Key => UnitId is { } unit ? $"{ScopeType}:{unit:D}" : ScopeType;

    /// <summary>Changes whether a unit row covers the units below it (no effect on record scopes).</summary>
    public void SetIncludeDescendants(bool includeDescendants)
    {
        if (ScopeType == DataScopeTypes.Unit)
        {
            IncludeDescendants = includeDescendants;
        }
    }

    void IAuditableEntity.MarkCreated(DateTimeOffset at, string? by)
    {
        CreatedAt = at;
        CreatedBy = by;
    }

    void IAuditableEntity.MarkModified(DateTimeOffset at, string? by)
    {
        ModifiedAt = at;
        ModifiedBy = by;
    }
}
