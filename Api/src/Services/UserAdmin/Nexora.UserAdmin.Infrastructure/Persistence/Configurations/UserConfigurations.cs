using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.UserAdmin.Domain.Organizations;
using Nexora.UserAdmin.Domain.Users;

namespace Nexora.UserAdmin.Infrastructure.Persistence.Configurations;

/// <remarks>The case-insensitive unique index on <c>lower(email)</c> is created in the migration (expression index).</remarks>
internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.Property(u => u.Username).HasMaxLength(User.UsernameMaxLength).IsRequired();
        builder.HasIndex(u => u.Username).IsUnique(); // stored lower-case, so this is case-insensitive
        builder.Property(u => u.Email).HasMaxLength(User.EmailMaxLength).IsRequired();
        builder.Property(u => u.FirstName).HasMaxLength(User.NamePartMaxLength).IsRequired();
        builder.Property(u => u.LastName).HasMaxLength(User.NamePartMaxLength).IsRequired();
        builder.Property(u => u.DisplayName).HasMaxLength(User.DisplayNameMaxLength).IsRequired();
        builder.Property(u => u.Phone).HasMaxLength(30);
        builder.Property(u => u.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(u => u.IdentityStatus).HasMaxLength(30).IsRequired().HasDefaultValue(IdentityStatus.Pending);
        builder.HasOne<OrganizationUnit>().WithMany().HasForeignKey(u => u.DefaultOrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(u => u.SystemDefined).HasDefaultValue(false);
        builder.Property(u => u.TemporarySetup).HasDefaultValue(false);
        builder.Property(u => u.DeactivatedReason).HasMaxLength(500);
        builder.Property(u => u.RowVersion).IsRowVersion();
        AuditColumns.Map(builder);

        builder.HasMany(u => u.Organizations).WithOne().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(u => u.Organizations).UsePropertyAccessMode(PropertyAccessMode.Field).HasField("_organizations");
    }
}

/// <summary>Profile pictures in their own table so that user queries never read image bytes.</summary>
internal sealed class UserAvatarConfiguration : IEntityTypeConfiguration<UserAvatar>
{
    public void Configure(EntityTypeBuilder<UserAvatar> builder)
    {
        builder.ToTable("user_avatars");
        builder.HasKey(a => a.UserId);
        builder.Property(a => a.UserId).ValueGeneratedNever();
        builder.Property(a => a.ContentType).HasMaxLength(30).IsRequired();
        builder.Property(a => a.Content).IsRequired();
        builder.HasOne<User>().WithOne().HasForeignKey<UserAvatar>(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class UserOrganizationConfiguration : IEntityTypeConfiguration<UserOrganization>
{
    public void Configure(EntityTypeBuilder<UserOrganization> builder)
    {
        builder.ToTable("user_organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.HasOne<OrganizationUnit>().WithMany().HasForeignKey(o => o.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(o => new { o.UserId, o.OrganizationId }).IsUnique();
        builder.HasIndex(o => o.UserId).IsUnique().HasFilter("is_default").HasDatabaseName("ux_user_organizations_user_id_default");
        builder.Property(o => o.IsDefault).HasDefaultValue(false);
        AuditColumns.Map(builder);
    }
}

/// <summary>One-time first-installation marker (single row, TemporarySetupAccount.md).</summary>
internal sealed class SetupStateConfiguration : IEntityTypeConfiguration<SetupState>
{
    public void Configure(EntityTypeBuilder<SetupState> builder)
    {
        builder.ToTable("setup_state", t => t.HasCheckConstraint("ck_setup_state_singleton", "id = 1"));
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.SetupAccountId).IsRequired();
        builder.Property(s => s.SetupAccountCreatedAt).IsRequired();
        builder.Ignore(s => s.IsCompleted);
    }
}
