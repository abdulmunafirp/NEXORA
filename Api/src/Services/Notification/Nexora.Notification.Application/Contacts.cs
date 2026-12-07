using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Contracts.IntegrationEvents;
using Nexora.Contracts.IntegrationEvents.Users;
using Nexora.Notification.Domain;

namespace Nexora.Notification.Application;

/// <summary>Contacts projection from User Administration events (Notifications.md §1.9): the newest event wins.</summary>
public sealed class ContactProjector(INotificationStore store, IProcessedEventStore processed, IUnitOfWork unitOfWork)
{
    public async Task ApplyAsync(IIntegrationEvent message, string consumer, Guid userId, Action<UserContact, DateTimeOffset> apply, CancellationToken cancellationToken)
    {
        if (await processed.HasBeenProcessedAsync(message.EventId, consumer, cancellationToken))
        {
            return;
        }

        var contacts = await store.FindContactsAsync([userId], cancellationToken);
        if (!contacts.TryGetValue(userId, out var contact))
        {
            contact = new UserContact(userId);
            store.Add(contact);
        }

        apply(contact, message.OccurredAt);
        processed.MarkProcessed(message.EventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class UserCreatedHandler(ContactProjector projector)
{
    public Task Handle(UserCreatedV1 created, CancellationToken cancellationToken) =>
        projector.ApplyAsync(created, "notification.user-created", created.TargetUserId,
            (c, at) => c.Apply(created.Username, created.DisplayName, created.Email, null, created.OrganizationIds, at), cancellationToken);
}

public sealed class UserUpdatedHandler(ContactProjector projector)
{
    public Task Handle(UserUpdatedV1 updated, CancellationToken cancellationToken) =>
        projector.ApplyAsync(updated, "notification.user-updated", updated.TargetUserId,
            (c, at) => c.Apply(null, updated.DisplayName, updated.Email, null, updated.OrganizationIds, at), cancellationToken);
}

public sealed class UserDeactivatedHandler(ContactProjector projector)
{
    public Task Handle(UserDeactivatedV1 deactivated, CancellationToken cancellationToken) =>
        projector.ApplyAsync(deactivated, "notification.user-deactivated", deactivated.TargetUserId, (c, at) => c.Apply(null, null, null, false, null, at), cancellationToken);
}

public sealed class UserReactivatedHandler(ContactProjector projector)
{
    public Task Handle(UserReactivatedV1 reactivated, CancellationToken cancellationToken) =>
        projector.ApplyAsync(reactivated, "notification.user-reactivated", reactivated.TargetUserId, (c, at) => c.Apply(null, null, null, true, null, at), cancellationToken);
}

/// <summary>
/// <c>UserRemovedV1</c> → the contact is deleted (TemporarySetupAccount.md, decision D1: only the temporary first-time
/// setup account is ever removed). Idempotent; an unknown contact only marks the event.
/// </summary>
public sealed class UserRemovedHandler(INotificationStore store, IProcessedEventStore processed, IUnitOfWork unitOfWork)
{
    public const string ConsumerName = "notification.user-removed";

    public async Task Handle(UserRemovedV1 removed, CancellationToken cancellationToken)
    {
        if (await processed.HasBeenProcessedAsync(removed.EventId, ConsumerName, cancellationToken))
        {
            return;
        }

        var contacts = await store.FindContactsAsync([removed.TargetUserId], cancellationToken);
        if (contacts.TryGetValue(removed.TargetUserId, out var contact))
        {
            store.Remove(contact);
        }

        processed.MarkProcessed(removed.EventId, ConsumerName);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>
/// N10: loads every user's contact from <c>UserDirectory.ListContacts</c> – at the first start and whenever a consumer
/// met a recipient without a contact. Directory rows are stamped with the read time; an event newer than the read wins.
/// </summary>
public sealed partial class ContactSynchronizer(INotificationStore store, IUserDirectory directory, IUnitOfWork unitOfWork, IOptions<NotificationOptions> options, TimeProvider time, ILogger<ContactSynchronizer> logger)
{
    /// <summary>Runs a load when none completed yet or one was requested; returns true when a load ran.</summary>
    public async Task<bool> RunIfDueAsync(CancellationToken cancellationToken)
    {
        var state = await store.GetContactSyncStateAsync(cancellationToken);
        if (state is { CompletedAt: not null, RequestedAt: null })
        {
            return false;
        }

        var started = time.GetUtcNow();
        if (state is null)
        {
            state = new ContactSyncState(started);
            store.Add(state);
        }

        var count = 0;
        Guid? after = null;
        while (true)
        {
            var page = await directory.ContactsAsync(after, options.Value.ContactPageSize, cancellationToken);
            var existing = await store.FindContactsAsync(page.Contacts.Select(c => c.UserId).ToList(), cancellationToken);
            foreach (var row in page.Contacts)
            {
                if (!existing.TryGetValue(row.UserId, out var contact))
                {
                    contact = new UserContact(row.UserId);
                    store.Add(contact);
                }

                contact.Apply(row.Username, row.DisplayName, row.Email, row.Active, row.OrganizationIds, started);
                count++;
            }

            if (page.IsLast || page.Contacts.Count == 0)
            {
                break;
            }

            after = page.Contacts[^1].UserId;
        }

        state.Complete(started, time.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogLoaded(logger, count);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Contacts loaded from User Administration: {Count} user(s).")]
    private static partial void LogLoaded(ILogger logger, int count);
}
