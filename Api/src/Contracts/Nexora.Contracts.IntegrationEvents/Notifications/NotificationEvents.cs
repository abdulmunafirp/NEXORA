namespace Nexora.Contracts.IntegrationEvents.Notifications;

/// <summary>
/// Command to the Notification service (Notifications.md §1.4, Phase 3 C7): notify users of one notification type. The
/// base <see cref="IntegrationEvent.EventId"/> is the request id (idempotency key) and
/// <see cref="IntegrationEvent.OrganizationId"/> the company the notification belongs to (null for company-less security
/// notifications). Exactly one of <paramref name="RecipientUserIds"/> (non-empty) and <paramref name="RecipientPermission"/>
/// is given; permission holders are resolved in the request's company.
/// </summary>
/// <param name="TypeCode">Registered notification type, e.g. <c>report.ready</c>.</param>
/// <param name="RecipientUserIds">Users to notify (empty when a permission is given).</param>
/// <param name="RecipientPermission">Permission whose holders in the company are notified (null when user ids are given).</param>
/// <param name="Model">Placeholder values of the type's templates (only the type's placeholders are allowed).</param>
/// <param name="Link">Application route opened from the notification (null = the type's default link).</param>
public sealed record NotificationRequestedV1(
    string TypeCode,
    IReadOnlyList<Guid> RecipientUserIds,
    string? RecipientPermission,
    IReadOnlyDictionary<string, string> Model,
    string? Link) : IntegrationEvent;
