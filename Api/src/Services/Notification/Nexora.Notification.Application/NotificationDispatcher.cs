using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Notification.Domain;

namespace Nexora.Notification.Application;

/// <summary>One notification to deliver (after recipients were resolved).</summary>
/// <param name="TypeCode">Notification type.</param>
/// <param name="OrganizationId">Company; null for company-less notifications.</param>
/// <param name="Recipients">User ids (duplicates ignored).</param>
/// <param name="Model">Placeholder values.</param>
/// <param name="Link">Application route; null = the type's default link.</param>
/// <param name="SourceKey">Idempotency key of the source (unique per recipient).</param>
/// <param name="Coalesce">Fold into an unread notification of the same type (posting exceptions, N9).</param>
public sealed record DispatchRequest(
    string TypeCode, Guid? OrganizationId, IReadOnlyCollection<Guid> Recipients, IReadOnlyDictionary<string, string> Model, string? Link, string SourceKey, bool Coalesce = false);

/// <summary>Result counts (logged by the consumers).</summary>
public sealed record DispatchResult(int InApp, int EmailsQueued, int EmailsSuppressed, int Coalesced, int Skipped);

/// <summary>
/// Creates the in-app notifications and email messages of one request (Notifications.md §1.5) in the caller's unit of
/// work. Recipients without an active contact assigned to the company are skipped; a recipient whose contact is not
/// projected yet requests a contacts re-read and fails the message, so it is retried after the re-read.
/// </summary>
public sealed partial class NotificationDispatcher(
    INotificationStore store, INotificationSettings settings, IOptions<NotificationOptions> options, TimeProvider time, ILogger<NotificationDispatcher> logger)
{
    public async Task<DispatchResult> DispatchAsync(DispatchRequest request, CancellationToken cancellationToken)
    {
        var type = await store.GetTypeAsync(request.TypeCode, cancellationToken)
                   ?? throw new DomainException("notification.type_unknown", $"Notification type '{request.TypeCode}' is not in the catalogue.");
        var unknown = request.Model.Keys.Where(k => !type.Placeholders.Contains(k, StringComparer.Ordinal)).ToList();
        if (unknown.Count > 0)
        {
            throw new DomainException("notification.model_invalid", $"Model keys {string.Join(", ", unknown)} are not placeholders of '{type.Code}'.");
        }

        var recipients = request.Recipients.Where(id => id != Guid.Empty).Distinct().ToList();
        if (recipients.Count == 0)
        {
            return new DispatchResult(0, 0, 0, 0, 0);
        }

        var contacts = await store.FindContactsAsync(recipients, cancellationToken);
        await RequireContactsAsync(recipients, contacts, cancellationToken);

        var now = time.GetUtcNow();
        var link = request.Link ?? type.DefaultLink;
        var model = new Dictionary<string, string>(request.Model, StringComparer.Ordinal) { [BuiltInPlaceholders.Link] = AbsoluteLink(link) };
        var inApp = type.Allows(Channels.InApp) ? await EffectiveAsync(type.Code, Channels.InApp, request.OrganizationId, cancellationToken) : null;
        var email = type.Allows(Channels.Email) ? await EffectiveAsync(type.Code, Channels.Email, request.OrganizationId, cancellationToken) : null;
        var emailEnabled = email is null || await settings.EmailEnabledAsync(request.OrganizationId, cancellationToken);
        var optedOut = type.Mandatory || email is null
            ? []
            : (await store.ListPreferencesAsync(recipients, cancellationToken)).Where(p => p.Category == type.Category && !p.EmailEnabled).Select(p => p.UserId).ToHashSet();

        int created = 0, queued = 0, suppressed = 0, coalesced = 0, skipped = 0;
        foreach (var recipient in recipients)
        {
            var contact = contacts[recipient];
            if (!contact.CanReceive(request.OrganizationId) || await store.AlreadyDeliveredAsync(request.SourceKey, recipient, cancellationToken))
            {
                skipped++;
                continue;
            }

            UserNotification? notification = null;
            if (inApp is not null)
            {
                if (request.Coalesce && await store.FindCoalescibleAsync(recipient, request.OrganizationId, type.Code, now.AddMinutes(-options.Value.PostingExceptionCoalesceMinutes), cancellationToken) is { } open)
                {
                    var again = TemplateRenderer.Render(inApp, WithCount(model, open.Count + 1));
                    open.Coalesce(again.Title, again.BodyText, now);
                    coalesced++;
                    continue;
                }

                var text = TemplateRenderer.Render(inApp, WithCount(model, 1));
                notification = new UserNotification(recipient, request.OrganizationId, type.Code, text.Title, text.BodyText, link, request.SourceKey, now);
                store.Add(notification);
                created++;
            }

            if (email is not null)
            {
                var text = TemplateRenderer.Render(email, WithCount(model, 1));
                var reason = !emailEnabled ? SuppressReasons.Disabled
                    : optedOut.Contains(recipient) ? SuppressReasons.Preference
                    : string.IsNullOrWhiteSpace(contact.Email) ? SuppressReasons.NoAddress
                    : null;
                var message = reason is null
                    ? EmailMessage.Queue(notification?.Id, request.OrganizationId, recipient, type.Code, request.SourceKey, contact.Email, text.Subject, text.BodyText, text.BodyHtml, now)
                    : EmailMessage.Suppress(notification?.Id, request.OrganizationId, recipient, type.Code, request.SourceKey, contact.Email, text.Subject, text.BodyText, text.BodyHtml, reason, now);
                if (reason is not null && type.RedactAfterSend)
                {
                    message.Redact(); // C8 (E-C8-2): never kept for a security email that is not sent
                }

                store.Add(message);
                if (reason is null)
                {
                    queued++;
                }
                else
                {
                    suppressed++;
                }
            }
        }

        var result = new DispatchResult(created, queued, suppressed, coalesced, skipped);
        LogDispatched(logger, type.Code, request.SourceKey, created, queued, suppressed, coalesced, skipped);
        return result;
    }

    /// <summary>The company override, else the global template; a type without a template for a channel is a catalogue error.</summary>
    public async Task<TemplateText> EffectiveAsync(string typeCode, string channel, Guid? organizationId, CancellationToken cancellationToken)
    {
        var (global, companyOverride) = await store.GetTemplatesAsync(typeCode, channel, organizationId, cancellationToken);
        return (companyOverride ?? global)?.Text
               ?? throw new InvalidOperationException($"No {channel} template is seeded for notification type '{typeCode}'.");
    }

    public string AbsoluteLink(string? link)
    {
        if (string.IsNullOrEmpty(link) || Uri.TryCreate(link, UriKind.Absolute, out _))
        {
            return link ?? string.Empty;
        }

        return options.Value.AppBaseUrl.TrimEnd('/') + "/" + link.TrimStart('/');
    }

    private async Task RequireContactsAsync(List<Guid> recipients, IReadOnlyDictionary<Guid, UserContact> contacts, CancellationToken cancellationToken)
    {
        var missing = recipients.Where(id => !contacts.ContainsKey(id)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        // A user created before the contacts were loaded (or whose event is still queued): re-read the directory, then retry.
        // Committed at once – the message's own unit of work is rolled back by the exception below.
        await store.RequestContactSyncAsync(time.GetUtcNow(), cancellationToken);
        LogContactsMissing(logger, missing.Count, string.Join(", ", missing.Take(5)));
        throw new ContactsPendingException(missing.Count);
    }

    private static Dictionary<string, string> WithCount(Dictionary<string, string> model, int count) =>
        new(model, StringComparer.Ordinal) { [CountPlaceholder] = count.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    /// <summary>Occurrences folded into the notification (1 unless coalesced); used by the posting-exception templates.</summary>
    public const string CountPlaceholder = "count";

    [LoggerMessage(Level = LogLevel.Information, Message = "Notification {TypeCode} ({SourceKey}): {InApp} in-app, {Queued} email(s) queued, {Suppressed} suppressed, {Coalesced} coalesced, {Skipped} skipped.")]
    private static partial void LogDispatched(ILogger logger, string typeCode, string sourceKey, int inApp, int queued, int suppressed, int coalesced, int skipped);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} recipient(s) have no contact yet ({Sample}); contacts re-read requested, the message is retried.")]
    private static partial void LogContactsMissing(ILogger logger, int count, string sample);
}

/// <summary>Recipients without a projected contact: the message is retried after the contacts re-read (not a business failure).</summary>
public sealed class ContactsPendingException : Exception
{
    public ContactsPendingException(int count)
        : base($"{count} recipient(s) have no contact yet; retried after the contacts re-read.")
    {
    }

    public ContactsPendingException()
        : base("Recipients have no contact yet.")
    {
    }

    public ContactsPendingException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
