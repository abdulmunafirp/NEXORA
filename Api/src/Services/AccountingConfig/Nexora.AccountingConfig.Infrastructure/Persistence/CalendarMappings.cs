using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingConfig.Domain.Calendar;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.AccountingConfig.Domain.Organizations;

namespace Nexora.AccountingConfig.Infrastructure.Persistence;

/// <summary>
/// Financial years (Phase2A_Database_Design.md §3.2). The case-insensitive code index and the no-overlap exclusion
/// constraint (btree_gist) are created in the migration (raw SQL).
/// </summary>
internal sealed class FinancialYearConfiguration : IEntityTypeConfiguration<FinancialYear>
{
    public void Configure(EntityTypeBuilder<FinancialYear> builder)
    {
        builder.ToTable("financial_years", t =>
        {
            t.HasCheckConstraint("ck_financial_years_start_first_day", "extract(day FROM start_date) = 1");
            t.HasCheckConstraint("ck_financial_years_dates", "end_date > start_date");
            t.HasCheckConstraint("ck_financial_years_status", "status IN ('Open','Closing','Closed')");
            t.HasCheckConstraint("ck_financial_years_closed", "(status = 'Closed') = (closed_at IS NOT NULL)");
            t.HasCheckConstraint("ck_financial_years_pending", "(status = 'Closing') = (pending_request_id IS NOT NULL) AND (pending_request_id IS NULL) = (pending_request_kind IS NULL)");
        });
        builder.HasKey(y => y.Id);
        builder.Property(y => y.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(y => y.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(y => y.Code).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.Property(y => y.Status).HasMaxLength(30).IsRequired();
        builder.Property(y => y.ClosingJournalNumber).HasMaxLength(50);
        builder.Property(y => y.PendingRequestKind).HasMaxLength(20);
        builder.Property(y => y.CloseRequestedBy).HasMaxLength(100);
        builder.Property(y => y.ClosedBy).HasMaxLength(100);
        builder.Property(y => y.ReopenReason).HasMaxLength(500);
        builder.Property(y => y.RowVersion).IsRowVersion();
        builder.HasIndex(y => new { y.OrganizationId, y.StartDate }).IsUnique();
        builder.HasMany(y => y.Periods).WithOne().HasForeignKey(p => p.YearId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(y => y.Periods).HasField("periods").UsePropertyAccessMode(PropertyAccessMode.Field);
        ChartAuditColumns.Map(builder);
    }
}

internal sealed class FinancialPeriodConfiguration : IEntityTypeConfiguration<FinancialPeriod>
{
    public void Configure(EntityTypeBuilder<FinancialPeriod> builder)
    {
        builder.ToTable("financial_periods", t =>
        {
            t.HasCheckConstraint("ck_financial_periods_number", "number BETWEEN 1 AND 12");
            t.HasCheckConstraint("ck_financial_periods_dates", "end_date >= start_date");
            t.HasCheckConstraint("ck_financial_periods_status", "status IN ('Future','Open','SoftClosed','Closed')");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.Name).HasMaxLength(FinancialPeriod.NameMaxLength).IsRequired();
        builder.Property(p => p.Status).HasMaxLength(30).IsRequired();
        builder.Property(p => p.StatusChangedBy).HasMaxLength(100).IsRequired();
        builder.Property(p => p.RowVersion).IsRowVersion();
        builder.HasIndex(p => new { p.YearId, p.Number }).IsUnique();
        builder.HasIndex(p => new { p.OrganizationId, p.StartDate, p.EndDate });
        builder.HasIndex(p => new { p.OrganizationId, p.Status });
        ChartAuditColumns.Map(builder);
    }
}

/// <summary>Append-only status history (the service never updates or deletes rows).</summary>
internal sealed class FinancialPeriodStatusChangeConfiguration : IEntityTypeConfiguration<FinancialPeriodStatusChange>
{
    public void Configure(EntityTypeBuilder<FinancialPeriodStatusChange> builder)
    {
        builder.ToTable("financial_period_status_history", t =>
            t.HasCheckConstraint("ck_financial_period_status_history_reopen_reason", "to_status <> 'Open' OR from_status <> 'Closed' OR reason IS NOT NULL"));
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.HasOne<FinancialPeriod>().WithMany().HasForeignKey(h => h.PeriodId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(h => h.FromStatus).HasMaxLength(30).IsRequired();
        builder.Property(h => h.ToStatus).HasMaxLength(30).IsRequired();
        builder.Property(h => h.Reason).HasMaxLength(FinancialPeriodStatusChange.ReasonMaxLength);
        builder.Property(h => h.ChangedBy).HasMaxLength(100).IsRequired();
        builder.HasIndex(h => new { h.PeriodId, h.ChangedAt });
    }
}
