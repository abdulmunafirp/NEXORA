using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Notification.Domain;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Notification.Infrastructure.Persistence;

/// <summary>
/// Database of the Notification service (<c>nexora_notification</c>, schema <c>notification</c>; Phase3_Database_Design.md
/// §6). No other service accesses it. Rows are per user or per company – no data-scope filter (the inbox filters by the
/// caller, the administration lists by the active company).
/// </summary>
public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public const string Schema = "notification";
    public const string WolverineSchema = "wolverine";

    public DbSet<NotificationType> NotificationTypes => Set<NotificationType>();

    public DbSet<NotificationTemplate> Templates => Set<NotificationTemplate>();

    public DbSet<UserNotification> Notifications => Set<UserNotification>();

    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();

    public DbSet<UserPreference> Preferences => Set<UserPreference>();

    public DbSet<UserContact> Contacts => Set<UserContact>();

    public DbSet<ContactSyncState> ContactSyncStates => Set<ContactSyncState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class NotificationDbContextDesignTimeFactory : IDesignTimeDbContextFactory<NotificationDbContext>
{
    public NotificationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<NotificationDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_notification", typeof(NotificationDbContext).Assembly.GetName().Name!);
        return new NotificationDbContext(options.Options);
    }
}

internal sealed class NotificationTypeMapping : IEntityTypeConfiguration<NotificationType>
{
    public void Configure(EntityTypeBuilder<NotificationType> builder)
    {
        builder.ToTable("notification_types");
        builder.HasKey(t => t.Code);
        builder.Property(t => t.Code).HasMaxLength(NotificationType.CodeMaxLength);
        builder.Property(t => t.Category).HasMaxLength(60).IsRequired();
        builder.Property(t => t.Title).HasMaxLength(200).IsRequired();
        builder.Property(t => t.Channels).HasColumnType("text[]");
        builder.Property(t => t.Placeholders).HasColumnType("text[]");
        builder.Property(t => t.DefaultLink).HasMaxLength(UserNotification.LinkMaxLength);
        builder.Property(t => t.SampleModelJson).HasColumnName("sample_model").HasColumnType("jsonb");
    }
}

internal sealed class NotificationTemplateMapping : IEntityTypeConfiguration<NotificationTemplate>
{
    public void Configure(EntityTypeBuilder<NotificationTemplate> builder)
    {
        builder.ToTable("notification_templates", t => t.HasCheckConstraint("ck_notification_templates_channel", "channel IN ('InApp', 'Email')"));
        builder.HasKey(t => t.Id);
        builder.Property(t => t.TypeCode).HasMaxLength(NotificationType.CodeMaxLength).IsRequired();
        builder.Property(t => t.Channel).HasMaxLength(10).IsRequired();
        builder.Property(t => t.Locale).HasMaxLength(10).IsRequired();
        builder.Property(t => t.Subject).HasMaxLength(NotificationTemplate.SubjectMaxLength);
        builder.Property(t => t.Title).HasMaxLength(NotificationTemplate.TitleMaxLength);
        builder.Property(t => t.BodyText).HasMaxLength(NotificationTemplate.BodyMaxLength).IsRequired();
        builder.Property(t => t.BodyHtml).HasMaxLength(NotificationTemplate.BodyMaxLength);
        builder.Property(t => t.UpdatedBy).HasMaxLength(100);
        builder.Property(t => t.RowVersion).IsRowVersion();
        builder.HasOne<NotificationType>().WithMany().HasForeignKey(t => t.TypeCode).OnDelete(DeleteBehavior.Restrict);

        // One template per type, channel, locale and owner; NULLS NOT DISTINCT makes the global row unique too.
        builder.HasIndex(t => new { t.TypeCode, t.Channel, t.Locale, t.OrganizationId }).IsUnique().AreNullsDistinct(false).HasDatabaseName("ux_notification_templates_owner");
    }
}

internal sealed class UserNotificationMapping : IEntityTypeConfiguration<UserNotification>
{
    public void Configure(EntityTypeBuilder<UserNotification> builder)
    {
        builder.ToTable("notifications");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.TypeCode).HasMaxLength(NotificationType.CodeMaxLength).IsRequired();
        builder.Property(n => n.Title).HasMaxLength(UserNotification.TitleMaxLength).IsRequired();
        builder.Property(n => n.Body).HasMaxLength(UserNotification.BodyMaxLength).IsRequired();
        builder.Property(n => n.Link).HasMaxLength(UserNotification.LinkMaxLength);
        builder.Property(n => n.SourceKey).HasMaxLength(UserNotification.SourceKeyMaxLength).IsRequired();
        builder.HasIndex(n => new { n.SourceKey, n.RecipientUserId }).IsUnique().HasDatabaseName("ux_notifications_source_recipient");
        builder.HasIndex(n => new { n.RecipientUserId, n.OrganizationId, n.ArchivedAt, n.CreatedAt }).HasDatabaseName("ix_notifications_inbox").IsDescending(false, false, false, true);
    }
}

internal sealed class EmailMessageMapping : IEntityTypeConfiguration<EmailMessage>
{
    public void Configure(EntityTypeBuilder<EmailMessage> builder)
    {
        builder.ToTable("email_messages", t => t.HasCheckConstraint("ck_email_messages_status", "status IN ('Queued', 'Sent', 'Failed', 'Suppressed')"));
        builder.HasKey(m => m.Id);
        builder.Property(m => m.TypeCode).HasMaxLength(NotificationType.CodeMaxLength).IsRequired();
        builder.Property(m => m.SourceKey).HasMaxLength(UserNotification.SourceKeyMaxLength).IsRequired();
        builder.Property(m => m.ToAddress).HasMaxLength(EmailMessage.AddressMaxLength).IsRequired();
        builder.Property(m => m.ToMasked).HasMaxLength(EmailMessage.AddressMaxLength).IsRequired();
        builder.Property(m => m.Subject).HasMaxLength(NotificationTemplate.SubjectMaxLength).IsRequired();
        builder.Property(m => m.BodyText).IsRequired();
        builder.Property(m => m.Status).HasMaxLength(12).IsRequired();
        builder.Property(m => m.SuppressReason).HasMaxLength(30);
        builder.Property(m => m.LastError).HasMaxLength(EmailMessage.ErrorMaxLength);
        builder.HasIndex(m => new { m.SourceKey, m.RecipientUserId }).IsUnique().HasDatabaseName("ux_email_messages_source_recipient");
        builder.HasIndex(m => m.NextAttemptAt).HasFilter("status = 'Queued'").HasDatabaseName("ix_email_messages_due");
        builder.HasIndex(m => new { m.OrganizationId, m.CreatedAt }).HasDatabaseName("ix_email_messages_log").IsDescending(false, true);
    }
}

internal sealed class UserPreferenceMapping : IEntityTypeConfiguration<UserPreference>
{
    public void Configure(EntityTypeBuilder<UserPreference> builder)
    {
        builder.ToTable("user_preferences");
        builder.HasKey(p => new { p.UserId, p.Category });
        builder.Property(p => p.Category).HasMaxLength(60);
    }
}

internal sealed class UserContactMapping : IEntityTypeConfiguration<UserContact>
{
    public void Configure(EntityTypeBuilder<UserContact> builder)
    {
        builder.ToTable("user_contacts");
        builder.HasKey(c => c.UserId);
        builder.Property(c => c.UserId).ValueGeneratedNever();
        builder.Property(c => c.Username).HasMaxLength(100).IsRequired();
        builder.Property(c => c.DisplayName).HasMaxLength(200).IsRequired();
        builder.Property(c => c.Email).HasMaxLength(EmailMessage.AddressMaxLength).IsRequired();
        builder.Property(c => c.OrganizationIds).HasColumnType("uuid[]");
    }
}

internal sealed class ContactSyncStateMapping : IEntityTypeConfiguration<ContactSyncState>
{
    public void Configure(EntityTypeBuilder<ContactSyncState> builder)
    {
        builder.ToTable("contact_sync_state", t => t.HasCheckConstraint("ck_contact_sync_state_singleton", "id = 1"));
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
    }
}
