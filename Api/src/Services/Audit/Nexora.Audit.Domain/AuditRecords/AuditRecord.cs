using Nexora.BuildingBlocks.Domain;

namespace Nexora.Audit.Domain.AuditRecords;

/// <summary>Content of an audit record as received from a publishing service (before it joins the chain).</summary>
public sealed record AuditRecordContent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    string SourceService,
    string Category,
    string Action,
    string Outcome,
    string? UserId,
    Guid? OrganizationId,
    string? EntityType,
    string? EntityId,
    string Summary,
    string? PreviousValues,
    string? NewValues,
    string? ClientIp,
    string? UserAgent,
    string? CorrelationId,
    string? Metadata);

/// <summary>
/// Immutable stored copy of an <c>AuditRecordedV1</c> event (AuditTrail.md §1.2). It carries a global sequence
/// number and a SHA-256 hash chain for tamper evidence. Records are never updated or deleted by the service.
/// </summary>
public sealed class AuditRecord : Entity<Guid>
{
    public const int SourceServiceMaxLength = 100;
    public const int CategoryMaxLength = 30;
    public const int ActionMaxLength = 150;
    public const int OutcomeMaxLength = 30;
    public const int UserIdMaxLength = 100;
    public const int EntityTypeMaxLength = 150;
    public const int EntityIdMaxLength = 150;
    public const int SummaryMaxLength = 500;
    public const int ClientIpMaxLength = 45;
    public const int UserAgentMaxLength = 512;
    public const int CorrelationIdMaxLength = 64;
    public const int HashLength = 64;

    /// <summary>Allowed categories (AuditTrail.md §1.1).</summary>
    public static readonly IReadOnlySet<string> Categories = new HashSet<string>(StringComparer.Ordinal)
    {
        "Security", "UserAdministration", "Organization", "Configuration", "MasterData", "Transaction", "Platform",

        // Phase 3 (C2 remediation): Reporting projection runs now; report export and print (C6) later. Audit must be deployed
        // with this value before any service sends it, otherwise such records are dead-lettered (replayable).
        "Report",
    };

    /// <summary>Allowed outcomes (AuditTrail.md §1.1).</summary>
    public static readonly IReadOnlySet<string> Outcomes = new HashSet<string>(StringComparer.Ordinal)
    {
        "Succeeded", "Failed", "Denied",
    };

    private AuditRecord()
    {
    }

    public long SequenceNumber { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public string SourceService { get; private set; } = string.Empty;

    public string Category { get; private set; } = string.Empty;

    public string Action { get; private set; } = string.Empty;

    public string Outcome { get; private set; } = string.Empty;

    public string? UserId { get; private set; }

    public Guid? OrganizationId { get; private set; }

    public string? EntityType { get; private set; }

    public string? EntityId { get; private set; }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>JSON object text (stored as <c>jsonb</c>).</summary>
    public string? PreviousValues { get; private set; }

    /// <summary>JSON object text (stored as <c>jsonb</c>).</summary>
    public string? NewValues { get; private set; }

    public string? ClientIp { get; private set; }

    public string? UserAgent { get; private set; }

    public string? CorrelationId { get; private set; }

    /// <summary>JSON object text (stored as <c>jsonb</c>).</summary>
    public string? Metadata { get; private set; }

    public string PreviousHash { get; private set; } = string.Empty;

    public string RecordHash { get; private set; } = string.Empty;

    /// <summary>
    /// Appends a record to the chain: validates and normalises the content, assigns the sequence number and computes
    /// <c>record_hash = SHA-256(canonical JSON incl. previous_hash)</c>. Timestamps are truncated to microseconds
    /// (PostgreSQL precision) so the hash can be recomputed from the stored row.
    /// </summary>
    public static AuditRecord Append(AuditRecordContent content, long sequenceNumber, string previousHash, DateTimeOffset recordedAt)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.EventId == Guid.Empty)
        {
            throw new DomainException("audit.event_id_required", "The audit record has no event id.");
        }

        if (!Categories.Contains(content.Category))
        {
            throw new DomainException("audit.category_invalid", $"Unknown audit category '{content.Category}'.");
        }

        if (!Outcomes.Contains(content.Outcome))
        {
            throw new DomainException("audit.outcome_invalid", $"Unknown audit outcome '{content.Outcome}'.");
        }

        if (string.IsNullOrWhiteSpace(content.Action) || string.IsNullOrWhiteSpace(content.SourceService))
        {
            throw new DomainException("audit.action_required", "The audit record needs a source service and an action.");
        }

        if (sequenceNumber < 1 || previousHash.Length != HashLength)
        {
            throw new DomainException("audit.chain_invalid", "Invalid chain position.");
        }

        var record = new AuditRecord
        {
            Id = content.EventId,
            SequenceNumber = sequenceNumber,
            OccurredAt = AuditHashChain.ToStoragePrecision(content.OccurredAt),
            RecordedAt = AuditHashChain.ToStoragePrecision(recordedAt),
            SourceService = Limit(content.SourceService, SourceServiceMaxLength)!,
            Category = content.Category,
            Action = Limit(content.Action, ActionMaxLength)!,
            Outcome = content.Outcome,
            UserId = Limit(content.UserId, UserIdMaxLength),
            OrganizationId = content.OrganizationId,
            EntityType = Limit(content.EntityType, EntityTypeMaxLength),
            EntityId = Limit(content.EntityId, EntityIdMaxLength),
            Summary = Limit(string.IsNullOrWhiteSpace(content.Summary) ? content.Action : content.Summary, SummaryMaxLength)!,
            PreviousValues = NormaliseJson(content.PreviousValues),
            NewValues = NormaliseJson(content.NewValues),
            ClientIp = Limit(content.ClientIp, ClientIpMaxLength),
            UserAgent = Limit(content.UserAgent, UserAgentMaxLength),
            CorrelationId = Limit(content.CorrelationId, CorrelationIdMaxLength),
            Metadata = NormaliseJson(content.Metadata),
            PreviousHash = previousHash,
        };
        record.RecordHash = AuditHashChain.ComputeHash(record);
        return record;
    }

    private static string? Limit(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= maxLength ? value : value[..maxLength];

    /// <summary>Stores JSON fields in canonical form; text that is not a JSON object is wrapped so nothing is lost.</summary>
    private static string? NormaliseJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : AuditHashChain.CanonicalJsonObject(json);
}
