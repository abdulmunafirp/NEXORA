using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;

namespace Nexora.Notification.Application;

/// <summary>Permission keys of the Notification service (Notifications.md §3). Own inbox and preferences need no key.</summary>
public static class NotificationPermissions
{
    public const string TemplateView = "notification.template.view";
    public const string TemplateConfigure = "notification.template.configure";
    public const string DeliveryView = "notification.delivery.view";
    public const string DeliveryRetry = "notification.delivery.retry";

    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(TemplateView, "View the notification templates of the active company and preview them."),
        new(TemplateConfigure, "Customise the notification templates of the active company and reset them to the standard text (audited)."),
        new(DeliveryView, "View the email delivery log of the active company (addresses masked)."),
        new(DeliveryRetry, "Retry a failed email of the active company (audited)."),
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];
}

/// <summary>Business settings declared by the Notification service (Notifications.md §3).</summary>
public static class NotificationSettingCatalog
{
    public const string ServiceName = "nexora-notification";
    public const string PollSecondsKey = "notification.poll-seconds";
    public const string EmailEnabledKey = "notification.email.enabled";
    public const int DefaultPollSeconds = 60;

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(PollSecondsKey, "Integer", "60", """{"min":15,"max":600}""", true, false,
            "How often (seconds, 15-600) the application checks for new in-app notifications (header bell)."),
        new(EmailEnabledKey, "Boolean", "true", null, true, true,
            "Send notification emails. When off, notifications still appear in the application and their emails are logged as suppressed."),
    ];
}

/// <summary>Codes of the seeded notification types used by the C7 consumers (the catalogue file is the source of the rest).</summary>
public static class NotificationTypeCodes
{
    public const string ApprovalRequested = "approval.requested";
    public const string ApprovalCompleted = "approval.completed";
    public const string ApprovalRejected = "approval.rejected";
    public const string PostingException = "posting.exception";
}

/// <summary>Placeholders every template may use: the absolute link of the notification and the coalesced count.</summary>
public static class BuiltInPlaceholders
{
    public const string Link = "link";

    public static readonly IReadOnlyList<string> All = [Link];
}

/// <summary>Technical settings (section <c>Notification</c> in appsettings.json).</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notification";

    /// <summary>gRPC address of User Administration (UserDirectory).</summary>
    public string UserDirectoryAddress { get; set; } = string.Empty;

    public int CallTimeoutSeconds { get; set; } = 10;

    /// <summary>Base URL of the application, used to make the links in emails absolute.</summary>
    public string AppBaseUrl { get; set; } = string.Empty;

    /// <summary>Folder of the catalogue and template seed file (relative to the build output folder).</summary>
    public string CatalogDirectory { get; set; } = "Catalog";

    /// <summary>N9: an unread posting-exception notification younger than this absorbs further failures.</summary>
    public int PostingExceptionCoalesceMinutes { get; set; } = 15;

    public int ContactPageSize { get; set; } = 500;

    /// <summary>Seconds between checks for a requested contacts re-read.</summary>
    public int ContactSyncPollSeconds { get; set; } = 10;

    public EmailOptions Email { get; set; } = new();
}

/// <summary>Email transport (section <c>Notification:Email</c>).</summary>
public sealed class EmailOptions
{
    public const string SmtpMode = "Smtp";
    public const string PickupMode = "Pickup";

    /// <summary><c>Smtp</c> or <c>Pickup</c> (Development only).</summary>
    public string Mode { get; set; } = SmtpMode;

    public string PickupDirectory { get; set; } = string.Empty;

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 587;

    /// <summary>MailKit <c>SecureSocketOptions</c>: None, Auto, SslOnConnect, StartTls, StartTlsWhenAvailable.</summary>
    public string Security { get; set; } = "StartTls";

    public string UserName { get; set; } = string.Empty;

    /// <summary>SMTP password – user secrets / secret store only.</summary>
    public string Password { get; set; } = string.Empty;

    public string SenderName { get; set; } = string.Empty;

    public string SenderAddress { get; set; } = string.Empty;

    /// <summary>Delays between attempts (N8); after the last one the message is Failed.</summary>
    /// <remarks>Empty by default: the configuration binder appends to an initialised array, so the defaults (60, 300, 900) live in appsettings.json.</remarks>
    public int[] RetryDelaysSeconds { get; set; } = [];

    public int BatchSize { get; set; } = 20;

    public int PollSeconds { get; set; } = 5;

    public int TimeoutSeconds { get; set; } = 30;
}
