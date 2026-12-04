using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Notification.Application;
using Nexora.Notification.Infrastructure.Directory;
using Nexora.Notification.Infrastructure.Email;
using Nexora.Notification.Infrastructure.Persistence;

namespace Nexora.Notification.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the notification store (migrations and catalogue seed at start-up), Redis (permission and settings
    /// cache), the User Administration directory client, the email transport and the workers. Call before
    /// <c>AddNexoraMessaging</c>. The Pickup transport is refused outside Development (P3-Q12).
    /// </summary>
    public static IHostApplicationBuilder AddNotificationInfrastructure(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(NotificationOptions.SectionName);
        var settings = section.Get<NotificationOptions>() ?? new NotificationOptions();
        if (settings.Email.Mode == EmailOptions.PickupMode && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Notification:Email:Mode 'Pickup' is a Development-only transport; configure Smtp outside the Development environment.");
        }

        builder.Services.AddOptions<NotificationOptions>().Bind(section)
            .Validate(o => o.CallTimeoutSeconds is >= 1 and <= 120 && o.PostingExceptionCoalesceMinutes is >= 0 and <= 1440 && o.ContactPageSize is >= 1 and <= 500
                           && o.ContactSyncPollSeconds is >= 1 and <= 3600 && Uri.TryCreate(o.AppBaseUrl, UriKind.Absolute, out _),
                "Notification: CallTimeoutSeconds 1-120, PostingExceptionCoalesceMinutes 0-1440, ContactPageSize 1-500, ContactSyncPollSeconds 1-3600, AppBaseUrl an absolute URL.")
            .Validate(o => o.Email.Mode is EmailOptions.SmtpMode or EmailOptions.PickupMode, "Notification:Email:Mode must be Smtp or Pickup.")
            .Validate(o => o.Email.Mode != EmailOptions.PickupMode || !string.IsNullOrWhiteSpace(o.Email.PickupDirectory), "Notification:Email:PickupDirectory is required in Pickup mode.")
            .Validate(o => o.Email.Mode != EmailOptions.SmtpMode || (!string.IsNullOrWhiteSpace(o.Email.Host) && o.Email.Port is >= 1 and <= 65535
                           && Enum.TryParse<MailKit.Security.SecureSocketOptions>(o.Email.Security, true, out _)),
                "Notification:Email: Smtp mode needs Host, Port 1-65535 and Security (None, Auto, SslOnConnect, StartTls, StartTlsWhenAvailable).")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Email.SenderAddress) && o.Email.BatchSize is >= 1 and <= 500 && o.Email.PollSeconds is >= 1 and <= 600
                           && o.Email.TimeoutSeconds is >= 1 and <= 300 && o.Email.RetryDelaysSeconds.All(d => d is >= 1 and <= 86400) && o.Email.RetryDelaysSeconds.Length <= 10,
                "Notification:Email: SenderAddress required, BatchSize 1-500, PollSeconds 1-600, TimeoutSeconds 1-300, at most 10 RetryDelaysSeconds of 1-86400.")
            .ValidateOnStart();

        builder.AddNexoraDbContext<NotificationDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.Services.AddGrpcClient<UserDirectory.UserDirectoryClient>(c => c.Address = Uri.TryCreate(settings.UserDirectoryAddress, UriKind.Absolute, out var uri)
            ? uri
            : throw new InvalidOperationException($"'{NotificationOptions.SectionName}:{nameof(NotificationOptions.UserDirectoryAddress)}' must be configured."));

        // Relative to the build output (the file is copied there), not the content root: the services may start from any folder.
        var catalogPath = Path.Combine(AppContext.BaseDirectory, settings.CatalogDirectory, CatalogLocation.FileName);
        builder.Services.AddSingleton(new CatalogLocation(catalogPath));
        builder.Services.AddSingleton<ITransactionTypeCatalog, FileTransactionTypeCatalog>();
        builder.Services.AddScoped<IDataSeeder<NotificationDbContext>, CatalogSeeder>();

        // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
        builder.Services.AddScoped<INotificationStore, NotificationStore>();
        builder.Services.AddSingleton<IUserDirectory, GrpcUserDirectory>();
        builder.Services.AddSingleton<INotificationSettings, NotificationSettings>();
        builder.Services.AddScoped<NotificationDispatcher>();
        builder.Services.AddScoped<NotificationConsumer>();
        builder.Services.AddScoped<ContactProjector>();
        builder.Services.AddScoped<ContactSynchronizer>();
        if (settings.Email.Mode == EmailOptions.PickupMode)
        {
            builder.Services.AddScoped<IEmailTransport, PickupEmailTransport>();
        }
        else
        {
            builder.Services.AddScoped<IEmailTransport, SmtpEmailTransport>();
        }

        builder.Services.AddHostedService<EmailDispatchWorker>();
        builder.Services.AddHostedService<ContactSyncWorker>();
        return builder;
    }
}
