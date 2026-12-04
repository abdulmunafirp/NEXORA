using System.Text.Json;
using Nexora.Audit.Domain.AuditRecords;

namespace Nexora.Audit.Application.AuditRecords;

/// <summary>
/// Audit record row in search results (without value sets and hashes). <c>Username</c> / <c>UserDisplayName</c> come
/// from the user directory; null for system actors and users the directory does not know.
/// </summary>
public sealed record AuditRecordSummaryDto(
    Guid Id,
    long SequenceNumber,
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
    string? CorrelationId,
    string? Username = null,
    string? UserDisplayName = null);

/// <summary>Full audit record, including previous/new values as JSON objects and the chain hashes.</summary>
public sealed record AuditRecordDto(
    Guid Id,
    long SequenceNumber,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string SourceService,
    string Category,
    string Action,
    string Outcome,
    string? UserId,
    Guid? OrganizationId,
    string? EntityType,
    string? EntityId,
    string Summary,
    JsonElement? PreviousValues,
    JsonElement? NewValues,
    string? ClientIp,
    string? UserAgent,
    string? CorrelationId,
    JsonElement? Metadata,
    string PreviousHash,
    string RecordHash,
    string? Username = null,
    string? UserDisplayName = null)
{
    public static AuditRecordDto From(AuditRecord record, (string Username, string DisplayName)? user = null) => new(
        record.Id,
        record.SequenceNumber,
        record.OccurredAt,
        record.RecordedAt,
        record.SourceService,
        record.Category,
        record.Action,
        record.Outcome,
        record.UserId,
        record.OrganizationId,
        record.EntityType,
        record.EntityId,
        record.Summary,
        ToJson(record.PreviousValues),
        ToJson(record.NewValues),
        record.ClientIp,
        record.UserAgent,
        record.CorrelationId,
        ToJson(record.Metadata),
        record.PreviousHash,
        record.RecordHash,
        user?.Username,
        user?.DisplayName);

    private static JsonElement? ToJson(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

/// <summary>Result of an integrity check (AuditTrail.md §1.3).</summary>
/// <param name="Status"><c>Valid</c>, <c>Broken</c> or <c>Empty</c> (no records in the range).</param>
/// <param name="Checked">Number of records whose hash and link were verified.</param>
/// <param name="FirstSequence">First sequence number checked.</param>
/// <param name="LastSequence">Last sequence number checked.</param>
/// <param name="FirstBrokenSequence">First sequence number whose hash, link or presence is wrong.</param>
/// <param name="Reason">Why the chain is broken at <paramref name="FirstBrokenSequence"/>.</param>
public sealed record IntegrityCheckResult(
    string Status,
    long Checked,
    long? FirstSequence,
    long? LastSequence,
    long? FirstBrokenSequence,
    string? Reason);
