using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary><c>operational_reconciliation_runs</c> (Phase4_Database_Design.md §25.1; <c>claimed_at</c> added as built, as the Phase 3 runs).</summary>
internal sealed class OperationalReconciliationRunConfiguration : IEntityTypeConfiguration<OperationalReconciliationRun>
{
    public void Configure(EntityTypeBuilder<OperationalReconciliationRun> builder)
    {
        builder.ToTable("operational_reconciliation_runs", t =>
        {
            t.HasCheckConstraint("ck_operational_reconciliation_runs_trigger", $"trigger IN ({ReportingCompanyConfiguration.List(ReconciliationTriggers.All)})");
            t.HasCheckConstraint("ck_operational_reconciliation_runs_outcome", $"outcome IN ({ReportingCompanyConfiguration.List(ReconciliationOutcomes.All)})");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Trigger).HasMaxLength(10).IsRequired();
        builder.Property(r => r.Outcome).HasMaxLength(10).IsRequired().HasDefaultValue(ReconciliationOutcomes.Running);
        foreach (var amount in new[]
                 {
                     nameof(OperationalReconciliationRun.StockExpected), nameof(OperationalReconciliationRun.StockGl), nameof(OperationalReconciliationRun.PayableExpected),
                     nameof(OperationalReconciliationRun.PayableGl), nameof(OperationalReconciliationRun.AccrualUnbilled), nameof(OperationalReconciliationRun.AccrualGl),
                     nameof(OperationalReconciliationRun.CustomerMetalExpected), nameof(OperationalReconciliationRun.CustomerMetalGl),
                 })
        {
            builder.Property(amount).HasPrecision(19, 4);
        }

        builder.Property(r => r.FailureReason).HasMaxLength(OperationalReconciliationRun.FailureReasonMaxLength);
        builder.Property(r => r.RequestedBy).HasMaxLength(OperationalReconciliationRun.RequestedByMaxLength);
        builder.HasIndex(r => r.OrganizationId).IsUnique().HasFilter("outcome = 'Running'").HasDatabaseName("ux_operational_reconciliation_runs_running");
        builder.HasIndex(r => new { r.OrganizationId, r.StartedAt }).IsDescending(false, true).HasDatabaseName("ix_operational_reconciliation_runs_org_started");
    }
}

/// <summary><c>operational_reconciliation_differences</c> (Phase4_Database_Design.md §25.2).</summary>
internal sealed class OperationalReconciliationDifferenceConfiguration : IEntityTypeConfiguration<OperationalReconciliationDifference>
{
    public void Configure(EntityTypeBuilder<OperationalReconciliationDifference> builder)
    {
        builder.ToTable("operational_reconciliation_differences", t =>
        {
            t.HasCheckConstraint("ck_operational_reconciliation_differences_check", $"check_code IN ({ReportingCompanyConfiguration.List(OperationalChecks.All)})");
            t.HasCheckConstraint("ck_operational_reconciliation_differences_kind", $"kind IN ({ReportingCompanyConfiguration.List(OperationalKinds.All)})");
        });
        builder.HasKey(d => new { d.RunId, d.Seq });
        builder.HasOne<OperationalReconciliationRun>().WithMany().HasForeignKey(d => d.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(d => d.CheckCode).HasMaxLength(2).IsRequired();
        builder.Property(d => d.Kind).HasMaxLength(30).IsRequired();
        builder.Property(d => d.SourceModule).HasMaxLength(OperationalReconciliationDifference.ModuleMaxLength);
        builder.Property(d => d.DocumentType).HasMaxLength(OperationalReconciliationDifference.ModuleMaxLength);
        builder.Property(d => d.DocumentId).HasMaxLength(OperationalReconciliationDifference.DocumentIdMaxLength);
        builder.Property(d => d.DocumentNumber).HasMaxLength(OperationalReconciliationDifference.NumberMaxLength);
        builder.Property(d => d.JournalNumber).HasMaxLength(OperationalReconciliationDifference.NumberMaxLength);
        builder.Property(d => d.AccountCode).HasMaxLength(OperationalReconciliationDifference.AccountCodeMaxLength);
        foreach (var amount in new[] { nameof(OperationalReconciliationDifference.Expected), nameof(OperationalReconciliationDifference.Actual), nameof(OperationalReconciliationDifference.Difference) })
        {
            builder.Property(amount).HasPrecision(19, 4);
        }

        builder.Property(d => d.Message).HasMaxLength(OperationalReconciliationDifference.MessageMaxLength).IsRequired();
    }
}
