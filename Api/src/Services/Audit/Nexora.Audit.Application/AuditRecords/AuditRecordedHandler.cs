using Microsoft.Extensions.Logging;
using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Domain;
using Nexora.Contracts.IntegrationEvents.Audit;

namespace Nexora.Audit.Application.AuditRecords;

/// <summary>
/// Stores <see cref="AuditRecordedV1"/> events (AuditTrail.md §1.2). Sensitive properties (password/secret/token) are
/// masked again before storage (defence in depth; publishers mask too). The listener is sequential and the store takes a
/// database advisory lock, so the hash chain is built one record at a time. Redelivered events (same EventId) are
/// ignored. Invalid records (unknown category/outcome, time far in the future) are business failures and go to the
/// dead-letter store, where they stay visible and replayable instead of being lost.
/// </summary>
public sealed partial class AuditRecordedHandler(
    IAuditRecordStore store,
    TimeProvider timeProvider,
    ILogger<AuditRecordedHandler> logger)
{
    /// <summary>Records may not claim to have happened later than this after their arrival (clock-skew guard).</summary>
    public static readonly TimeSpan MaxFutureSkew = TimeSpan.FromDays(1);

    public async Task Handle(AuditRecordedV1 recorded, CancellationToken cancellationToken)
    {
        if (recorded.OccurredAt > timeProvider.GetUtcNow() + MaxFutureSkew)
        {
            throw new DomainException(
                "audit.occurred_at_in_future",
                $"Audit record {recorded.EventId} claims to have occurred at {recorded.OccurredAt:O}, too far in the future.");
        }

        var content = new AuditRecordContent(
            recorded.EventId,
            recorded.OccurredAt,
            recorded.SourceService,
            recorded.Category,
            recorded.Action,
            recorded.Outcome,
            recorded.UserId,
            recorded.OrganizationId,
            recorded.EntityType,
            recorded.EntityId,
            recorded.Summary,
            AuditValueMasker.MaskJson(recorded.PreviousValues),
            AuditValueMasker.MaskJson(recorded.NewValues),
            recorded.ClientIp,
            recorded.UserAgent,
            recorded.CorrelationId,
            AuditValueMasker.MaskJson(recorded.Metadata));

        if (!await store.AppendAsync(content, cancellationToken))
        {
            LogDuplicate(logger, recorded.EventId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Audit record {AuditEventId} is already stored; duplicate ignored.")]
    private static partial void LogDuplicate(ILogger logger, Guid auditEventId);
}
