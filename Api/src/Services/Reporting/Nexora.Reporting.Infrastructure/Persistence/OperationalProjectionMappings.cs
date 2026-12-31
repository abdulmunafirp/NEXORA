using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Reporting.Domain.Operational;

namespace Nexora.Reporting.Infrastructure.Persistence;

// C12a operational projections (Phase4_Database_Design.md §26.2–§26.5, tax regions §26.9). Amounts numeric(19,4), weights
// numeric(14,3) (OP-R8); the branch column is unit_id. Lines and tenders cascade from their header.

/// <summary>Shared column rules of the operational tables.</summary>
internal static class OperationalColumns
{
    public static void Amounts<T>(EntityTypeBuilder<T> builder, params string[] names)
        where T : class
    {
        foreach (var name in names)
        {
            builder.Property(name).HasPrecision(19, 4);
        }
    }

    public static void Weights<T>(EntityTypeBuilder<T> builder, params string[] names)
        where T : class
    {
        foreach (var name in names)
        {
            builder.Property(name).HasPrecision(14, 3);
        }
    }

    public static void Applied<T>(EntityTypeBuilder<T> builder)
        where T : class =>
        builder.Property<DateTimeOffset>("AppliedAt").HasDefaultValueSql("now()");
}

internal sealed class ProjectedSalesDocumentConfiguration : IEntityTypeConfiguration<ProjectedSalesDocument>
{
    public void Configure(EntityTypeBuilder<ProjectedSalesDocument> builder)
    {
        builder.ToTable("sales_documents", t => t.HasCheckConstraint("ck_sales_documents_type", $"document_type IN ({ReportingCompanyConfiguration.List(SalesDocumentTypes.All)})"));
        builder.HasKey(d => d.DocumentId);
        builder.Property(d => d.DocumentId).ValueGeneratedNever();
        builder.Property(d => d.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(d => d.DocumentType).HasMaxLength(10).IsRequired();
        builder.Property(d => d.DocumentNumber).HasMaxLength(ProjectedSalesDocument.NumberMaxLength).IsRequired();
        builder.Property(d => d.PartyName).HasMaxLength(ProjectedSalesDocument.NameMaxLength).IsRequired();
        builder.Property(d => d.RegistrationType).HasMaxLength(20).IsRequired();
        builder.Property(d => d.StateCode).HasMaxLength(5);
        builder.Property(d => d.OrderNumber).HasMaxLength(ProjectedSalesDocument.NumberMaxLength);
        builder.Property(d => d.OriginalDocumentNumber).HasMaxLength(ProjectedSalesDocument.NumberMaxLength);
        builder.Property(d => d.TenderSummary).HasMaxLength(ProjectedSalesDocument.TenderSummaryMaxLength);
        OperationalColumns.Amounts(builder, nameof(ProjectedSalesDocument.MetalValue), nameof(ProjectedSalesDocument.ValueAddition), nameof(ProjectedSalesDocument.Making),
            nameof(ProjectedSalesDocument.Discount), nameof(ProjectedSalesDocument.Stones), nameof(ProjectedSalesDocument.Hallmarking), nameof(ProjectedSalesDocument.ServiceCharges),
            nameof(ProjectedSalesDocument.Taxable), nameof(ProjectedSalesDocument.Cgst), nameof(ProjectedSalesDocument.Sgst), nameof(ProjectedSalesDocument.Utgst),
            nameof(ProjectedSalesDocument.Igst), nameof(ProjectedSalesDocument.Cess), nameof(ProjectedSalesDocument.RoundOff), nameof(ProjectedSalesDocument.Total));
        OperationalColumns.Weights(builder, nameof(ProjectedSalesDocument.GrossWeight), nameof(ProjectedSalesDocument.NetWeight), nameof(ProjectedSalesDocument.FineWeight));
        OperationalColumns.Applied(builder);
        builder.HasIndex(d => new { d.OrganizationId, d.DocumentDate, d.DocumentNumber }).HasDatabaseName("ix_sales_documents_org_date");
        builder.HasIndex(d => new { d.OrganizationUnitId, d.DocumentDate }).HasDatabaseName("ix_sales_documents_unit_date");
    }
}

internal sealed class ProjectedSalesDocumentLineConfiguration : IEntityTypeConfiguration<ProjectedSalesDocumentLine>
{
    public void Configure(EntityTypeBuilder<ProjectedSalesDocumentLine> builder)
    {
        builder.ToTable("sales_document_lines");
        builder.HasKey(l => new { l.DocumentId, l.LineNo });
        builder.HasOne<ProjectedSalesDocument>().WithMany().HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(l => l.LineKind).HasMaxLength(20).IsRequired();
        builder.Property(l => l.TagNumber).HasMaxLength(40);
        builder.Property(l => l.Description).HasMaxLength(300).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityCode).HasMaxLength(30);
        builder.Property(l => l.HsnCode).HasMaxLength(10);
        builder.Property(l => l.TaxCode).HasMaxLength(30);
        builder.Property(l => l.TaxRatePercent).HasPrecision(7, 4);
        OperationalColumns.Weights(builder, nameof(ProjectedSalesDocumentLine.GrossWeight), nameof(ProjectedSalesDocumentLine.StoneWeight),
            nameof(ProjectedSalesDocumentLine.NetWeight), nameof(ProjectedSalesDocumentLine.FineWeight));
        OperationalColumns.Amounts(builder, nameof(ProjectedSalesDocumentLine.RatePerGram), nameof(ProjectedSalesDocumentLine.MetalValue), nameof(ProjectedSalesDocumentLine.ValueAddition),
            nameof(ProjectedSalesDocumentLine.Making), nameof(ProjectedSalesDocumentLine.Stones), nameof(ProjectedSalesDocumentLine.Hallmarking),
            nameof(ProjectedSalesDocumentLine.ServiceCharge), nameof(ProjectedSalesDocumentLine.Discount), nameof(ProjectedSalesDocumentLine.Taxable),
            nameof(ProjectedSalesDocumentLine.Cgst), nameof(ProjectedSalesDocumentLine.Sgst), nameof(ProjectedSalesDocumentLine.Utgst), nameof(ProjectedSalesDocumentLine.Igst),
            nameof(ProjectedSalesDocumentLine.Cess), nameof(ProjectedSalesDocumentLine.LineValue));
        builder.HasIndex(l => new { l.HsnCode, l.TaxRatePercent }).HasDatabaseName("ix_sales_document_lines_hsn");
    }
}

internal sealed class ProjectedSalesDocumentTenderConfiguration : IEntityTypeConfiguration<ProjectedSalesDocumentTender>
{
    public void Configure(EntityTypeBuilder<ProjectedSalesDocumentTender> builder)
    {
        builder.ToTable("sales_document_tenders");
        builder.HasKey(t => new { t.DocumentId, t.Seq });
        builder.HasOne<ProjectedSalesDocument>().WithMany().HasForeignKey(t => t.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(t => t.Mode).HasMaxLength(20).IsRequired();
        builder.Property(t => t.Amount).HasPrecision(19, 4);
        builder.Property(t => t.BankAccountName).HasMaxLength(200);
        builder.Property(t => t.AdvanceNumber).HasMaxLength(40);
    }
}

internal sealed class ProjectedPurchaseDocumentConfiguration : IEntityTypeConfiguration<ProjectedPurchaseDocument>
{
    public void Configure(EntityTypeBuilder<ProjectedPurchaseDocument> builder)
    {
        builder.ToTable("purchase_documents", t => t.HasCheckConstraint("ck_purchase_documents_type", $"document_type IN ({ReportingCompanyConfiguration.List(PurchaseDocumentTypes.All)})"));
        builder.HasKey(d => d.DocumentId);
        builder.Property(d => d.DocumentId).ValueGeneratedNever();
        builder.Property(d => d.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(d => d.DocumentType).HasMaxLength(10).IsRequired();
        builder.Property(d => d.DocumentNumber).HasMaxLength(40).IsRequired();
        builder.Property(d => d.SupplierBillNo).HasMaxLength(60);
        builder.Property(d => d.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(d => d.RegistrationType).HasMaxLength(20).IsRequired();
        builder.Property(d => d.StateCode).HasMaxLength(5);
        builder.Property(d => d.TaxTreatment).HasMaxLength(20).IsRequired();
        builder.Property(d => d.OriginalDocumentNumber).HasMaxLength(40);
        OperationalColumns.Amounts(builder, nameof(ProjectedPurchaseDocument.Taxable), nameof(ProjectedPurchaseDocument.Tax), nameof(ProjectedPurchaseDocument.Cgst),
            nameof(ProjectedPurchaseDocument.Sgst), nameof(ProjectedPurchaseDocument.Utgst), nameof(ProjectedPurchaseDocument.Igst), nameof(ProjectedPurchaseDocument.Cess),
            nameof(ProjectedPurchaseDocument.RoundOff), nameof(ProjectedPurchaseDocument.Total));
        OperationalColumns.Weights(builder, nameof(ProjectedPurchaseDocument.GrossWeight), nameof(ProjectedPurchaseDocument.NetWeight), nameof(ProjectedPurchaseDocument.FineWeight));
        OperationalColumns.Applied(builder);
        builder.HasIndex(d => new { d.OrganizationId, d.DocumentDate, d.DocumentNumber }).HasDatabaseName("ix_purchase_documents_org_date");
        builder.HasIndex(d => new { d.OrganizationUnitId, d.DocumentDate }).HasDatabaseName("ix_purchase_documents_unit_date");
    }
}

internal sealed class ProjectedPurchaseDocumentLineConfiguration : IEntityTypeConfiguration<ProjectedPurchaseDocumentLine>
{
    public void Configure(EntityTypeBuilder<ProjectedPurchaseDocumentLine> builder)
    {
        builder.ToTable("purchase_document_lines");
        builder.HasKey(l => new { l.DocumentId, l.LineNo });
        builder.HasOne<ProjectedPurchaseDocument>().WithMany().HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(l => l.LineKind).HasMaxLength(20).IsRequired();
        builder.Property(l => l.Description).HasMaxLength(ProjectedPurchaseDocumentLine.DescriptionMaxLength).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.HsnCode).HasMaxLength(10);
        builder.Property(l => l.TaxCode).HasMaxLength(30);
        builder.Property(l => l.TaxRatePercent).HasPrecision(7, 4);
        OperationalColumns.Weights(builder, nameof(ProjectedPurchaseDocumentLine.GrossWeight), nameof(ProjectedPurchaseDocumentLine.StoneWeight),
            nameof(ProjectedPurchaseDocumentLine.NetWeight), nameof(ProjectedPurchaseDocumentLine.FineWeight));
        OperationalColumns.Amounts(builder, nameof(ProjectedPurchaseDocumentLine.Amount), nameof(ProjectedPurchaseDocumentLine.Cgst), nameof(ProjectedPurchaseDocumentLine.Sgst),
            nameof(ProjectedPurchaseDocumentLine.Utgst), nameof(ProjectedPurchaseDocumentLine.Igst), nameof(ProjectedPurchaseDocumentLine.Cess));
        builder.HasIndex(l => new { l.HsnCode, l.TaxRatePercent }).HasDatabaseName("ix_purchase_document_lines_hsn");
    }
}

internal sealed class ProjectedSalesOrderConfiguration : IEntityTypeConfiguration<ProjectedSalesOrder>
{
    public void Configure(EntityTypeBuilder<ProjectedSalesOrder> builder)
    {
        builder.ToTable("sales_orders");
        builder.HasKey(o => o.OrderId);
        builder.Property(o => o.OrderId).ValueGeneratedNever();
        builder.Property(o => o.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(o => o.OrderNumber).HasMaxLength(40).IsRequired();
        builder.Property(o => o.OrderType).HasMaxLength(20).IsRequired();
        builder.Property(o => o.Status).HasMaxLength(20).IsRequired();
        builder.Property(o => o.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(o => o.KarigarName).HasMaxLength(200);
        builder.Property(o => o.JobOrderNumber).HasMaxLength(40);
        builder.Property(o => o.JobOrderStatus).HasMaxLength(20);
        builder.Property(o => o.RateOption).HasMaxLength(20).IsRequired();
        OperationalColumns.Weights(builder, nameof(ProjectedSalesOrder.LockedNetWeight), nameof(ProjectedSalesOrder.InvoicedWeight), nameof(ProjectedSalesOrder.EstNetWeight));
        OperationalColumns.Amounts(builder, nameof(ProjectedSalesOrder.EstTotal), nameof(ProjectedSalesOrder.AdvanceHeld));
        OperationalColumns.Applied(builder);
        builder.HasIndex(o => new { o.OrganizationId, o.Status, o.PromisedDate }).HasDatabaseName("ix_sales_orders_org_status_promised");
    }
}

internal sealed class ProjectedSalesOrderLineConfiguration : IEntityTypeConfiguration<ProjectedSalesOrderLine>
{
    public void Configure(EntityTypeBuilder<ProjectedSalesOrderLine> builder)
    {
        builder.ToTable("sales_order_lines");
        builder.HasKey(l => new { l.OrderId, l.LineNo });
        builder.HasOne<ProjectedSalesOrder>().WithMany().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(l => l.Description).HasMaxLength(300).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityCode).HasMaxLength(30);
        builder.Property(l => l.EstNetWeight).HasPrecision(14, 3);
    }
}

internal sealed class ProjectedSalesOrderRateLockConfiguration : IEntityTypeConfiguration<ProjectedSalesOrderRateLock>
{
    public void Configure(EntityTypeBuilder<ProjectedSalesOrderRateLock> builder)
    {
        builder.ToTable("sales_order_rate_locks");
        builder.HasKey(l => new { l.OrderId, l.PurityCode });
        builder.HasOne<ProjectedSalesOrder>().WithMany().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(l => l.PurityCode).HasMaxLength(30);
        builder.Property(l => l.RatePerGram).HasPrecision(19, 4);
        OperationalColumns.Weights(builder, nameof(ProjectedSalesOrderRateLock.LockedNetWeight), nameof(ProjectedSalesOrderRateLock.InvoicedWeight));
        builder.Property(l => l.TolerancePercent).HasPrecision(7, 4);
    }
}

internal sealed class ReportingTaxRegionConfiguration : IEntityTypeConfiguration<ReportingTaxRegion>
{
    public void Configure(EntityTypeBuilder<ReportingTaxRegion> builder)
    {
        builder.ToTable("tax_regions");
        builder.HasKey(r => new { r.OrganizationId, r.StateCode });
        builder.Property(r => r.StateCode).HasMaxLength(5);
        builder.Property(r => r.Name).HasMaxLength(100).IsRequired();
        OperationalColumns.Applied(builder);
    }
}
