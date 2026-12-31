using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Returns;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>Sales returns / credit notes (§22.5, C10b); the guard trigger lives in the migration.</summary>
internal sealed class SalesReturnConfiguration : IEntityTypeConfiguration<SalesReturn>
{
    private const string Money = "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0"
        + " AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND utgst >= 0 AND igst >= 0 AND cess >= 0 AND total >= 0 AND refunded >= 0 AND credit >= 0 AND invoice_open >= 0";

    public void Configure(EntityTypeBuilder<SalesReturn> builder)
    {
        builder.ToTable("sales_returns", t =>
        {
            t.HasCheckConstraint("ck_sales_returns_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
            t.HasCheckConstraint("ck_sales_returns_amounts", Money);
            t.HasCheckConstraint("ck_sales_returns_total", "total = taxable + cgst + sgst + utgst + igst + cess + round_off AND refunded + credit = total");
            t.HasCheckConstraint("ck_sales_returns_credit", "NOT is_walk_in OR credit = 0");
            t.HasCheckConstraint("ck_sales_returns_number", "status <> 'Posted' OR number IS NOT NULL");
            t.HasCheckConstraint("ck_sales_returns_stock_status", "stock_status IN ('None','Pending','Returned','Failed')");
            t.HasCheckConstraint("ck_sales_returns_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(r => r.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesInvoice>().WithMany().HasForeignKey(r => r.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.InvoiceNumber).HasMaxLength(40).IsRequired();
        builder.Property(r => r.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(r => r.CustomerCode).HasMaxLength(30).IsRequired();
        builder.Property(r => r.WalkInName).HasMaxLength(SalesInvoice.NameMaxLength);
        builder.Property(r => r.WalkInMobile).HasMaxLength(SalesInvoice.MobileMaxLength);
        builder.Property(r => r.CustomerGstin).HasMaxLength(15);
        builder.Property(r => r.CustomerStateCode).HasMaxLength(2);
        builder.Property(r => r.Number).HasMaxLength(40);
        builder.Property(r => r.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(20).IsRequired().HasDefaultValue(SalesReturnStatuses.Draft).HasSentinel(SalesReturnStatuses.Draft);
        builder.Property(r => r.Reason).HasMaxLength(SalesReturn.ReasonMaxLength).IsRequired();
        foreach (var amount in new[]
                 {
                     nameof(SalesReturn.MetalValue), nameof(SalesReturn.ValueAddition), nameof(SalesReturn.Making), nameof(SalesReturn.Discount), nameof(SalesReturn.Stones),
                     nameof(SalesReturn.Hallmarking), nameof(SalesReturn.Taxable), nameof(SalesReturn.Cgst), nameof(SalesReturn.Sgst), nameof(SalesReturn.Utgst),
                     nameof(SalesReturn.Igst), nameof(SalesReturn.Cess), nameof(SalesReturn.RoundOff), nameof(SalesReturn.Total), nameof(SalesReturn.Refunded),
                     nameof(SalesReturn.Credit), nameof(SalesReturn.InvoiceOpen),
                 })
        {
            builder.Property<decimal>(amount).HasPrecision(19, 4).HasDefaultValue(0m);
        }

        builder.Property(r => r.RejectionReason).HasMaxLength(SalesReturn.ReasonMaxLength);
        builder.Property(r => r.SubmittedBy).HasMaxLength(100);
        builder.Property(r => r.PostedBy).HasMaxLength(100);
        builder.Property(r => r.CancelledBy).HasMaxLength(100);
        builder.Property(r => r.StockStatus).HasMaxLength(10).IsRequired().HasDefaultValue(SalesReturnStockStatuses.None).HasSentinel(SalesReturnStockStatuses.None);
        builder.Property(r => r.StockDocumentNumber).HasMaxLength(40);
        builder.Property(r => r.StockMessage).HasMaxLength(SalesReturn.MessageMaxLength);
        builder.Property(r => r.AccountingStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesAccountingStatuses.NotRequired).HasSentinel(SalesAccountingStatuses.NotRequired);
        builder.Property(r => r.JournalNumber).HasMaxLength(40);
        builder.Property(r => r.AccountingMessage).HasMaxLength(SalesReturn.MessageMaxLength);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Property(r => r.ModifiedBy).HasMaxLength(100);
        builder.Property(r => r.RowVersion).IsRowVersion();

        // Draft lines and tenders are rewritten on every save (DELETE granted; the guards refuse it once posted).
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.ReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(r => r.Tenders).WithOne().HasForeignKey(t => t.ReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Tenders).HasField("tenders").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(r => r.OrganizationUnitId).HasDatabaseName("ix_sales_returns_unit_id");
        builder.HasIndex(r => new { r.OrganizationId, r.ReturnDate }).IsDescending(false, true).HasDatabaseName("ix_sales_returns_org_date");
        builder.HasIndex(r => r.InvoiceId).HasDatabaseName("ix_sales_returns_invoice");
        builder.HasIndex(r => new { r.OrganizationId, r.CustomerId }).HasDatabaseName("ix_sales_returns_customer");
        builder.HasIndex(r => new { r.OrganizationId, r.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_sales_returns_number");
        builder.HasIndex(r => r.ApprovalSubmissionId).HasDatabaseName("ix_sales_returns_approval_submission_id");
    }
}

/// <summary>
/// Returned lines (§22.6, C10b): an invoice line is held by one active return at a time (<c>ux_sales_return_lines_invoice_line</c>, active while
/// the return is Draft / Submitted / Posted).
/// </summary>
internal sealed class SalesReturnLineConfiguration : IEntityTypeConfiguration<SalesReturnLine>
{
    public void Configure(EntityTypeBuilder<SalesReturnLine> builder)
    {
        builder.ToTable("sales_return_lines", t =>
        {
            t.HasCheckConstraint("ck_sales_return_lines_no", "line_no > 0 AND invoice_line_no > 0");
            t.HasCheckConstraint("ck_sales_return_lines_weights", "gross_weight >= 0 AND stone_weight >= 0 AND net_weight >= 0 AND fine_weight >= 0");
            t.HasCheckConstraint("ck_sales_return_lines_amounts",
                "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0 AND taxable >= 0 AND tax >= 0"
                + " AND (cost IS NULL OR cost >= 0)");
            t.HasCheckConstraint("ck_sales_return_lines_posted", "NOT is_posted OR is_active");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.HasOne<SalesInvoiceLine>().WithMany().HasForeignKey(l => l.InvoiceLineId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.TagNo).HasMaxLength(40).IsRequired();
        builder.Property(l => l.Huid).HasMaxLength(6);
        builder.Property(l => l.Description).HasMaxLength(SalesOrder.DescriptionMaxLength).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityCode).HasMaxLength(20);
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        foreach (var weight in new[] { nameof(SalesReturnLine.GrossWeight), nameof(SalesReturnLine.StoneWeight), nameof(SalesReturnLine.NetWeight), nameof(SalesReturnLine.FineWeight) })
        {
            builder.Property<decimal>(weight).HasPrecision(12, 3).HasDefaultValue(0m);
        }

        foreach (var amount in new[]
                 {
                     nameof(SalesReturnLine.MetalValue), nameof(SalesReturnLine.ValueAddition), nameof(SalesReturnLine.Making), nameof(SalesReturnLine.Discount),
                     nameof(SalesReturnLine.Stones), nameof(SalesReturnLine.Hallmarking), nameof(SalesReturnLine.Taxable), nameof(SalesReturnLine.Tax),
                 })
        {
            builder.Property<decimal>(amount).HasPrecision(19, 4).HasDefaultValue(0m);
        }

        builder.Property(l => l.HsnCode).HasMaxLength(10);
        builder.Property(l => l.Cost).HasPrecision(19, 4);
        builder.Property(l => l.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(l => l.IsPosted).HasDefaultValue(false);
        builder.HasIndex(l => l.ReturnId).HasDatabaseName("ix_sales_return_lines_return");
        builder.HasIndex(l => l.InvoiceLineId).IsUnique().HasFilter("is_active").HasDatabaseName("ux_sales_return_lines_invoice_line");
    }
}

/// <summary>Refunds and credit of a credit note (§22.6, C10b): money modes with their account, <c>Credit</c> without.</summary>
internal sealed class SalesReturnTenderConfiguration : IEntityTypeConfiguration<SalesReturnTender>
{
    public void Configure(EntityTypeBuilder<SalesReturnTender> builder)
    {
        builder.ToTable("sales_return_tenders", t =>
        {
            t.HasCheckConstraint("ck_sales_return_tenders_no", "line_no > 0");
            t.HasCheckConstraint("ck_sales_return_tenders_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Credit')");
            t.HasCheckConstraint("ck_sales_return_tenders_amount", "amount > 0");
            t.HasCheckConstraint("ck_sales_return_tenders_account",
                "(mode = 'Credit') = (bank_account_id IS NULL)"
                + " AND (bank_account_id IS NULL OR (bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))))");
        });
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Mode).HasMaxLength(15).IsRequired();
        builder.Property(t => t.Amount).HasPrecision(19, 4);
        builder.Property(t => t.BankAccountName).HasMaxLength(200);
        builder.Property(t => t.BankAccountKind).HasMaxLength(10);
        builder.Property(t => t.Reference).HasMaxLength(SalesReturnTender.ReferenceMaxLength);
        builder.Property(t => t.IsPosted).HasDefaultValue(false);
        builder.HasIndex(t => t.ReturnId).HasDatabaseName("ix_sales_return_tenders_return");
    }
}
