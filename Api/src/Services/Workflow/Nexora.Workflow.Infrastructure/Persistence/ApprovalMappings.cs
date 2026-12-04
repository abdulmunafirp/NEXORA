using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Workflow.Domain.Approvals;
using Nexora.Workflow.Domain.Organizations;

namespace Nexora.Workflow.Infrastructure.Persistence;

/// <summary>Approval rules (Phase2A_Database_Design.md §5.2). The partial selection index is created in the migration.</summary>
internal sealed class ApprovalRuleConfiguration : IEntityTypeConfiguration<ApprovalRule>
{
    public void Configure(EntityTypeBuilder<ApprovalRule> builder)
    {
        builder.ToTable("approval_rules", t =>
        {
            t.HasCheckConstraint("ck_approval_rules_amounts", "amount_from >= 0 AND (amount_to IS NULL OR amount_to > amount_from)");
            t.HasCheckConstraint("ck_approval_rules_priority", "priority >= 0");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<WorkflowOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WorkflowOrganization>().WithMany().HasForeignKey(r => r.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.TransactionType).HasMaxLength(ApprovalRule.TypeMaxLength).IsRequired();
        builder.Property(r => r.Name).HasMaxLength(ApprovalRule.NameMaxLength).IsRequired();
        builder.Property(r => r.AmountFrom).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(r => r.AmountTo).HasPrecision(19, 4);
        builder.Property(r => r.RequireIndependentApprover).HasDefaultValue(true).HasSentinel(true);
        builder.Property(r => r.Priority).HasDefaultValue(100).HasSentinel(100);
        builder.Property(r => r.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(r => r.RowVersion).IsRowVersion();
        builder.HasMany(r => r.Levels).WithOne().HasForeignKey(l => l.RuleId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Levels).HasField("levels").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ApprovalRuleLevelConfiguration : IEntityTypeConfiguration<ApprovalRuleLevel>
{
    public void Configure(EntityTypeBuilder<ApprovalRuleLevel> builder)
    {
        builder.ToTable("approval_rule_levels", t => t.HasCheckConstraint("ck_approval_rule_levels_level", "level BETWEEN 1 AND 10"));
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.ApproverRoleName).HasMaxLength(ApprovalRule.RoleNameMaxLength).IsRequired();
        builder.HasIndex(l => new { l.RuleId, l.Level }).IsUnique();
    }
}

/// <summary>
/// Approval instances. <c>organization_id</c> is a logical reference (Phase2A_Sprint8_Plan.md D-C7-3); the branch is
/// always filled (the company id for company level), like the Engine's journals.
/// </summary>
internal sealed class ApprovalInstanceConfiguration : IEntityTypeConfiguration<ApprovalInstance>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<ApprovalInstance> builder)
    {
        builder.ToTable("approval_instances", t =>
        {
            t.HasCheckConstraint("ck_approval_instances_status", "status IN ('Pending','Approved','Rejected','Withdrawn','AutoApproved')");
            t.HasCheckConstraint("ck_approval_instances_rule", "(rule_id IS NULL) = (status = 'AutoApproved')");
            t.HasCheckConstraint("ck_approval_instances_level", "current_level >= 1");
        });
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.TransactionType).HasMaxLength(ApprovalRule.TypeMaxLength).IsRequired();
        builder.Property(i => i.Amount).HasPrecision(19, 4);
        builder.Property(i => i.CurrencyCode).HasColumnType("char(3)").IsRequired();
        builder.Property(i => i.Status).HasMaxLength(30).IsRequired();
        builder.Property(i => i.CurrentLevel).HasDefaultValue((short)1).HasSentinel((short)1);
        builder.Property(i => i.Summary).HasColumnType("jsonb").IsRequired()
            .HasConversion(v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<InstanceSummary>(v, Json)!);
        builder.Property(i => i.RuleSnapshot).HasColumnType("jsonb")
            .HasConversion(v => v == null ? null : JsonSerializer.Serialize(v, Json), v => v == null ? null : JsonSerializer.Deserialize<RuleSnapshot>(v, Json));
        builder.HasOne<ApprovalRule>().WithMany().HasForeignKey(i => i.RuleId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(i => i.RowVersion).IsRowVersion();
        builder.HasMany(i => i.Steps).WithOne().HasForeignKey(s => s.InstanceId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(i => i.Steps).HasField("steps").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(i => i.IsPending);
        builder.Ignore(i => i.LevelCount);
        builder.Ignore(i => i.RequireIndependentApprover);
        builder.Ignore(i => i.PendingLevel);
        builder.HasIndex(i => i.SubmissionId).IsUnique().HasDatabaseName("ux_approval_instances_submission_id");
        builder.HasIndex(i => new { i.TransactionType, i.TransactionId });
        builder.HasIndex(i => new { i.OrganizationId, i.Status });
    }
}

/// <summary>Decisions (append-only). The partial "one user, one level" index is created in the migration.</summary>
internal sealed class ApprovalStepConfiguration : IEntityTypeConfiguration<ApprovalStep>
{
    public void Configure(EntityTypeBuilder<ApprovalStep> builder)
    {
        builder.ToTable("approval_steps", t =>
        {
            t.HasCheckConstraint("ck_approval_steps_decision", "decision IN ('Approved','Rejected')");
            t.HasCheckConstraint("ck_approval_steps_reject_comment", "decision <> 'Rejected' OR length(comment) >= 5");
        });
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.DecidedByName).HasMaxLength(ApprovalStep.NameMaxLength).IsRequired();
        builder.Property(s => s.Decision).HasMaxLength(30).IsRequired();
        builder.Property(s => s.Comment).HasMaxLength(ApprovalStep.CommentMaxLength);
        builder.Property(s => s.Override).HasColumnName("system_override").HasDefaultValue(false);
        builder.HasIndex(s => new { s.InstanceId, s.Level }).IsUnique();
    }
}
