namespace Nexora.BuildingBlocks.Domain;

/// <summary>
/// Entity that records who created and last modified it, and when.
/// </summary>
public interface IAuditableEntity
{
    DateTimeOffset CreatedAt { get; }

    string? CreatedBy { get; }

    DateTimeOffset? ModifiedAt { get; }

    string? ModifiedBy { get; }

    /// <summary>Stamps creation audit data. Called by the persistence layer only.</summary>
    void MarkCreated(DateTimeOffset at, string? by);

    /// <summary>Stamps modification audit data. Called by the persistence layer only.</summary>
    void MarkModified(DateTimeOffset at, string? by);
}

/// <summary>
/// Entity that belongs to a single organisation. Used for organisation-level data isolation.
/// </summary>
public interface IOrganizationScoped
{
    Guid OrganizationId { get; }
}
