using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Audit.Domain.AuditRecords;

namespace Nexora.Audit.Infrastructure.Persistence.Configurations;

/// <remarks>
/// The table itself is created by hand-written SQL in the initial migration (monthly range partitions on
/// <c>occurred_at</c>, append-only trigger, grants); this mapping must stay consistent with it.
/// </remarks>
internal sealed class AuditRecordConfiguration : IEntityTypeConfiguration<AuditRecord>
{
    public void Configure(EntityTypeBuilder<AuditRecord> builder)
    {
        builder.ToTable("audit_records");
        builder.HasKey(r => new { r.Id, r.OccurredAt });
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.SequenceNumber).IsRequired();
        builder.Property(r => r.OccurredAt).IsRequired();
        builder.Property(r => r.RecordedAt).IsRequired();
        builder.Property(r => r.SourceService).HasMaxLength(AuditRecord.SourceServiceMaxLength).IsRequired();
        builder.Property(r => r.Category).HasMaxLength(AuditRecord.CategoryMaxLength).IsRequired();
        builder.Property(r => r.Action).HasMaxLength(AuditRecord.ActionMaxLength).IsRequired();
        builder.Property(r => r.Outcome).HasMaxLength(AuditRecord.OutcomeMaxLength).IsRequired();
        builder.Property(r => r.UserId).HasMaxLength(AuditRecord.UserIdMaxLength);
        builder.Property(r => r.EntityType).HasMaxLength(AuditRecord.EntityTypeMaxLength);
        builder.Property(r => r.EntityId).HasMaxLength(AuditRecord.EntityIdMaxLength);
        builder.Property(r => r.Summary).HasMaxLength(AuditRecord.SummaryMaxLength).IsRequired();
        builder.Property(r => r.PreviousValues).HasColumnType("jsonb");
        builder.Property(r => r.NewValues).HasColumnType("jsonb");
        builder.Property(r => r.ClientIp).HasMaxLength(AuditRecord.ClientIpMaxLength);
        builder.Property(r => r.UserAgent).HasMaxLength(AuditRecord.UserAgentMaxLength);
        builder.Property(r => r.CorrelationId).HasMaxLength(AuditRecord.CorrelationIdMaxLength);
        builder.Property(r => r.Metadata).HasColumnType("jsonb");
        builder.Property(r => r.PreviousHash).HasColumnType("char(64)").IsRequired();
        builder.Property(r => r.RecordHash).HasColumnType("char(64)").IsRequired();

        builder.HasIndex(r => new { r.SequenceNumber, r.OccurredAt }).IsUnique();
        builder.HasIndex(r => r.OccurredAt);
        builder.HasIndex(r => new { r.UserId, r.OccurredAt });
        builder.HasIndex(r => new { r.OrganizationId, r.OccurredAt });
        builder.HasIndex(r => new { r.EntityType, r.EntityId });
        builder.HasIndex(r => r.CorrelationId);
    }
}

internal sealed class AuditChainCheckpointConfiguration : IEntityTypeConfiguration<AuditChainCheckpoint>
{
    public void Configure(EntityTypeBuilder<AuditChainCheckpoint> builder)
    {
        builder.ToTable("audit_chain_checkpoints");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.LastSequenceNumber).IsRequired();
        builder.Property(c => c.LastRecordHash).HasColumnType("char(64)").IsRequired();
        builder.Property(c => c.Reason).HasMaxLength(30).IsRequired();
        builder.Property(c => c.CreatedAt).IsRequired().HasDefaultValueSql("now()");
        builder.HasIndex(c => c.LastSequenceNumber);
    }
}

/// <summary>The user directory (next_step.md R3): names for the user ids of audit records. An ordinary, updatable table.</summary>
internal sealed class AuditUserConfiguration : IEntityTypeConfiguration<AuditUser>
{
    public void Configure(EntityTypeBuilder<AuditUser> builder)
    {
        builder.ToTable("user_directory");
        builder.HasKey(u => u.UserId);
        builder.Property(u => u.UserId).HasMaxLength(AuditUser.UserIdMaxLength);
        builder.Property(u => u.Username).HasMaxLength(AuditUser.UsernameMaxLength).IsRequired();
        builder.Property(u => u.DisplayName).HasMaxLength(AuditUser.DisplayNameMaxLength).IsRequired();
        builder.Property(u => u.UpdatedAt).IsRequired();
        builder.HasIndex(u => u.Username);
    }
}
