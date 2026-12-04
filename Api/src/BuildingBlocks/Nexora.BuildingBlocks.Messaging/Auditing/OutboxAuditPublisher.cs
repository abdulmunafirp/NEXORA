using Microsoft.AspNetCore.Http;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Contracts.IntegrationEvents.Audit;

namespace Nexora.BuildingBlocks.Messaging.Auditing;

/// <summary>Name of the service that publishes audit records (<c>AuditRecordedV1.SourceService</c>).</summary>
/// <param name="ServiceName">Logical service name, e.g. <c>nexora-useradmin</c>.</param>
public sealed record AuditSource(string ServiceName);

/// <summary>
/// <see cref="IAuditPublisher"/> over the transactional outbox: the <c>AuditRecordedV1</c> event is queued with
/// <see cref="IIntegrationEventPublisher"/> and committed by the caller's <see cref="IUnitOfWork.SaveChangesAsync"/>
/// together with the business change (AuditTrail.md §1.1). The correlation id is stamped by the outbox publisher.
/// </summary>
public sealed class OutboxAuditPublisher(
    IIntegrationEventPublisher publisher,
    ICurrentUser currentUser,
    IHttpContextAccessor httpContextAccessor,
    AuditSource source) : IAuditPublisher
{
    private const int MaxUserAgentLength = 512;
    private const int MaxClientIpLength = 45;

    public ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();

        var request = httpContextAccessor.HttpContext;
        var clientIp = request?.Connection.RemoteIpAddress?.ToString();
        var userAgent = request?.Request.Headers.UserAgent.ToString();

        var record = new AuditRecordedV1(
            source.ServiceName,
            entry.Category,
            entry.Action,
            entry.Outcome,
            entry.EntityType,
            entry.EntityId,
            AuditValueMasker.LimitSummary(entry.Summary),
            AuditValueMasker.ToJson(entry.PreviousValues),
            AuditValueMasker.ToJson(entry.NewValues),
            Limit(clientIp, MaxClientIpLength),
            Limit(userAgent, MaxUserAgentLength),
            AuditValueMasker.ToJson(entry.Metadata))
        {
            UserId = entry.UserId ?? currentUser.UserId,
            OrganizationId = entry.OrganizationId ?? currentUser.OrganizationId,
        };

        return publisher.PublishAsync(record);
    }

    private static string? Limit(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) ? null : value.Length <= maxLength ? value : value[..maxLength];
}
