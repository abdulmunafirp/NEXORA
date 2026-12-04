using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.AccountingConfig.Domain.Organizations;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.AccountingConfig.Infrastructure.Persistence;

/// <summary>Seeded account types (Phase2A_Database_Design.md §3.2). Read-only.</summary>
internal sealed class AccountTypeConfiguration : IEntityTypeConfiguration<AccountType>
{
    public void Configure(EntityTypeBuilder<AccountType> builder)
    {
        builder.ToTable("account_types", t =>
        {
            t.HasCheckConstraint("ck_account_types_normal_balance", "normal_balance IN ('Debit','Credit')");
            t.HasCheckConstraint("ck_account_types_statement", "statement IN ('BS','PL')");
        });
        builder.HasKey(t => t.Code);
        builder.Property(t => t.Code).HasMaxLength(20);
        builder.Property(t => t.Name).HasMaxLength(100).IsRequired();
        builder.Property(t => t.NormalBalance).HasMaxLength(10).IsRequired();
        builder.Property(t => t.Statement).HasMaxLength(2).IsRequired();
        builder.HasData(ChartSeed.AccountTypes);
    }
}

internal sealed class StatementClassificationConfiguration : IEntityTypeConfiguration<StatementClassification>
{
    public void Configure(EntityTypeBuilder<StatementClassification> builder)
    {
        builder.ToTable("statement_classifications");
        builder.HasKey(c => c.Code);
        builder.Property(c => c.Code).HasMaxLength(50);
        builder.Property(c => c.Name).HasMaxLength(100).IsRequired();
        builder.Property(c => c.AccountTypeCode).HasMaxLength(20).IsRequired();
        builder.HasOne<AccountType>().WithMany().HasForeignKey(c => c.AccountTypeCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasData(ChartSeed.Classifications);
    }
}

/// <summary>Account groups. The case-insensitive code index <c>ux_account_groups_code_ci</c> is created in the migration (raw SQL).</summary>
internal sealed class AccountGroupConfiguration : IEntityTypeConfiguration<AccountGroup>
{
    public void Configure(EntityTypeBuilder<AccountGroup> builder)
    {
        builder.ToTable("account_groups", t => t.HasCheckConstraint("ck_account_groups_depth", "depth >= 1 AND ((parent_id IS NULL) = (depth = 1))"));
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(g => g.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountGroup>().WithMany().HasForeignKey(g => g.ParentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountType>().WithMany().HasForeignKey(g => g.AccountTypeCode).OnDelete(DeleteBehavior.Restrict);
        builder.Property(g => g.AccountTypeCode).HasMaxLength(20).IsRequired();
        builder.Property(g => g.Code).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.Property(g => g.Name).HasMaxLength(AccountGroup.NameMaxLength).IsRequired();
        builder.Property(g => g.Path).HasMaxLength(AccountGroup.PathMaxLength).IsRequired();
        builder.Property(g => g.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(g => g.RowVersion).IsRowVersion();
        builder.HasIndex(g => new { g.OrganizationId, g.ParentId });
        builder.HasIndex(g => g.Path).HasOperators("varchar_pattern_ops");
        ChartAuditColumns.Map(builder);
    }
}

/// <summary>Ledger accounts. The case-insensitive code index <c>ux_ledger_accounts_code_ci</c> is created in the migration (raw SQL).</summary>
internal sealed class LedgerAccountConfiguration : IEntityTypeConfiguration<LedgerAccount>
{
    public void Configure(EntityTypeBuilder<LedgerAccount> builder)
    {
        builder.ToTable("ledger_accounts", t =>
        {
            t.HasCheckConstraint("ck_ledger_accounts_normal_balance", "normal_balance IN ('Debit','Credit')");
            t.HasCheckConstraint("ck_ledger_accounts_cash_flow_category", "cash_flow_category IN ('Operating','Investing','Financing','Cash','None')");
            t.HasCheckConstraint("ck_ledger_accounts_control_kind", "control_kind IS NULL OR control_kind IN ('Cash','Bank','Receivable','Payable')");
            t.HasCheckConstraint("ck_ledger_accounts_cash_control", "control_kind IS NULL OR control_kind NOT IN ('Cash','Bank') OR cash_flow_category = 'Cash'");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountGroup>().WithMany().HasForeignKey(a => a.GroupId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AccountType>().WithMany().HasForeignKey(a => a.AccountTypeCode).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StatementClassification>().WithMany().HasForeignKey(a => a.StatementClassificationCode).OnDelete(DeleteBehavior.Restrict);
        builder.Property(a => a.AccountTypeCode).HasMaxLength(20).IsRequired();
        builder.Property(a => a.Code).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.Property(a => a.Name).HasMaxLength(LedgerAccount.NameMaxLength).IsRequired();
        builder.Property(a => a.Description).HasMaxLength(LedgerAccount.DescriptionMaxLength);
        builder.Property(a => a.NormalBalance).HasMaxLength(10).IsRequired();
        builder.Property(a => a.StatementClassificationCode).HasMaxLength(50).IsRequired();
        builder.Property(a => a.CashFlowCategory).HasMaxLength(20).IsRequired();
        builder.Property(a => a.ControlKind).HasMaxLength(20);
        builder.Property(a => a.CurrencyCode).HasColumnType("char(3)").IsRequired();
        builder.Property(a => a.IsPostingAllowed).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.RowVersion).IsRowVersion();
        builder.Property(a => a.IsOpeningDifference).HasDefaultValue(false);
        builder.Property(a => a.IsRetainedEarnings).HasDefaultValue(false);
        builder.HasIndex(a => new { a.OrganizationId, a.GroupId });
        builder.HasIndex(a => new { a.OrganizationId, a.Active });
        builder.HasIndex(a => a.OrganizationId, "ux_ledger_accounts_opening_difference").IsUnique().HasFilter("is_opening_difference").HasDatabaseName("ux_ledger_accounts_opening_difference");
        builder.HasIndex(a => a.OrganizationId, "ux_ledger_accounts_retained_earnings").IsUnique().HasFilter("is_retained_earnings").HasDatabaseName("ux_ledger_accounts_retained_earnings");
        ChartAuditColumns.Map(builder);
    }
}

/// <summary>Templates loaded from JSON files. Indexes on <c>lower(code)</c> are created in the migration (raw SQL).</summary>
internal sealed class ChartTemplateConfiguration : IEntityTypeConfiguration<ChartTemplate>
{
    public void Configure(EntityTypeBuilder<ChartTemplate> builder)
    {
        builder.ToTable("coa_templates");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Code).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.Property(t => t.Name).HasMaxLength(200).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(1000);
        builder.Property(t => t.AccountingStandard).HasMaxLength(20).IsRequired().HasDefaultValue(AccountingStandards.Ifrs).HasSentinel(string.Empty);
        builder.Property(t => t.Active).HasDefaultValue(true).HasSentinel(true);
        builder.HasMany(t => t.Lines).WithOne().HasForeignKey(l => l.TemplateId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(t => t.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ChartTemplateLineConfiguration : IEntityTypeConfiguration<ChartTemplateLine>
{
    public void Configure(EntityTypeBuilder<ChartTemplateLine> builder)
    {
        builder.ToTable("coa_template_lines");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Kind).HasMaxLength(10).IsRequired();
        builder.Property(l => l.ParentCode).HasMaxLength(ChartCodes.MaxLength);
        builder.Property(l => l.AccountTypeCode).HasMaxLength(20);
        builder.Property(l => l.Code).HasMaxLength(ChartCodes.MaxLength).IsRequired();
        builder.Property(l => l.Name).HasMaxLength(200).IsRequired();
        builder.Property(l => l.StatementClassificationCode).HasMaxLength(50);
        builder.Property(l => l.CashFlowCategory).HasMaxLength(20);
        builder.Property(l => l.ControlKind).HasMaxLength(20);
        builder.Property(l => l.IsPostingAllowed).HasDefaultValue(true).HasSentinel(true);
        builder.HasIndex(l => new { l.TemplateId, l.LineNo });
    }
}

/// <summary>The accounting standard of each company's chart (one row per company; next_step.md 2026-11-24).</summary>
internal sealed class CompanyChartProfileConfiguration : IEntityTypeConfiguration<CompanyChartProfile>
{
    public void Configure(EntityTypeBuilder<CompanyChartProfile> builder)
    {
        builder.ToTable("company_chart_profiles", t =>
        {
            t.HasCheckConstraint("ck_company_chart_profiles_standard", "accounting_standard IN ('IFRS','IND_AS')");
            t.HasCheckConstraint("ck_company_chart_profiles_source", "source IN ('Template','Manual','Declared')");
            t.HasCheckConstraint("ck_company_chart_profiles_template", "(source = 'Template') = (template_code IS NOT NULL)");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasIndex(p => p.OrganizationId).IsUnique();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.AccountingStandard).HasMaxLength(20).IsRequired();
        builder.Property(p => p.Source).HasMaxLength(20).IsRequired();
        builder.Property(p => p.TemplateCode).HasMaxLength(ChartCodes.MaxLength);
        builder.Property(p => p.RowVersion).IsRowVersion();
        ChartAuditColumns.Map(builder);
    }
}

/// <summary>The standard audit columns (Phase1_Overview §4.1).</summary>
internal static class ChartAuditColumns
{
    public static void Map<T>(EntityTypeBuilder<T> builder)
        where T : class, IAuditableEntity
    {
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.CreatedBy).HasMaxLength(100);
        builder.Property(e => e.ModifiedBy).HasMaxLength(100);
    }
}
