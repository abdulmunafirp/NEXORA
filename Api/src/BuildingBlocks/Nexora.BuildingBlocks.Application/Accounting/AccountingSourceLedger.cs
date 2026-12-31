namespace Nexora.BuildingBlocks.Application.Accounting;

/// <summary>
/// Phase 4 C11b (E-C11-1, E-C11-4..6): one accounting source event an operational service sent to the Accounting Engine
/// (gRPC <c>AccountingSourceLedger.ListEvents</c>, OperationalAccountingEvents.md §4.3).
/// </summary>
/// <remarks>Property names match the SQL column aliases of each service's reader (snake_case naming convention).</remarks>
public sealed class SourceEventRow
{
    public Guid EventId { get; init; }
    public string EventCode { get; init; } = string.Empty;
    public string DocumentType { get; init; } = string.Empty;
    public Guid? DocumentId { get; init; }
    public string? DocumentNumber { get; init; }
    public DateOnly? DocumentDate { get; init; }
    public Guid? UnitId { get; init; }
    public string Status { get; init; } = string.Empty;
    public Guid? JournalId { get; init; }
    public string? JournalNumber { get; init; }
    public string? ReasonCode { get; init; }
    public string? Message { get; init; }
    public DateTimeOffset PublishedAt { get; init; }
}

/// <summary>A posted document whose accounting status needs accounting but that has no source event (difference <c>EventMissing</c>).</summary>
public sealed class DocumentWithoutEventRow
{
    public string DocumentType { get; init; } = string.Empty;
    public Guid DocumentId { get; init; }
    public string? DocumentNumber { get; init; }
    public DateOnly DocumentDate { get; init; }
    public Guid UnitId { get; init; }
    public string AccountingStatus { get; init; } = string.Empty;
}

/// <summary>A posted document whose stock leg (the Inventory answer) is Pending or Failed (check K).</summary>
public sealed class StockLegRow
{
    public string DocumentType { get; init; } = string.Empty;
    public Guid DocumentId { get; init; }
    public string? DocumentNumber { get; init; }
    public DateOnly DocumentDate { get; init; }
    public Guid UnitId { get; init; }
    public string StockStatus { get; init; } = string.Empty;
    public string? Message { get; init; }
    public DateTimeOffset? PostedAt { get; init; }
}

/// <summary>
/// Read-only access to an operational service's accounting source events and stock legs for the Reporting reconciliation.
/// Every method filters by the given company; callers are service clients (data scope off), never users. Implemented by each
/// operational service over its own tables (one implementation per service, one shared contract).
/// </summary>
public interface IAccountingSourceReader
{
    /// <summary>Source events whose document date is in the window, in event id order after <paramref name="afterId"/>.</summary>
    Task<IReadOnlyList<SourceEventRow>> ListEventsAsync(Guid organizationId, DateOnly from, DateOnly to, Guid? afterId, int limit, CancellationToken cancellationToken);

    /// <summary>Exactly the given source events of the company (unknown ids and other companies' ids are left out).</summary>
    Task<IReadOnlyList<SourceEventRow>> ListEventsByIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken);

    /// <summary>Posted documents dated in the window that need accounting but have no source event.</summary>
    Task<IReadOnlyList<DocumentWithoutEventRow>> DocumentsWithoutEventAsync(Guid organizationId, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>Posted documents whose stock leg is Failed, or Pending since before <paramref name="olderThan"/>.</summary>
    Task<IReadOnlyList<StockLegRow>> StockLegsAsync(Guid organizationId, DateTimeOffset olderThan, CancellationToken cancellationToken);
}

/// <summary>Accounting statuses shared by the operational services' source events and documents.</summary>
public static class SourceEventStatuses
{
    public const string Pending = "Pending";
    public const string Posted = "Posted";
    public const string Failed = "Failed";
}
