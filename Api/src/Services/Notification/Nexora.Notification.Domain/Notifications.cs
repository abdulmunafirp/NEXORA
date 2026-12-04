using Nexora.BuildingBlocks.Domain;

namespace Nexora.Notification.Domain;

/// <summary>Delivery channels of a notification type (Notifications.md §1.1).</summary>
public static class Channels
{
    public const string InApp = "InApp";
    public const string Email = "Email";

    public static readonly IReadOnlyList<string> All = [InApp, Email];
}

/// <summary>Email message states (Notifications.md §1.5–§1.6).</summary>
public static class EmailStatuses
{
    public const string Queued = "Queued";
    public const string Sent = "Sent";
    public const string Failed = "Failed";
    public const string Suppressed = "Suppressed";

    public static readonly IReadOnlyList<string> All = [Queued, Sent, Failed, Suppressed];
}

/// <summary>Why an email was not queued.</summary>
public static class SuppressReasons
{
    /// <summary>Email is switched off for the company (<c>notification.email.enabled</c>).</summary>
    public const string Disabled = "disabled";

    /// <summary>The user switched email off for the type's category.</summary>
    public const string Preference = "preference";

    /// <summary>The contact has no email address.</summary>
    public const string NoAddress = "no_address";
}

/// <summary>
/// A notification type of the seeded catalogue (<c>Catalog/notification-types.json</c>, refreshed at start-up). Mandatory
/// types ignore the users' email preferences.
/// </summary>
public sealed class NotificationType
{
    public const int CodeMaxLength = 80;

    private NotificationType()
    {
    }

    public NotificationType(string code, string category, string title, IReadOnlyList<string> channels, bool mandatory, IReadOnlyList<string> placeholders, string? defaultLink, string sampleModelJson, int sortOrder, bool redactAfterSend = false)
    {
        Code = code;
        Apply(category, title, channels, mandatory, placeholders, defaultLink, sampleModelJson, sortOrder, redactAfterSend);
    }

    public string Code { get; private set; } = string.Empty;

    public string Category { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public List<string> Channels { get; private set; } = [];

    public bool Mandatory { get; private set; }

    /// <summary>Placeholder names the type's templates may use (<c>{{name}}</c>).</summary>
    public List<string> Placeholders { get; private set; } = [];

    public string? DefaultLink { get; private set; }

    /// <summary>JSON object of sample placeholder values (template preview).</summary>
    public string SampleModelJson { get; private set; } = "{}";

    public int SortOrder { get; private set; }

    /// <summary>Phase 3 C8 (E-C8-2): the stored email body is replaced by a marker once sent, failed or suppressed (it carries a secret link).</summary>
    public bool RedactAfterSend { get; private set; }

    public bool Allows(string channel) => Channels.Contains(channel, StringComparer.Ordinal);

    /// <summary>Replaces the catalogue facts from the seed file; true when anything changed.</summary>
    public bool Apply(string category, string title, IReadOnlyList<string> channels, bool mandatory, IReadOnlyList<string> placeholders, string? defaultLink, string sampleModelJson, int sortOrder, bool redactAfterSend = false)
    {
        var changed = Category != category || Title != title || !Channels.SequenceEqual(channels) || Mandatory != mandatory || !Placeholders.SequenceEqual(placeholders)
                      || DefaultLink != defaultLink || SampleModelJson != sampleModelJson || SortOrder != sortOrder || RedactAfterSend != redactAfterSend;
        RedactAfterSend = redactAfterSend;
        Category = category;
        Title = title;
        Channels = [.. channels];
        Mandatory = mandatory;
        Placeholders = [.. placeholders];
        DefaultLink = defaultLink;
        SampleModelJson = sampleModelJson;
        SortOrder = sortOrder;
        return changed;
    }
}

/// <summary>The texts of one template (subject for email, title for in-app; HTML body for email only).</summary>
public sealed record TemplateText(string? Subject, string? Title, string BodyText, string? BodyHtml);

/// <summary>
/// A template of one type and channel (Notifications.md §1.2): the global template (organisation null, from the seed
/// files) or a company's override, which wins for that company's notifications.
/// </summary>
public sealed class NotificationTemplate
{
    public const int SubjectMaxLength = 200;
    public const int TitleMaxLength = 200;
    public const int BodyMaxLength = 8000;
    public const string DefaultLocale = "en";

    private NotificationTemplate()
    {
    }

    private NotificationTemplate(Guid id, string typeCode, string channel, Guid? organizationId, TemplateText text, DateTimeOffset now, string? by)
    {
        Id = id;
        TypeCode = typeCode;
        Channel = channel;
        Locale = DefaultLocale;
        OrganizationId = organizationId;
        Set(text, now, by);
    }

    public Guid Id { get; private set; }

    public string TypeCode { get; private set; } = string.Empty;

    public string Channel { get; private set; } = string.Empty;

    public string Locale { get; private set; } = DefaultLocale;

    /// <summary>Null for the global template.</summary>
    public Guid? OrganizationId { get; private set; }

    public string? Subject { get; private set; }

    public string? Title { get; private set; }

    public string BodyText { get; private set; } = string.Empty;

    public string? BodyHtml { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    public uint RowVersion { get; private set; }

    public TemplateText Text => new(Subject, Title, BodyText, BodyHtml);

    public static NotificationTemplate Global(string typeCode, string channel, TemplateText text, DateTimeOffset now) =>
        new(Guid.CreateVersion7(), typeCode, channel, null, text, now, "system:seed");

    public static NotificationTemplate Override(string typeCode, string channel, Guid organizationId, TemplateText text, DateTimeOffset now, string? by) =>
        new(Guid.CreateVersion7(), typeCode, channel, organizationId, text, now, by);

    public void Set(TemplateText text, DateTimeOffset now, string? by)
    {
        Subject = text.Subject;
        Title = text.Title;
        BodyText = text.BodyText;
        BodyHtml = text.BodyHtml;
        UpdatedAt = now;
        UpdatedBy = by;
    }
}

/// <summary>
/// An in-app notification of one recipient (table <c>notifications</c>). <see cref="SourceKey"/> with the recipient is
/// unique, so a redelivered message never creates a second row. <see cref="Count"/> grows when posting exceptions are
/// coalesced (N9).
/// </summary>
public sealed class UserNotification
{
    public const int TitleMaxLength = 300;
    public const int BodyMaxLength = 8000;
    public const int LinkMaxLength = 500;
    public const int SourceKeyMaxLength = 200;

    private UserNotification()
    {
    }

    public UserNotification(Guid recipientUserId, Guid? organizationId, string typeCode, string title, string body, string? link, string sourceKey, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        RecipientUserId = recipientUserId;
        OrganizationId = organizationId;
        TypeCode = typeCode;
        Title = Truncate(title, TitleMaxLength);
        Body = Truncate(body, BodyMaxLength);
        Link = link;
        SourceKey = sourceKey;
        Count = 1;
        CreatedAt = now;
        LastOccurredAt = now;
    }

    public Guid Id { get; private set; }

    public Guid RecipientUserId { get; private set; }

    /// <summary>Company of the notification; null for company-less (security) notifications.</summary>
    public Guid? OrganizationId { get; private set; }

    public string TypeCode { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public string? Link { get; private set; }

    public string SourceKey { get; private set; } = string.Empty;

    public int Count { get; private set; } = 1;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset LastOccurredAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    public bool MarkRead(DateTimeOffset now)
    {
        if (ReadAt is not null)
        {
            return false;
        }

        ReadAt = now;
        return true;
    }

    public void Archive(DateTimeOffset now)
    {
        ReadAt ??= now;
        ArchivedAt ??= now;
    }

    /// <summary>One more occurrence folded into this unread notification (posting-exception coalescing).</summary>
    public void Coalesce(string title, string body, DateTimeOffset now)
    {
        Count++;
        Title = Truncate(title, TitleMaxLength);
        Body = Truncate(body, BodyMaxLength);
        LastOccurredAt = now;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>
/// An email of one recipient (Notifications.md §1.6). Queued messages are sent by the dispatch worker with back-off;
/// after the last attempt they are Failed and may be retried by an administrator.
/// </summary>
public sealed class EmailMessage
{
    public const int AddressMaxLength = 320;
    public const int ErrorMaxLength = 1000;

    private EmailMessage()
    {
    }

    private EmailMessage(Guid? notificationId, Guid? organizationId, Guid recipientUserId, string typeCode, string sourceKey, string? toAddress, string subject, string bodyText, string? bodyHtml, DateTimeOffset now)
    {
        Id = Guid.CreateVersion7();
        NotificationId = notificationId;
        OrganizationId = organizationId;
        RecipientUserId = recipientUserId;
        TypeCode = typeCode;
        SourceKey = sourceKey;
        ToAddress = toAddress ?? string.Empty;
        ToMasked = EmailAddressMask.Mask(toAddress);
        Subject = subject.Length <= NotificationTemplate.SubjectMaxLength ? subject : subject[..NotificationTemplate.SubjectMaxLength];
        BodyText = bodyText;
        BodyHtml = bodyHtml;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid? NotificationId { get; private set; }

    public Guid? OrganizationId { get; private set; }

    public Guid RecipientUserId { get; private set; }

    public string TypeCode { get; private set; } = string.Empty;

    public string SourceKey { get; private set; } = string.Empty;

    /// <summary>Full address – only for the transport, never returned by lists.</summary>
    public string ToAddress { get; private set; } = string.Empty;

    public string ToMasked { get; private set; } = string.Empty;

    public string Subject { get; private set; } = string.Empty;

    public string BodyText { get; private set; } = string.Empty;

    public string? BodyHtml { get; private set; }

    public string Status { get; private set; } = EmailStatuses.Queued;

    public string? SuppressReason { get; private set; }

    public int Attempts { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Phase 3 C8 (E-C8-2): the bodies were replaced by <see cref="RedactedText"/>; such an email cannot be retried.</summary>
    public bool BodyRedacted { get; private set; }

    public const string RedactedText = "[redacted]";

    /// <summary>Replaces the stored bodies (subject and status stay for the delivery log).</summary>
    public void Redact()
    {
        BodyText = RedactedText;
        BodyHtml = BodyHtml is null ? null : RedactedText;
        BodyRedacted = true;
    }

    public static EmailMessage Queue(Guid? notificationId, Guid? organizationId, Guid recipientUserId, string typeCode, string sourceKey, string toAddress, string subject, string bodyText, string? bodyHtml, DateTimeOffset now) =>
        new(notificationId, organizationId, recipientUserId, typeCode, sourceKey, toAddress, subject, bodyText, bodyHtml, now) { NextAttemptAt = now };

    public static EmailMessage Suppress(Guid? notificationId, Guid? organizationId, Guid recipientUserId, string typeCode, string sourceKey, string? toAddress, string subject, string bodyText, string? bodyHtml, string reason, DateTimeOffset now) =>
        new(notificationId, organizationId, recipientUserId, typeCode, sourceKey, toAddress, subject, bodyText, bodyHtml, now) { Status = EmailStatuses.Suppressed, SuppressReason = reason };

    public void MarkSent(DateTimeOffset now)
    {
        Attempts++;
        Status = EmailStatuses.Sent;
        SentAt = now;
        NextAttemptAt = null;
        LastError = null;
    }

    /// <summary>A failed attempt: the next one after <paramref name="retryDelay"/>, or Failed when none is left.</summary>
    public void MarkAttemptFailed(string error, TimeSpan? retryDelay, DateTimeOffset now)
    {
        Attempts++;
        LastError = error.Length <= ErrorMaxLength ? error : error[..ErrorMaxLength];
        if (retryDelay is { } delay)
        {
            NextAttemptAt = now + delay;
        }
        else
        {
            Status = EmailStatuses.Failed;
            NextAttemptAt = null;
        }
    }

    /// <summary>Administrator retry of a Failed message: queued again with the attempts reset.</summary>
    public void Retry(DateTimeOffset now)
    {
        if (Status != EmailStatuses.Failed)
        {
            throw new DomainException("notification.email_not_failed", "Only a failed email can be retried.");
        }

        if (BodyRedacted)
        {
            throw new DomainException("notification.email_redacted", "This security email was redacted and cannot be sent again; the user requests a new one.");
        }

        Status = EmailStatuses.Queued;
        Attempts = 0;
        NextAttemptAt = now;
    }
}

/// <summary>Masks an email address for lists and logs: <c>j***@example.com</c>.</summary>
public static class EmailAddressMask
{
    public static string Mask(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return string.Empty;
        }

        var at = address.IndexOf('@', StringComparison.Ordinal);
        return at <= 0 ? "***" : $"{address[0]}***{address[at..]}";
    }
}

/// <summary>A user's email switch for one category (in-app is always on; mandatory types ignore it).</summary>
public sealed class UserPreference
{
    private UserPreference()
    {
    }

    public UserPreference(Guid userId, string category, bool emailEnabled)
    {
        UserId = userId;
        Category = category;
        EmailEnabled = emailEnabled;
    }

    public Guid UserId { get; private set; }

    public string Category { get; private set; } = string.Empty;

    public bool EmailEnabled { get; private set; }

    public void Set(bool emailEnabled) => EmailEnabled = emailEnabled;
}

/// <summary>
/// Contact details of a user (Notifications.md §1.9), projected from User Administration events; the newest
/// <see cref="SourceOccurredAt"/> wins. Backfilled through <c>UserDirectory.ListContacts</c>.
/// </summary>
public sealed class UserContact
{
    private UserContact()
    {
    }

    public UserContact(Guid userId)
    {
        UserId = userId;
    }

    public Guid UserId { get; private set; }

    public string Username { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public bool Active { get; private set; } = true;

    public List<Guid> OrganizationIds { get; private set; } = [];

    public DateTimeOffset SourceOccurredAt { get; private set; }

    /// <summary>Applies newer facts; false (nothing changed) when <paramref name="occurredAt"/> is older than the row.</summary>
    public bool Apply(string? username, string? displayName, string? email, bool? active, IReadOnlyList<Guid>? organizationIds, DateTimeOffset occurredAt)
    {
        if (occurredAt < SourceOccurredAt)
        {
            return false;
        }

        Username = username ?? Username;
        DisplayName = displayName ?? DisplayName;
        Email = email ?? Email;
        Active = active ?? Active;
        if (organizationIds is not null)
        {
            OrganizationIds = [.. organizationIds];
        }

        SourceOccurredAt = occurredAt;
        return true;
    }

    public bool CanReceive(Guid? organizationId) => Active && (organizationId is not { } org || OrganizationIds.Contains(org));
}

/// <summary>Singleton row of the contacts backfill (<c>UserDirectory.ListContacts</c>).</summary>
public sealed class ContactSyncState
{
    public const int SingletonId = 1;

    private ContactSyncState()
    {
    }

    public ContactSyncState(DateTimeOffset requestedAt)
    {
        Id = SingletonId;
        RequestedAt = requestedAt;
    }

    public int Id { get; private set; }

    public DateTimeOffset? RequestedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public void Request(DateTimeOffset now) => RequestedAt = now;

    public void Complete(DateTimeOffset requestedBefore, DateTimeOffset now)
    {
        CompletedAt = now;
        if (RequestedAt is { } requested && requested <= requestedBefore)
        {
            RequestedAt = null;
        }
    }
}
