namespace Nexora.Contracts.IntegrationEvents.Audit;

/// <summary>
/// One audit record (AuditTrail.md §1.1). Published by every service through the transactional outbox in the
/// same transaction as the change it describes, and stored by the Audit Service.
/// </summary>
/// <remarks>
/// Standard metadata (<c>EventId</c>, <c>OccurredAt</c>, <c>CorrelationId</c>, <c>OrganizationId</c>, <c>UserId</c>)
/// comes from <see cref="IntegrationEvent"/>. JSON fields carry a JSON object as text so this contract stays
/// dependency-free. No field may contain passwords, tokens, secrets or full request bodies.
/// </remarks>
/// <param name="SourceService">Publishing service, e.g. <c>nexora-useradmin</c>.</param>
/// <param name="Category"><c>Security</c>, <c>UserAdministration</c>, <c>Organization</c>, <c>Configuration</c>, <c>MasterData</c>, <c>Transaction</c> or <c>Platform</c>.</param>
/// <param name="Action">Dotted verb, e.g. <c>admin.organization.created</c>, <c>auth.login.failed</c>.</param>
/// <param name="Outcome"><c>Succeeded</c>, <c>Failed</c> or <c>Denied</c>.</param>
/// <param name="EntityType">Affected entity type, when applicable.</param>
/// <param name="EntityId">Affected entity or transaction reference, when applicable.</param>
/// <param name="Summary">Short human-readable description (max 500 characters, no secrets).</param>
/// <param name="PreviousValues">JSON object with the changed fields before the change, or <c>null</c>.</param>
/// <param name="NewValues">JSON object with the changed fields after the change, or <c>null</c>.</param>
/// <param name="ClientIp">Client address of the originating request, when available.</param>
/// <param name="UserAgent">User agent of the originating request, when available.</param>
/// <param name="Metadata">Extra context as a JSON object (e.g. the required permission), or <c>null</c>.</param>
public sealed record AuditRecordedV1(
    string SourceService,
    string Category,
    string Action,
    string Outcome,
    string? EntityType,
    string? EntityId,
    string Summary,
    string? PreviousValues,
    string? NewValues,
    string? ClientIp,
    string? UserAgent,
    string? Metadata) : IntegrationEvent;
