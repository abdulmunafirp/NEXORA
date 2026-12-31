using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Reporting.Domain.Companies;
using Nexora.Reporting.Domain.Reference;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>Companies known to the store (Phase3_Database_Design.md §2.1).</summary>
internal sealed class ReportingCompanyConfiguration : IEntityTypeConfiguration<ReportingCompany>
{
    public void Configure(EntityTypeBuilder<ReportingCompany> builder)
    {
        builder.ToTable("reporting_companies", t =>
        {
            t.HasCheckConstraint("ck_reporting_companies_status", $"status IN ({List(CompanyStatuses.All)})");
            t.HasCheckConstraint("ck_reporting_companies_reconciliation_status", $"reconciliation_status IN ({List(ReconciliationStatuses.All)})");
            t.HasCheckConstraint("ck_reporting_companies_operational_status", $"operational_status IN ({List(CompanyStatuses.All)})");
        });
        builder.HasKey(c => c.OrganizationId);
        builder.Property(c => c.OrganizationId).ValueGeneratedNever();
        builder.Property(c => c.Status).HasMaxLength(20).IsRequired();
        builder.Property(c => c.ReconciliationStatus).HasMaxLength(20).IsRequired();
        builder.Property(c => c.FaultMessage).HasMaxLength(ReportingCompany.FaultMessageMaxLength);
        builder.Property(c => c.LedgerLineCount).HasDefaultValue(0L);
        builder.Property(c => c.EngineLineCount);
        // C12a (Phase4_Database_Design.md §26.1).
        builder.Property(c => c.OperationalStatus).HasMaxLength(20).IsRequired().HasDefaultValue(CompanyStatuses.NotLoaded).HasSentinel(CompanyStatuses.NotLoaded);
        builder.Property(c => c.OperationalResyncRequested).HasMaxLength(ReportingCompany.OperationalResyncMaxLength);
        // No optimistic row version (C2 D7): the ledger counters are changed by atomic SQL on every posting; status changes
        // happen under the sync worker's row lock and EF updates only changed columns.
    }

    internal static string List(IEnumerable<string> values) => string.Join(",", values.Select(v => $"'{v}'"));
}

internal sealed class ReportingOrganizationConfiguration : IEntityTypeConfiguration<ReportingOrganization>
{
    public void Configure(EntityTypeBuilder<ReportingOrganization> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.TypeCode).HasMaxLength(50).IsRequired();
        builder.Property(o => o.Code).HasMaxLength(ReportingOrganization.CodeMaxLength).IsRequired();
        builder.Property(o => o.Name).HasMaxLength(ReportingOrganization.NameMaxLength).IsRequired();
        builder.Property(o => o.BaseCurrencyCode).HasColumnType("char(3)");
        builder.Property(o => o.Path).HasMaxLength(ReportingOrganization.PathMaxLength);
        builder.Property(o => o.Active).HasDefaultValue(true).HasSentinel(true);
        builder.HasIndex(o => o.Path).HasOperators("varchar_pattern_ops");
    }
}

internal sealed class StatementClassificationConfiguration : IEntityTypeConfiguration<StatementClassification>
{
    public void Configure(EntityTypeBuilder<StatementClassification> builder)
    {
        builder.ToTable("statement_classifications", t => t.HasCheckConstraint("ck_statement_classifications_statement", "statement IN ('BS','PL')"));
        builder.HasKey(c => c.Code);
        builder.Property(c => c.Code).HasMaxLength(50);
        builder.Property(c => c.Name).HasMaxLength(200).IsRequired();
        builder.Property(c => c.AccountTypeCode).HasMaxLength(20).IsRequired();
        builder.Property(c => c.Statement).HasMaxLength(2).IsRequired();

        // Same codes as Accounting Configuration (ChartOfAccounts.md §1.2); the chart sync keeps names and order current.
        builder.HasData(
            new StatementClassification("CURRENT_ASSET", "Current assets", "ASSET", 1),
            new StatementClassification("NON_CURRENT_ASSET", "Non-current assets", "ASSET", 2),
            new StatementClassification("CURRENT_LIABILITY", "Current liabilities", "LIABILITY", 3),
            new StatementClassification("NON_CURRENT_LIABILITY", "Non-current liabilities", "LIABILITY", 4),
            new StatementClassification("EQUITY", "Equity", "EQUITY", 5),
            new StatementClassification("REVENUE", "Revenue", "INCOME", 6),
            new StatementClassification("OTHER_INCOME", "Other income", "INCOME", 7),
            new StatementClassification("COST_OF_SALES", "Cost of sales", "EXPENSE", 8),
            new StatementClassification("OPERATING_EXPENSE", "Operating expenses", "EXPENSE", 9),
            new StatementClassification("FINANCE_COST", "Finance costs", "EXPENSE", 10),
            new StatementClassification("TAX_EXPENSE", "Income tax expense", "EXPENSE", 11));
    }
}

internal sealed class ReportingAccountGroupConfiguration : IEntityTypeConfiguration<ReportingAccountGroup>
{
    public void Configure(EntityTypeBuilder<ReportingAccountGroup> builder)
    {
        builder.ToTable("account_groups");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).ValueGeneratedNever();
        builder.Property(g => g.Code).HasMaxLength(50).IsRequired();
        builder.Property(g => g.Name).HasMaxLength(200).IsRequired();
        builder.Property(g => g.AccountTypeCode).HasMaxLength(20).IsRequired();
        builder.Property(g => g.Path).HasMaxLength(2000).IsRequired();
        builder.Property(g => g.Active).HasDefaultValue(true).HasSentinel(true);
        builder.HasIndex(g => g.OrganizationId);
    }
}

internal sealed class ReportingAccountConfiguration : IEntityTypeConfiguration<ReportingAccount>
{
    public void Configure(EntityTypeBuilder<ReportingAccount> builder)
    {
        builder.ToTable("accounts", t => t.HasCheckConstraint("ck_accounts_cash_flow_category", "cash_flow_category IN ('Operating','Investing','Financing','Cash','None')"));
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Code).HasMaxLength(50).IsRequired();
        builder.Property(a => a.Name).HasMaxLength(200).IsRequired();
        builder.Property(a => a.AccountTypeCode).HasMaxLength(20).IsRequired();
        builder.Property(a => a.NormalBalance).HasMaxLength(10).IsRequired();
        builder.Property(a => a.StatementClassificationCode).HasMaxLength(50).IsRequired();
        builder.Property(a => a.CashFlowCategory).HasMaxLength(20).IsRequired();
        builder.Property(a => a.ControlKind).HasMaxLength(20);
        builder.Property(a => a.Active).HasDefaultValue(true).HasSentinel(true);
        builder.HasOne<StatementClassification>().WithMany().HasForeignKey(a => a.StatementClassificationCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.OrganizationId);
        builder.HasIndex(a => new { a.OrganizationId, a.StatementClassificationCode });
    }
}

internal sealed class ReportingYearConfiguration : IEntityTypeConfiguration<ReportingYear>
{
    public void Configure(EntityTypeBuilder<ReportingYear> builder)
    {
        builder.ToTable("financial_years");
        builder.HasKey(y => y.Id);
        builder.Property(y => y.Id).ValueGeneratedNever();
        builder.Property(y => y.Code).HasMaxLength(20).IsRequired();
        builder.Property(y => y.Status).HasMaxLength(20).IsRequired();
        builder.HasIndex(y => new { y.OrganizationId, y.StartDate });
    }
}

internal sealed class ReportingPeriodConfiguration : IEntityTypeConfiguration<ReportingPeriod>
{
    public void Configure(EntityTypeBuilder<ReportingPeriod> builder)
    {
        builder.ToTable("financial_periods");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Name).HasMaxLength(50).IsRequired();
        builder.Property(p => p.Status).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => new { p.OrganizationId, p.EndDate });
        builder.HasIndex(p => new { p.YearId, p.Number });
    }
}

internal sealed class ReportingPartyConfiguration : IEntityTypeConfiguration<ReportingParty>
{
    public void Configure(EntityTypeBuilder<ReportingParty> builder)
    {
        builder.ToTable("parties");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.PartyType).HasMaxLength(20).IsRequired();
        builder.Property(p => p.Code).HasMaxLength(50).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(200).IsRequired();
        builder.Property(p => p.Category).HasMaxLength(100);
        builder.Property(p => p.Active).HasDefaultValue(true).HasSentinel(true);
        builder.HasIndex(p => p.OrganizationId);
    }
}
