using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Notification.Application;
using Nexora.Notification.Domain;

namespace Nexora.Notification.Infrastructure.Persistence;

/// <summary>Public on purpose: Wolverine's generated handler code constructs it directly (no service location).</summary>
public sealed class NotificationStore(NotificationDbContext context) : INotificationStore
{
    public Task<NotificationType?> GetTypeAsync(string code, CancellationToken cancellationToken) =>
        context.NotificationTypes.FirstOrDefaultAsync(t => t.Code == code, cancellationToken);

    public async Task<IReadOnlyList<NotificationType>> ListTypesAsync(CancellationToken cancellationToken) =>
        await context.NotificationTypes.OrderBy(t => t.SortOrder).ToListAsync(cancellationToken);

    public async Task<(NotificationTemplate? Global, NotificationTemplate? Override)> GetTemplatesAsync(string typeCode, string channel, Guid? organizationId, CancellationToken cancellationToken)
    {
        var rows = await context.Templates
            .Where(t => t.TypeCode == typeCode && t.Channel == channel && t.Locale == NotificationTemplate.DefaultLocale && (t.OrganizationId == null || t.OrganizationId == organizationId))
            .ToListAsync(cancellationToken);
        return (rows.FirstOrDefault(t => t.OrganizationId is null), organizationId is null ? null : rows.FirstOrDefault(t => t.OrganizationId == organizationId));
    }

    public async Task<IReadOnlyList<NotificationTemplate>> ListTemplatesAsync(Guid? organizationId, CancellationToken cancellationToken) =>
        await context.Templates.Where(t => t.OrganizationId == null || t.OrganizationId == organizationId).ToListAsync(cancellationToken);

    public void Add(NotificationTemplate template) => context.Templates.Add(template);

    public void Remove(NotificationTemplate template) => context.Templates.Remove(template);

    public void ExpectVersion(NotificationTemplate template, uint rowVersion) =>
        context.Entry(template).Property(t => t.RowVersion).OriginalValue = rowVersion;

    public async Task<bool> AlreadyDeliveredAsync(string sourceKey, Guid recipientUserId, CancellationToken cancellationToken) =>
        context.Notifications.Local.Any(n => n.SourceKey == sourceKey && n.RecipientUserId == recipientUserId)
        || await context.Notifications.AnyAsync(n => n.SourceKey == sourceKey && n.RecipientUserId == recipientUserId, cancellationToken)
        || await context.EmailMessages.AnyAsync(m => m.SourceKey == sourceKey && m.RecipientUserId == recipientUserId, cancellationToken);

    public Task<UserNotification?> FindCoalescibleAsync(Guid recipientUserId, Guid? organizationId, string typeCode, DateTimeOffset since, CancellationToken cancellationToken) =>
        context.Notifications
            .Where(n => n.RecipientUserId == recipientUserId && n.OrganizationId == organizationId && n.TypeCode == typeCode && n.ReadAt == null && n.ArchivedAt == null && n.CreatedAt >= since)
            .OrderByDescending(n => n.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(UserNotification notification) => context.Notifications.Add(notification);

    public void Add(EmailMessage message) => context.EmailMessages.Add(message);

    public async Task<PagedResult<UserNotification>> ListNotificationsAsync(Guid userId, Guid? organizationId, string status, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = Visible(userId, organizationId);
        query = status switch
        {
            InboxStatuses.Unread => query.Where(n => n.ReadAt == null && n.ArchivedAt == null),
            InboxStatuses.Archived => query.Where(n => n.ArchivedAt != null),
            _ => query.Where(n => n.ArchivedAt == null),
        };
        var total = await query.LongCountAsync(cancellationToken);
        var items = await query.OrderByDescending(n => n.LastOccurredAt).ThenByDescending(n => n.Id)
            .Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).AsNoTracking().ToListAsync(cancellationToken);
        return new PagedResult<UserNotification>(items, pageNumber, pageSize, total);
    }

    public Task<int> CountUnreadAsync(Guid userId, Guid? organizationId, CancellationToken cancellationToken) =>
        Visible(userId, organizationId).CountAsync(n => n.ReadAt == null && n.ArchivedAt == null, cancellationToken);

    public Task<UserNotification?> GetOwnNotificationAsync(Guid id, Guid userId, Guid? organizationId, CancellationToken cancellationToken) =>
        Visible(userId, organizationId).FirstOrDefaultAsync(n => n.Id == id, cancellationToken);

    public Task<int> MarkAllReadAsync(Guid userId, Guid? organizationId, DateTimeOffset now, CancellationToken cancellationToken) =>
        Visible(userId, organizationId).Where(n => n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), cancellationToken);

    public async Task<IReadOnlyList<UserPreference>> ListPreferencesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        await context.Preferences.Where(p => userIds.Contains(p.UserId)).ToListAsync(cancellationToken);

    public void Add(UserPreference preference) => context.Preferences.Add(preference);

    public async Task<IReadOnlyDictionary<Guid, UserContact>> FindContactsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        var found = await context.Contacts.Where(c => userIds.Contains(c.UserId)).ToListAsync(cancellationToken);
        foreach (var added in context.Contacts.Local.Where(c => userIds.Contains(c.UserId) && found.All(f => f.UserId != c.UserId)))
        {
            found.Add(added);
        }

        return found.ToDictionary(c => c.UserId);
    }

    public void Add(UserContact contact) => context.Contacts.Add(contact);

    public void Remove(UserContact contact) => context.Contacts.Remove(contact);

    public Task<ContactSyncState?> GetContactSyncStateAsync(CancellationToken cancellationToken) =>
        context.ContactSyncStates.FirstOrDefaultAsync(s => s.Id == ContactSyncState.SingletonId, cancellationToken);

    public void Add(ContactSyncState state) => context.ContactSyncStates.Add(state);

    public async Task RequestContactSyncAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO notification.contact_sync_state (id, requested_at) VALUES (1, {now}) ON CONFLICT (id) DO UPDATE SET requested_at = EXCLUDED.requested_at",
            cancellationToken);

    public async Task<PagedResult<EmailMessage>> ListEmailsAsync(Guid organizationId, EmailLogFilter filter, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var query = context.EmailMessages.AsNoTracking().Where(m => m.OrganizationId == organizationId);
        if (filter.Status is { } status)
        {
            query = query.Where(m => m.Status == status);
        }

        if (filter.TypeCode is { } type)
        {
            query = query.Where(m => m.TypeCode == type);
        }

        if (filter.From is { } from)
        {
            var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(m => m.CreatedAt >= start);
        }

        if (filter.To is { } to)
        {
            var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(m => m.CreatedAt < end);
        }

        var total = await query.LongCountAsync(cancellationToken);
        var items = await query.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Skip(PagingLimits.Skip(pageNumber, pageSize)).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<EmailMessage>(items, pageNumber, pageSize, total);
    }

    public Task<EmailMessage?> GetEmailAsync(Guid id, Guid organizationId, CancellationToken cancellationToken) =>
        context.EmailMessages.FirstOrDefaultAsync(m => m.Id == id && m.OrganizationId == organizationId, cancellationToken);

    private IQueryable<UserNotification> Visible(Guid userId, Guid? organizationId) =>
        context.Notifications.Where(n => n.RecipientUserId == userId && (n.OrganizationId == null || n.OrganizationId == organizationId));
}
