using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Reporting.Domain.Layouts;

namespace Nexora.Reporting.Infrastructure.Persistence;

/// <summary>Statement layouts (FinancialReports.md §1.1.7, task plan §4). Company configuration – not branch-scoped.</summary>
internal sealed class StatementLayoutConfiguration : IEntityTypeConfiguration<StatementLayout>
{
    public void Configure(EntityTypeBuilder<StatementLayout> builder)
    {
        builder.ToTable("statement_layouts", t =>
        {
            t.HasCheckConstraint("ck_statement_layouts_kind", $"statement_kind IN ({ReportingCompanyConfiguration.List(LayoutKinds.All)})");
            t.HasCheckConstraint("ck_statement_layouts_standard", $"standard_code IN ({ReportingCompanyConfiguration.List(LayoutStandards.All)})");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.StatementKind).HasMaxLength(2).IsRequired();
        builder.Property(l => l.StandardCode).HasMaxLength(20).IsRequired();
        builder.Property(l => l.Name).HasMaxLength(StatementLayout.NameMaxLength).IsRequired();
        builder.Property(l => l.Version).HasDefaultValue(1);
        builder.Property(l => l.Active).HasDefaultValue(true);
        builder.Property(l => l.CreatedAt).IsRequired();
        builder.Property(l => l.CreatedBy).HasMaxLength(100);
        builder.Property(l => l.ModifiedBy).HasMaxLength(100);
        builder.Property(l => l.RowVersion).IsRowVersion();
        builder.Ignore(l => l.IsStandard);
        builder.HasOne<StatementLayout>().WithMany().HasForeignKey(l => l.SourceLayoutId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(l => l.Lines).WithOne().HasForeignKey(l => l.LayoutId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(l => l.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);

        // One active company copy per kind; one standard per standard, kind and version.
        builder.HasIndex(l => new { l.OrganizationId, l.StatementKind }).IsUnique()
            .HasFilter("organization_id IS NOT NULL AND active").HasDatabaseName("ux_statement_layouts_company_kind");
        builder.HasIndex(l => new { l.StandardCode, l.StatementKind, l.Version }).IsUnique()
            .HasFilter("organization_id IS NULL").HasDatabaseName("ux_statement_layouts_standard");
    }
}

internal sealed class StatementLayoutLineConfiguration : IEntityTypeConfiguration<StatementLayoutLine>
{
    public void Configure(EntityTypeBuilder<StatementLayoutLine> builder)
    {
        builder.ToTable("statement_layout_lines", t =>
        {
            t.HasCheckConstraint("ck_statement_layout_lines_kind", $"line_kind IN ({ReportingCompanyConfiguration.List(LineKinds.All)})");
            t.HasCheckConstraint("ck_statement_layout_lines_sign", $"sign IN ({ReportingCompanyConfiguration.List(LineSigns.All)})");
            t.HasCheckConstraint("ck_statement_layout_lines_not_own_parent", "parent_line_id IS NULL OR parent_line_id <> id");
            t.HasCheckConstraint("ck_statement_layout_lines_cash_flow_section", $"cash_flow_section IS NULL OR cash_flow_section IN ({ReportingCompanyConfiguration.List(CashFlowSections.All)})");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Code).HasMaxLength(StatementLayoutLine.CodeMaxLength).IsRequired();
        builder.Property(l => l.LineKind).HasMaxLength(20).IsRequired();
        builder.Property(l => l.Label).HasMaxLength(StatementLayoutLine.LabelMaxLength).IsRequired();
        builder.Property(l => l.ClassificationCodes).HasColumnType("varchar(50)[]");
        builder.Property(l => l.CashFlowCategories).HasColumnType("varchar(20)[]");
        builder.Property(l => l.Sign).HasMaxLength(10).HasDefaultValue(LineSigns.AsIs).IsRequired();
        builder.Property(l => l.Formula).HasMaxLength(StatementLayoutLine.FormulaMaxLength);
        builder.Property(l => l.CashFlowSection).HasMaxLength(20);
        builder.Property(l => l.ShowWhenZero).HasDefaultValue(true);
        builder.HasIndex(l => new { l.LayoutId, l.Code }).IsUnique().HasDatabaseName("ux_statement_layout_lines_layout_code");

        // Parent integrity in the database: the parent is a line of the SAME layout (composite key; a root line has no parent).
        builder.HasAlternateKey(l => new { l.LayoutId, l.Id }).HasName("ux_statement_layout_lines_layout_id_id");
        builder.HasOne<StatementLayoutLine>().WithMany().HasForeignKey(l => new { l.LayoutId, l.ParentLineId })
            .HasPrincipalKey(l => new { l.LayoutId, l.Id }).HasConstraintName("fk_statement_layout_lines_parent").OnDelete(DeleteBehavior.Cascade);
    }
}
