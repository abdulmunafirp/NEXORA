using Nexora.BuildingBlocks.Domain;

namespace Nexora.Sample.Domain.SampleItems;

/// <summary>Lifecycle of a sample item.</summary>
public enum SampleItemStatus
{
    /// <summary>Created; the integration event has been queued in the outbox.</summary>
    Created = 1,

    /// <summary>The integration event made the full round trip through RabbitMQ and was consumed.</summary>
    Acknowledged = 2,
}

/// <summary>
/// Aggregate used by the platform template to demonstrate the standard service patterns:
/// invariants in the domain, auditing, the transactional outbox, an idempotent consumer and data scopes
/// (DataAccessScopes.md §1.3: organisation + unit + own records; assigned records for the AssignedRecords filter, S5-Q3).
/// </summary>
public sealed class SampleItem : AuditableAggregateRoot<Guid>, IUnitScoped, IOwnedRecord, IAssignedRecord
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;

    private SampleItem()
    {
    }

    private SampleItem(Guid id, string name, string? description, Guid organizationId, Guid organizationUnitId)
        : base(id)
    {
        Name = name;
        Description = description;
        Status = SampleItemStatus.Created;
        OrganizationId = organizationId;
        OrganizationUnitId = organizationUnitId;
    }

    /// <summary>Owning organisation (the creator's active organisation).</summary>
    public Guid OrganizationId { get; private set; }

    /// <summary>Owning unit (branch, department, warehouse) inside the organisation.</summary>
    public Guid OrganizationUnitId { get; private set; }

    /// <summary>User the item is assigned to; no API sets it yet (S5-Q3, exercised by the runtime tests).</summary>
    public Guid? AssignedToUserId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public SampleItemStatus Status { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }

    /// <summary>Creates a new item in an organisation unit after enforcing the name and description rules.</summary>
    public static SampleItem Create(string name, string? description, Guid organizationId, Guid organizationUnitId)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
        {
            throw new DomainException("sample.name_required", "Name is required.");
        }

        if (trimmedName.Length > NameMaxLength)
        {
            throw new DomainException("sample.name_too_long", $"Name must not exceed {NameMaxLength} characters.");
        }

        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription?.Length > DescriptionMaxLength)
        {
            throw new DomainException(
                "sample.description_too_long",
                $"Description must not exceed {DescriptionMaxLength} characters.");
        }

        return new SampleItem(Guid.CreateVersion7(), trimmedName, trimmedDescription, organizationId, organizationUnitId);
    }

    /// <summary>Marks the item as acknowledged. Calling it again has no effect.</summary>
    public void Acknowledge(DateTimeOffset at)
    {
        if (Status == SampleItemStatus.Acknowledged)
        {
            return;
        }

        Status = SampleItemStatus.Acknowledged;
        AcknowledgedAt = at;
    }
}
