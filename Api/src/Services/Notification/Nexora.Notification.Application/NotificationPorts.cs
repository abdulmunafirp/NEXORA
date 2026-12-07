using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Notification.Domain;

namespace Nexora.Notification.Application;

/// <summary>Persistence of the Notification service (one unit of work per use case, committed by <c>IUnitOfWork</c>).</summary>
public interface INotificationStore
{
    Task<NotificationType?> GetTypeAsync(string code, CancellationToken cancellationToken);

    Task<IReadOnlyList<NotificationType>> ListTypesAsync(CancellationToken cancellationToken);

    /// <summary>The global template and the company's override (either may be missing).</summary>
    Task<(NotificationTemplate? Global, NotificationTemplate? Override)> GetTemplatesAsync(string typeCode, string channel, Guid? organizationId, CancellationToken cancellationToken);

    /// <summary>Global templates and the company's overrides.</summary>
    Task<IReadOnlyList<NotificationTemplate>> ListTemplatesAsync(Guid? organizationId, CancellationToken cancellationToken);

    void Add(NotificationTemplate template);

    void Remove(NotificationTemplate template);

    /// <summary>Optimistic concurrency: the save fails (409) when the row changed since <paramref name="rowVersion"/>.</summary>
    void ExpectVersion(NotificationTemplate template, uint rowVersion);

    /// <summary>Whether a notification or email of the source already exists for the recipient (idempotency).</summary>
    Task<bool> AlreadyDeliveredAsync(string sourceKey, Guid recipientUserId, CancellationToken cancellationToken);

    /// <summary>The newest unread, not archived notification of the type for the recipient and company created since <paramref name="since"/>.</summary>
    Task<UserNotification?> FindCoalescibleAsync(Guid recipientUserId, Guid? organizationId, string typeCode, DateTimeOffset since, CancellationToken cancellationToken);

    void Add(UserNotification notification);

    void Add(EmailMessage message);

    Task<PagedResult<UserNotification>> ListNotificationsAsync(Guid userId, Guid? organizationId, string status, int pageNumber, int pageSize, CancellationToken cancellationToken);

    Task<int> CountUnreadAsync(Guid userId, Guid? organizationId, CancellationToken cancellationToken);

    /// <summary>The user's own notification visible in the company (current company or company-less); null otherwise.</summary>
    Task<UserNotification?> GetOwnNotificationAsync(Guid id, Guid userId, Guid? organizationId, CancellationToken cancellationToken);

    Task<int> MarkAllReadAsync(Guid userId, Guid? organizationId, DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<UserPreference>> ListPreferencesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    void Add(UserPreference preference);

    Task<IReadOnlyDictionary<Guid, UserContact>> FindContactsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    void Add(UserContact contact);

    /// <summary>Deletes the contact (only for <c>UserRemovedV1</c>: the temporary first-time setup account).</summary>
    void Remove(UserContact contact);

    Task<ContactSyncState?> GetContactSyncStateAsync(CancellationToken cancellationToken);

    void Add(ContactSyncState state);

    /// <summary>Requests a contacts re-read, committed immediately (outside the caller's unit of work).</summary>
    Task RequestContactSyncAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<PagedResult<EmailMessage>> ListEmailsAsync(Guid organizationId, EmailLogFilter filter, int pageNumber, int pageSize, CancellationToken cancellationToken);

    Task<EmailMessage?> GetEmailAsync(Guid id, Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>Filters of the email delivery log.</summary>
public sealed record EmailLogFilter(string? Status, string? TypeCode, DateOnly? From, DateOnly? To);

/// <summary>User Administration <c>UserDirectory</c> (gRPC with the service token; unavailable → <c>DependencyUnavailableException</c>).</summary>
public interface IUserDirectory
{
    Task<IReadOnlyList<Guid>> RoleHoldersAsync(Guid organizationId, Guid roleId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> PermissionHoldersAsync(Guid organizationId, string permissionKey, CancellationToken cancellationToken);

    Task<DirectoryContactPage> ContactsAsync(Guid? afterUserId, int limit, CancellationToken cancellationToken);
}

/// <summary>A contact read from User Administration.</summary>
public sealed record DirectoryContact(Guid UserId, string Username, string DisplayName, string Email, bool Active, IReadOnlyList<Guid> OrganizationIds);

/// <summary>A page of contacts.</summary>
public sealed record DirectoryContactPage(IReadOnlyList<DirectoryContact> Contacts, bool IsLast);

/// <summary>Effective business settings of the service (defaults when Configuration cannot answer).</summary>
public interface INotificationSettings
{
    Task<bool> EmailEnabledAsync(Guid? organizationId, CancellationToken cancellationToken);

    Task<int> PollSecondsAsync(Guid? organizationId, CancellationToken cancellationToken);
}

/// <summary>Display names and links of approval transaction types (catalogue file section <c>transactionTypes</c>).</summary>
public interface ITransactionTypeCatalog
{
    (string Name, string? Link) Describe(string transactionType);
}
