using FluentValidation;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.Notification.Domain;

namespace Nexora.Notification.Application;

/// <summary>Inbox filters.</summary>
public static class InboxStatuses
{
    public const string Unread = "unread";
    public const string All = "all";
    public const string Archived = "archived";

    public static readonly IReadOnlyList<string> Values = [Unread, All, Archived];
}

public sealed record NotificationDto(Guid Id, string TypeCode, string Category, string Title, string Body, string? Link, int Count, DateTimeOffset CreatedAt, DateTimeOffset LastOccurredAt, DateTimeOffset? ReadAt, DateTimeOffset? ArchivedAt);

public sealed record UnreadCountDto(int Count, int PollSeconds);

public sealed record PreferenceDto(string Category, bool EmailEnabled, bool Locked, bool HasMandatory, IReadOnlyList<string> Types);

public sealed record PreferenceChange(string Category, bool EmailEnabled);

/// <summary>The caller (user id) and the company the inbox is shown for (N6: current company + company-less rows).</summary>
public sealed record InboxCaller(Guid UserId, Guid? OrganizationId)
{
    public static InboxCaller From(ICurrentUser user) =>
        Guid.TryParse(user.UserId, out var id) && user.ClientId is null
            ? new InboxCaller(id, user.OrganizationId)
            : throw new ForbiddenAccessException("The inbox belongs to a signed-in user.");
}

public sealed record ListMyNotifications(string? Status, int PageNumber = PagingLimits.MinPageNumber, int PageSize = PagingLimits.DefaultPageSize);

public sealed class ListMyNotificationsValidator : AbstractValidator<ListMyNotifications>
{
    public ListMyNotificationsValidator()
    {
        RuleFor(q => q.Status).Must(s => s is null || InboxStatuses.Values.Contains(s)).WithMessage("status must be unread, all or archived.");
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed record GetUnreadCount;

public sealed record MarkNotificationRead(Guid Id);

public sealed record MarkAllNotificationsRead;

public sealed record ArchiveNotification(Guid Id);

public sealed record GetMyPreferences;

public sealed record SetMyPreferences(IReadOnlyList<PreferenceChange> Changes);

public sealed class SetMyPreferencesValidator : AbstractValidator<SetMyPreferences>
{
    public SetMyPreferencesValidator()
    {
        RuleFor(c => c.Changes).NotNull();
        RuleForEach(c => c.Changes).ChildRules(change => change.RuleFor(x => x.Category).NotEmpty().MaximumLength(60));
    }
}

public static class InboxHandler
{
    public static async Task<PagedResult<NotificationDto>> Handle(ListMyNotifications query, INotificationStore store, ICurrentUser user, CancellationToken cancellationToken)
    {
        var caller = InboxCaller.From(user);
        var page = await store.ListNotificationsAsync(caller.UserId, caller.OrganizationId, query.Status ?? InboxStatuses.Unread, query.PageNumber, query.PageSize, cancellationToken);
        var categories = (await store.ListTypesAsync(cancellationToken)).ToDictionary(t => t.Code, t => t.Category);
        return new PagedResult<NotificationDto>(page.Items.Select(n => ToDto(n, categories)).ToList(), page.PageNumber, page.PageSize, page.TotalCount);
    }

    public static async Task<UnreadCountDto> Handle(GetUnreadCount query, INotificationStore store, INotificationSettings settings, ICurrentUser user, CancellationToken cancellationToken)
    {
        var caller = InboxCaller.From(user);
        return new UnreadCountDto(await store.CountUnreadAsync(caller.UserId, caller.OrganizationId, cancellationToken), await settings.PollSecondsAsync(caller.OrganizationId, cancellationToken));
    }

    public static async Task Handle(MarkNotificationRead command, INotificationStore store, IUnitOfWork unitOfWork, ICurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var notification = await OwnAsync(command.Id, store, user, cancellationToken);
        if (notification.MarkRead(time.GetUtcNow()))
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
    }

    public static async Task<int> Handle(MarkAllNotificationsRead command, INotificationStore store, ICurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var caller = InboxCaller.From(user);
        return await store.MarkAllReadAsync(caller.UserId, caller.OrganizationId, time.GetUtcNow(), cancellationToken);
    }

    public static async Task Handle(ArchiveNotification command, INotificationStore store, IUnitOfWork unitOfWork, ICurrentUser user, TimeProvider time, CancellationToken cancellationToken)
    {
        var notification = await OwnAsync(command.Id, store, user, cancellationToken);
        notification.Archive(time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public static async Task<IReadOnlyList<PreferenceDto>> Handle(GetMyPreferences query, INotificationStore store, ICurrentUser user, CancellationToken cancellationToken)
    {
        var caller = InboxCaller.From(user);
        return await PreferencesAsync(caller.UserId, store, cancellationToken);
    }

    public static async Task<IReadOnlyList<PreferenceDto>> Handle(SetMyPreferences command, INotificationStore store, IUnitOfWork unitOfWork, ICurrentUser user, CancellationToken cancellationToken)
    {
        var caller = InboxCaller.From(user);
        var types = await store.ListTypesAsync(cancellationToken);
        var existing = (await store.ListPreferencesAsync([caller.UserId], cancellationToken)).ToDictionary(p => p.Category, StringComparer.Ordinal);
        foreach (var change in command.Changes)
        {
            var categoryTypes = types.Where(t => t.Category == change.Category).ToList();
            if (categoryTypes.Count == 0)
            {
                throw new ValidationException([new FluentValidation.Results.ValidationFailure(nameof(PreferenceChange.Category), $"Unknown category '{change.Category}'.")]);
            }

            if (categoryTypes.All(t => t.Mandatory || !t.Allows(Channels.Email)))
            {
                continue;
            }

            if (existing.TryGetValue(change.Category, out var preference))
            {
                preference.Set(change.EmailEnabled);
            }
            else
            {
                store.Add(new UserPreference(caller.UserId, change.Category, change.EmailEnabled));
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await PreferencesAsync(caller.UserId, store, cancellationToken);
    }

    private static async Task<IReadOnlyList<PreferenceDto>> PreferencesAsync(Guid userId, INotificationStore store, CancellationToken cancellationToken)
    {
        var types = await store.ListTypesAsync(cancellationToken);
        var preferences = (await store.ListPreferencesAsync([userId], cancellationToken)).ToDictionary(p => p.Category, StringComparer.Ordinal);
        return types.GroupBy(t => t.Category)
            .OrderBy(g => g.Min(t => t.SortOrder))
            .Select(g =>
            {
                var locked = g.All(t => t.Mandatory || !t.Allows(Channels.Email));
                var enabled = locked || !preferences.TryGetValue(g.Key, out var p) || p.EmailEnabled;
                return new PreferenceDto(g.Key, enabled, locked, g.Any(t => t.Mandatory), g.OrderBy(t => t.SortOrder).Select(t => t.Title).ToList());
            })
            .ToList();
    }

    private static async Task<UserNotification> OwnAsync(Guid id, INotificationStore store, ICurrentUser user, CancellationToken cancellationToken)
    {
        var caller = InboxCaller.From(user);
        return await store.GetOwnNotificationAsync(id, caller.UserId, caller.OrganizationId, cancellationToken) ?? throw new NotFoundException("Notification", id);
    }

    private static NotificationDto ToDto(UserNotification n, IReadOnlyDictionary<string, string> categories) =>
        new(n.Id, n.TypeCode, categories.GetValueOrDefault(n.TypeCode) ?? string.Empty, n.Title, n.Body, n.Link, n.Count, n.CreatedAt, n.LastOccurredAt, n.ReadAt, n.ArchivedAt);
}
