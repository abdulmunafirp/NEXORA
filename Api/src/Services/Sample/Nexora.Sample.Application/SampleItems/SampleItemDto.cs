using Nexora.Sample.Domain.SampleItems;

namespace Nexora.Sample.Application.SampleItems;

/// <summary>Sample item returned by the API. Entities are never exposed directly.</summary>
public sealed record SampleItemDto(
    Guid Id,
    string Name,
    string? Description,
    SampleItemStatus Status,
    Guid OrganizationId,
    Guid OrganizationUnitId,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    DateTimeOffset? AcknowledgedAt)
{
    public static SampleItemDto From(SampleItem item) => new(
        item.Id,
        item.Name,
        item.Description,
        item.Status,
        item.OrganizationId,
        item.OrganizationUnitId,
        item.CreatedAt,
        item.CreatedBy,
        item.AcknowledgedAt);
}
