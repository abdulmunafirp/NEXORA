using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingEngine.Domain.AutoPosting;

/// <summary>Outcomes of a processed accounting event.</summary>
public static class ProcessingOutcomes
{
    public const string Posted = "Posted";
    public const string Exception = "Exception";
}

/// <summary>Statuses of a posting exception.</summary>
public static class ExceptionStatuses
{
    public const string Open = "Open";
    public const string Reprocessed = "Reprocessed";
    public const string Discarded = "Discarded";
}

/// <summary>
/// Idempotency record of an accounting event (AccountingEventMapping.md §1.4 step 2, exit X1): written in the posting
/// transaction (or with the exception); a second delivery of the same event id is acknowledged and ignored.
/// </summary>
public sealed class ProcessedAccountingEvent
{
    private ProcessedAccountingEvent()
    {
    }

    public Guid SourceEventId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string EventCode { get; private set; } = string.Empty;

    public string SourceModule { get; private set; } = string.Empty;

    public string SourceDocumentType { get; private set; } = string.Empty;

    public string SourceDocumentId { get; private set; } = string.Empty;

    public DateOnly DocumentDate { get; private set; }

    public string Outcome { get; private set; } = ProcessingOutcomes.Posted;

    public Guid? JournalId { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    public DateTimeOffset ProcessedAt { get; private set; }

    public static ProcessedAccountingEvent Record(Guid eventId, Guid organizationId, string eventCode, string module, string documentType, string documentId, DateOnly documentDate,
        string outcome, Guid? journalId, DateTimeOffset at) => new()
    {
        SourceEventId = eventId, OrganizationId = organizationId, EventCode = eventCode, SourceModule = module, SourceDocumentType = documentType, SourceDocumentId = documentId,
        DocumentDate = documentDate, Outcome = outcome, JournalId = journalId, ReceivedAt = at, ProcessedAt = at,
    };

    /// <summary>A reprocessed exception was posted.</summary>
    public void MarkPosted(Guid journalId, DateTimeOffset at)
    {
        Outcome = ProcessingOutcomes.Posted;
        JournalId = journalId;
        ProcessedAt = at;
    }
}

/// <summary>
/// An accounting event that could not be posted for a business reason (AccountingEventMapping.md §1.5, P2B-Q10): the
/// payload is frozen; it is reprocessed after the cause is fixed or discarded with a reason. Branch-scoped.
/// </summary>
public sealed class PostingException : AuditableAggregateRoot<Guid>, IUnitScoped
{
    public const int MessageMaxLength = 1000;
    public const int ReasonMaxLength = 500;

    private PostingException()
    {
    }

    public Guid OrganizationId { get; private set; }

    public Guid OrganizationUnitId { get; private set; }

    public Guid SourceEventId { get; private set; }

    public string EventCode { get; private set; } = string.Empty;

    public string SourceDocumentId { get; private set; } = string.Empty;

    public DateOnly DocumentDate { get; private set; }

    /// <summary>The event payload as JSON (frozen).</summary>
    public string Payload { get; private set; } = "{}";

    public string ReasonCode { get; private set; } = string.Empty;

    public string Message { get; private set; } = string.Empty;

    public int Attempts { get; private set; }

    public string Status { get; private set; } = ExceptionStatuses.Open;

    public Guid? JournalId { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public string? ResolvedBy { get; private set; }

    public string? DiscardReason { get; private set; }

    public uint RowVersion { get; private set; }

    public bool IsOpen => Status == ExceptionStatuses.Open;

    public static PostingException Open(Guid organizationId, Guid unitId, Guid eventId, string eventCode, string documentId, DateOnly documentDate, string payload, string reason, string message) => new()
    {
        Id = Guid.CreateVersion7(), OrganizationId = organizationId, OrganizationUnitId = unitId, SourceEventId = eventId, EventCode = eventCode, SourceDocumentId = documentId,
        DocumentDate = documentDate, Payload = payload, ReasonCode = reason, Message = Trim(message), Attempts = 1, Status = ExceptionStatuses.Open,
    };

    /// <summary>A reprocess failed again: one more attempt, the latest reason.</summary>
    public void FailedAgain(string reason, string message)
    {
        EnsureOpen();
        Attempts++;
        ReasonCode = reason;
        Message = Trim(message);
    }

    public void Reprocessed(Guid journalId, string by, DateTimeOffset at)
    {
        EnsureOpen();
        Attempts++;
        Status = ExceptionStatuses.Reprocessed;
        JournalId = journalId;
        ResolvedAt = at;
        ResolvedBy = by;
    }

    public void Discard(string reason, string by, DateTimeOffset at)
    {
        EnsureOpen();
        Status = ExceptionStatuses.Discarded;
        DiscardReason = reason.Trim();
        ResolvedAt = at;
        ResolvedBy = by;
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new DomainException("posting_exception.not_open", $"The posting exception is {Status}.");
        }
    }

    private static string Trim(string message) => message.Length > MessageMaxLength ? message[..MessageMaxLength] : message;
}
