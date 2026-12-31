using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Reporting.Domain.Ledger;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>Ledger projection tables (Phase3_Database_Design.md §2.2, C2). Written only by set-based SQL (consumers, swap).</summary>
internal sealed class LedgerLineConfiguration : IEntityTypeConfiguration<LedgerLine>
{
    public void Configure(EntityTypeBuilder<LedgerLine> builder)
    {
        builder.ToTable("ledger_lines", t =>
        {
            t.HasCheckConstraint("ck_ledger_lines_one_side", "debit >= 0 AND credit >= 0 AND (debit = 0) <> (credit = 0)");
            t.HasCheckConstraint("ck_ledger_lines_journal_class", $"journal_class IN ({ReportingCompanyConfiguration.List(JournalClasses.All)})");
        });
        builder.HasKey(l => l.GlEntryId);
        builder.Property(l => l.GlEntryId).ValueGeneratedNever();
        builder.Property(l => l.JournalNumber).HasMaxLength(50).IsRequired();
        builder.Property(l => l.JournalType).HasMaxLength(30).IsRequired();
        builder.Property(l => l.JournalClass).HasMaxLength(10).IsRequired();
        builder.Property(l => l.DocumentRef).HasMaxLength(100);
        builder.Property(l => l.Description).HasMaxLength(500).IsRequired();
        builder.Property(l => l.Debit).HasPrecision(19, 4);
        builder.Property(l => l.Credit).HasPrecision(19, 4);
        builder.Property(l => l.SourceModule).HasMaxLength(50).IsRequired();
        builder.Property(l => l.SourceDocumentType).HasMaxLength(50);
        builder.Property(l => l.SourceDocumentId).HasMaxLength(100);
        builder.HasIndex(l => new { l.OrganizationId, l.LedgerAccountId, l.PostingDate, l.JournalNumber, l.LineNo }).HasDatabaseName("ix_ledger_lines_ledger");
        builder.HasIndex(l => new { l.OrganizationId, l.PeriodId });
        builder.HasIndex(l => new { l.OrganizationId, l.OrganizationUnitId });
        builder.HasIndex(l => l.JournalId);
        builder.HasIndex(l => new { l.OrganizationId, l.PartyId }).HasFilter("party_id IS NOT NULL");

        // C5 (E-C5-2): journal header details; registers read journals by date and number.
        builder.Property(l => l.Narration).HasMaxLength(1000);
        builder.Property(l => l.VoucherMode).HasMaxLength(10);
        builder.Property(l => l.InstrumentNo).HasMaxLength(100);
        builder.Property(l => l.Payee).HasMaxLength(200);
        builder.HasIndex(l => new { l.OrganizationId, l.PostingDate, l.JournalNumber }).HasDatabaseName("ix_ledger_lines_register");
        builder.HasIndex(l => new { l.OrganizationId, l.ReversalOfJournalId }).HasFilter("reversal_of_journal_id IS NOT NULL").HasDatabaseName("ix_ledger_lines_reversal_of");
    }
}

internal sealed class PeriodBalanceConfiguration : IEntityTypeConfiguration<PeriodBalance>
{
    public void Configure(EntityTypeBuilder<PeriodBalance> builder)
    {
        builder.ToTable("period_balances", t =>
        {
            t.HasCheckConstraint("ck_period_balances_totals", "debit_total >= 0 AND credit_total >= 0");
            t.HasCheckConstraint("ck_period_balances_journal_class", $"journal_class IN ({ReportingCompanyConfiguration.List(JournalClasses.All)})");
        });
        builder.HasKey(b => new { b.OrganizationId, b.LedgerAccountId, b.PeriodId, b.OrganizationUnitId, b.JournalClass });
        builder.Property(b => b.JournalClass).HasMaxLength(10);
        builder.Property(b => b.DebitTotal).HasPrecision(19, 4);
        builder.Property(b => b.CreditTotal).HasPrecision(19, 4);
        builder.HasIndex(b => new { b.OrganizationId, b.PeriodId });
    }
}

internal sealed class ProjectedOpenItemConfiguration : IEntityTypeConfiguration<ProjectedOpenItem>
{
    public void Configure(EntityTypeBuilder<ProjectedOpenItem> builder)
    {
        builder.ToTable("open_items", t =>
        {
            t.HasCheckConstraint("ck_open_items_side", "side IN ('Dr','Cr')");
            t.HasCheckConstraint("ck_open_items_amounts", "open_amount >= 0 AND open_amount <= original_amount");
        });
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.JournalNumber).HasMaxLength(50).IsRequired();
        builder.Property(i => i.Kind).HasMaxLength(20).IsRequired();
        builder.Property(i => i.Side).HasMaxLength(2).IsRequired();
        builder.Property(i => i.DocumentRef).HasMaxLength(100);
        builder.Property(i => i.OriginalAmount).HasPrecision(19, 4);
        builder.Property(i => i.OpenAmount).HasPrecision(19, 4);
        builder.Property(i => i.Status).HasMaxLength(20).IsRequired();
        builder.HasIndex(i => new { i.OrganizationId, i.PartyId, i.Status });
        builder.HasIndex(i => new { i.OrganizationId, i.LedgerAccountId });
        builder.HasIndex(i => new { i.OrganizationId, i.DueDate });
    }
}

/// <summary>C5 (E-C5-1): the allocation history; written by the allocation consumer (highest version wins) and the rebuild swap.</summary>
internal sealed class ProjectedAllocationConfiguration : IEntityTypeConfiguration<ProjectedAllocation>
{
    public void Configure(EntityTypeBuilder<ProjectedAllocation> builder)
    {
        builder.ToTable("allocations", t => t.HasCheckConstraint("ck_allocations_amount", "amount > 0"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Amount).HasPrecision(19, 4);
        builder.Property(a => a.Source).HasMaxLength(20).IsRequired();
        builder.HasIndex(a => new { a.OrganizationId, a.PartyId });
        builder.HasIndex(a => a.DebitOpenItemId);
        builder.HasIndex(a => a.CreditOpenItemId);
    }
}

/// <summary>Rebuild / load runs (§2.3). The shadow tables are created by raw SQL in the migration (UNLOGGED).</summary>
internal sealed class RebuildRunConfiguration : IEntityTypeConfiguration<RebuildRun>
{
    public void Configure(EntityTypeBuilder<RebuildRun> builder)
    {
        builder.ToTable("rebuild_runs", t =>
        {
            t.HasCheckConstraint("ck_rebuild_runs_status", $"status IN ({ReportingCompanyConfiguration.List(RunStatuses.All)})");
            t.HasCheckConstraint("ck_rebuild_runs_kind", $"kind IN ({ReportingCompanyConfiguration.List(RebuildKinds.All)})");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Kind).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Reason).HasMaxLength(RebuildRun.ReasonMaxLength);
        builder.Property(r => r.LiveChecksum).HasColumnType("jsonb");
        builder.Property(r => r.RebuiltChecksum).HasColumnType("jsonb");
        builder.Property(r => r.Message).HasMaxLength(RebuildRun.MessageMaxLength);
        // C12a: one running ledger run and one running operational run per company (the two never block each other).
        // Named indexes: two indexes on the same column are distinct only by name in the EF model.
        builder.HasIndex(r => r.OrganizationId, "ux_rebuild_runs_running").HasDatabaseName("ux_rebuild_runs_running").IsUnique()
            .HasFilter($"status = 'Running' AND kind IN ({ReportingCompanyConfiguration.List(RebuildKinds.Ledger)})");
        builder.HasIndex(r => r.OrganizationId, "ux_rebuild_runs_operational_running").HasDatabaseName("ux_rebuild_runs_operational_running").IsUnique()
            .HasFilter($"status = 'Running' AND kind IN ({ReportingCompanyConfiguration.List(RebuildKinds.Operational)})");
        builder.HasIndex(r => new { r.OrganizationId, r.RequestedAt });
    }
}

internal sealed class ReconciliationRunConfiguration : IEntityTypeConfiguration<ReconciliationRun>
{
    public void Configure(EntityTypeBuilder<ReconciliationRun> builder)
    {
        builder.ToTable("reconciliation_runs", t =>
        {
            t.HasCheckConstraint("ck_reconciliation_runs_status", $"status IN ({ReportingCompanyConfiguration.List(ReconciliationOutcomes.All)})");
            t.HasCheckConstraint("ck_reconciliation_runs_trigger", $"trigger IN ({ReportingCompanyConfiguration.List(ReconciliationTriggers.All)})");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Trigger).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Message).HasMaxLength(ReconciliationRun.MessageMaxLength);
        builder.HasIndex(r => r.OrganizationId).IsUnique().HasFilter("status = 'Running'").HasDatabaseName("ux_reconciliation_runs_running");
        builder.HasIndex(r => new { r.OrganizationId, r.StartedAt });
    }
}

internal sealed class ReconciliationDifferenceConfiguration : IEntityTypeConfiguration<ReconciliationDifference>
{
    public void Configure(EntityTypeBuilder<ReconciliationDifference> builder)
    {
        builder.ToTable("reconciliation_differences", t => t.HasCheckConstraint("ck_reconciliation_differences_kind", $"kind IN ({ReportingCompanyConfiguration.List(DifferenceKinds.All)})"));
        builder.HasKey(d => new { d.RunId, d.Seq });
        builder.HasOne<ReconciliationRun>().WithMany().HasForeignKey(d => d.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(d => d.Kind).HasMaxLength(20).IsRequired();
        foreach (var amount in new[] { nameof(ReconciliationDifference.ReportingDebit), nameof(ReconciliationDifference.ReportingCredit), nameof(ReconciliationDifference.EngineDebit), nameof(ReconciliationDifference.EngineCredit) })
        {
            builder.Property(amount).HasPrecision(19, 4);
        }

        builder.Property(d => d.Detail).HasMaxLength(ReconciliationDifference.DetailMaxLength);
    }
}
