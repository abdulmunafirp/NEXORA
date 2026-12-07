using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Identity.Domain.LoginHistory;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;

namespace Nexora.Identity.Infrastructure.Persistence.Configurations;

internal sealed class IdentityUserConfiguration : IEntityTypeConfiguration<IdentityUser>
{
    public void Configure(EntityTypeBuilder<IdentityUser> builder)
    {
        builder.ToTable("identity_users");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).HasColumnName("user_id").ValueGeneratedNever();
        builder.Property(u => u.Username).HasMaxLength(IdentityUser.UsernameMaxLength).IsRequired();
        builder.HasIndex(u => u.Username).IsUnique(); // stored lower-case, so this is case-insensitive
        builder.Property(u => u.DisplayName).HasMaxLength(IdentityUser.DisplayNameMaxLength).IsRequired();
        builder.Property(u => u.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(u => u.OrganizationIds).HasColumnType("uuid[]").HasDefaultValueSql("'{}'").IsRequired();

        // Phase 3 C8: lower-cased; not unique here – User Administration owns uniqueness, a second match counts as no match.
        builder.Property(u => u.Email).HasMaxLength(IdentityUser.EmailMaxLength);
        builder.HasIndex(u => u.Email).HasDatabaseName("ix_identity_users_email");

        // Temporary first-time setup account (TemporarySetupAccount.md); false for every other user.
        builder.Property(u => u.TemporarySetup).HasDefaultValue(false);
        builder.Ignore(u => u.InSetup);
    }
}

/// <summary>Phase 3 C8 reset links: only the SHA-256 hash of the value is stored.</summary>
internal sealed class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> builder)
    {
        builder.ToTable("password_reset_tokens");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.HasOne<IdentityUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(t => t.TokenHash).HasMaxLength(PasswordResetToken.TokenHashLength).IsFixedLength().IsRequired();
        builder.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("ux_password_reset_tokens_hash");
        builder.HasIndex(t => new { t.UserId, t.CreatedAt }).HasDatabaseName("ix_password_reset_tokens_user");
    }
}

internal sealed class UserCredentialConfiguration : IEntityTypeConfiguration<UserCredential>
{
    public void Configure(EntityTypeBuilder<UserCredential> builder)
    {
        builder.ToTable("user_credentials");
        builder.HasKey(c => c.UserId);
        builder.Property(c => c.UserId).ValueGeneratedNever();
        builder.HasOne<IdentityUser>().WithOne().HasForeignKey<UserCredential>(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(c => c.PasswordHash).HasMaxLength(512);
        builder.Property(c => c.MustChangePassword).HasDefaultValue(true);
        builder.Property(c => c.FailedLoginCount).HasDefaultValue(0);
        builder.Ignore(c => c.HasPassword);
    }
}

internal sealed class PasswordHistoryConfiguration : IEntityTypeConfiguration<PasswordHistoryEntry>
{
    public void Configure(EntityTypeBuilder<PasswordHistoryEntry> builder)
    {
        builder.ToTable("password_history");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.HasOne<IdentityUser>().WithMany().HasForeignKey(h => h.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(h => h.PasswordHash).HasMaxLength(512).IsRequired();
        builder.Property(h => h.CreatedAt).HasDefaultValueSql("now()");
        builder.HasIndex(h => new { h.UserId, h.CreatedAt });
    }
}

internal sealed class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("user_sessions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasOne<IdentityUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(s => s.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(s => s.RevokedReason).HasMaxLength(30);
        builder.Property(s => s.ClientIp).HasMaxLength(UserSession.ClientIpMaxLength);
        builder.Property(s => s.UserAgent).HasMaxLength(UserSession.UserAgentMaxLength);
        builder.HasIndex(s => s.UserId).HasFilter("revoked_at is null").HasDatabaseName("ix_user_sessions_user_id_active");
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.HasOne<UserSession>().WithMany().HasForeignKey(t => t.SessionId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(t => t.TokenHash).HasColumnType("char(64)").IsRequired();
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => t.SessionId);
        builder.Property(t => t.IssuedAt).HasDefaultValueSql("now()");
        builder.HasOne<RefreshToken>().WithMany().HasForeignKey(t => t.ReplacedById).OnDelete(DeleteBehavior.SetNull);
        builder.Property(t => t.RowVersion).IsRowVersion();
        builder.Ignore(t => t.IsConsumed);
    }
}

internal sealed class LoginAttemptConfiguration : IEntityTypeConfiguration<LoginAttempt>
{
    public void Configure(EntityTypeBuilder<LoginAttempt> builder)
    {
        builder.ToTable("login_attempts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasOne<IdentityUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(a => a.UsernameAttempted).HasMaxLength(LoginAttempt.UsernameMaxLength).IsRequired();
        builder.Property(a => a.Result).HasMaxLength(LoginAttempt.ResultMaxLength).IsRequired();
        builder.Property(a => a.ClientIp).HasMaxLength(LoginAttempt.ClientIpMaxLength);
        builder.Property(a => a.UserAgent).HasMaxLength(LoginAttempt.UserAgentMaxLength);
        builder.Property(a => a.CorrelationId).HasMaxLength(LoginAttempt.CorrelationIdMaxLength);
        builder.Property(a => a.OccurredAt).HasDefaultValueSql("now()");

        // login_attempts.session_id references user_sessions, but sessions are purged after 7 days while the history
        // is kept longer: the reference is kept without a foreign key so the purge never touches the history.
        builder.HasIndex(a => new { a.UserId, a.OccurredAt }).IsDescending(false, true);
        builder.HasIndex(a => a.OccurredAt);
    }
}
