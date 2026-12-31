using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Receipts;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>Columns shared by <c>customer_receipts</c> and <c>customer_refunds</c> (§22.2, §22.4); the guard triggers live in the migration.</summary>
internal static class CustomerMoneyMapping
{
    public static void Header<T>(EntityTypeBuilder<T> builder, string prefix)
        where T : CustomerMoneyDocument
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(d => d.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(d => d.CustomerCode).HasMaxLength(30).IsRequired();
        builder.Property(d => d.Number).HasMaxLength(40);
        builder.Property(d => d.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(d => d.Status).HasMaxLength(20).IsRequired().HasDefaultValue(CustomerMoneyStatuses.Draft).HasSentinel(CustomerMoneyStatuses.Draft);
        builder.Property(d => d.Mode).HasMaxLength(15).IsRequired();
        builder.Property(d => d.BankAccountName).HasMaxLength(200).IsRequired();
        builder.Property(d => d.BankAccountKind).HasMaxLength(10).IsRequired();
        builder.Property(d => d.Reference).HasMaxLength(CustomerMoneyDocument.ReferenceMaxLength);
        builder.Property(d => d.ChequeNumber).HasMaxLength(CustomerMoneyDocument.ChequeMaxLength);
        builder.Property(d => d.Amount).HasPrecision(19, 4);
        builder.Property(d => d.RejectionReason).HasMaxLength(CustomerMoneyDocument.ReasonMaxLength);
        builder.Property(d => d.SubmittedBy).HasMaxLength(100);
        builder.Property(d => d.PostedBy).HasMaxLength(100);
        builder.Property(d => d.CancelledBy).HasMaxLength(100);
        builder.Property(d => d.AccountingStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesAccountingStatuses.NotRequired).HasSentinel(SalesAccountingStatuses.NotRequired);
        builder.Property(d => d.JournalNumber).HasMaxLength(40);
        builder.Property(d => d.AccountingMessage).HasMaxLength(CustomerMoneyDocument.MessageMaxLength);
        builder.Property(d => d.CreatedAt).IsRequired();
        builder.Property(d => d.CreatedBy).HasMaxLength(100);
        builder.Property(d => d.ModifiedBy).HasMaxLength(100);
        builder.Property(d => d.RowVersion).IsRowVersion();
        builder.HasIndex(d => d.OrganizationUnitId).HasDatabaseName($"ix_{prefix}_unit_id");
        builder.HasIndex(d => new { d.OrganizationId, d.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName($"ux_{prefix}_number");
        builder.HasIndex(d => d.ApprovalSubmissionId).HasDatabaseName($"ix_{prefix}_approval_submission_id");
    }

    public static void Checks(TableBuilder table, string prefix)
    {
        table.HasCheckConstraint($"ck_{prefix}_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
        table.HasCheckConstraint($"ck_{prefix}_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque')");
        table.HasCheckConstraint($"ck_{prefix}_account", "(mode = 'Cash') = (bank_account_kind = 'Cash')");
        table.HasCheckConstraint($"ck_{prefix}_cheque", "mode <> 'Cheque' OR cheque_number IS NOT NULL");
        table.HasCheckConstraint($"ck_{prefix}_amount", "amount > 0");
        table.HasCheckConstraint($"ck_{prefix}_number", "status <> 'Posted' OR number IS NOT NULL");
        table.HasCheckConstraint($"ck_{prefix}_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
    }
}

/// <summary>Customer receipts (§22.2, C10a).</summary>
internal sealed class CustomerReceiptConfiguration : IEntityTypeConfiguration<CustomerReceipt>
{
    public void Configure(EntityTypeBuilder<CustomerReceipt> builder)
    {
        builder.ToTable("customer_receipts", t =>
        {
            CustomerMoneyMapping.Checks(t, "customer_receipts");
            t.HasCheckConstraint("ck_customer_receipts_split", "allocated >= 0 AND discount >= 0 AND on_account >= 0 AND on_account = amount - allocated");
        });
        CustomerMoneyMapping.Header(builder, "customer_receipts");
        builder.Property(r => r.DocumentDate).HasColumnName("receipt_date");
        builder.Property(r => r.Note).HasColumnName("notes").HasMaxLength(CustomerMoneyDocument.NoteMaxLength);
        builder.Property(r => r.Allocated).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(r => r.Discount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(r => r.OnAccount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.HasIndex(r => new { r.OrganizationId, r.DocumentDate }).IsDescending(false, true).HasDatabaseName("ix_customer_receipts_org_date");
        builder.HasIndex(r => new { r.OrganizationId, r.CustomerId, r.DocumentDate }).HasDatabaseName("ix_customer_receipts_customer");

        // Draft allocations are rewritten on every save (DELETE granted; the guard refuses it once posted).
        builder.HasMany(r => r.Allocations).WithOne().HasForeignKey(a => a.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Allocations).HasField("allocations").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>Allocations of customer receipts (§22.3, C10a).</summary>
internal sealed class CustomerReceiptAllocationConfiguration : IEntityTypeConfiguration<CustomerReceiptAllocation>
{
    public void Configure(EntityTypeBuilder<CustomerReceiptAllocation> builder)
    {
        builder.ToTable("customer_receipt_allocations", t =>
        {
            t.HasCheckConstraint("ck_customer_receipt_allocations_no", "line_no > 0");
            t.HasCheckConstraint("ck_customer_receipt_allocations_amounts", "amount >= 0 AND discount >= 0 AND amount + discount > 0 AND amount + discount <= open_amount");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.DocumentRef).HasMaxLength(40).IsRequired();
        builder.Property(a => a.OpenAmount).HasPrecision(19, 4);
        builder.Property(a => a.Amount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(a => a.Discount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(a => a.IsPosted).HasDefaultValue(false);
        builder.Ignore(a => a.Settled);
        builder.HasIndex(a => new { a.ReceiptId, a.OpenItemId }).IsUnique().HasDatabaseName("ux_customer_receipt_allocations_item");
    }
}

/// <summary>Customer refunds (§22.4, C10a): the note is the refund's reason.</summary>
internal sealed class CustomerRefundConfiguration : IEntityTypeConfiguration<CustomerRefund>
{
    public void Configure(EntityTypeBuilder<CustomerRefund> builder)
    {
        builder.ToTable("customer_refunds", t => CustomerMoneyMapping.Checks(t, "customer_refunds"));
        CustomerMoneyMapping.Header(builder, "customer_refunds");
        builder.Property(r => r.DocumentDate).HasColumnName("refund_date");
        builder.Property(r => r.Note).HasColumnName("reason").HasMaxLength(CustomerMoneyDocument.ReasonMaxLength).IsRequired();
        builder.HasIndex(r => new { r.OrganizationId, r.DocumentDate }).IsDescending(false, true).HasDatabaseName("ix_customer_refunds_org_date");
        builder.HasIndex(r => new { r.OrganizationId, r.CustomerId, r.DocumentDate }).HasDatabaseName("ix_customer_refunds_customer");
        builder.HasMany(r => r.Allocations).WithOne().HasForeignKey(a => a.RefundId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Allocations).HasField("allocations").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>Allocations of customer refunds (§22.4, C10a).</summary>
internal sealed class CustomerRefundAllocationConfiguration : IEntityTypeConfiguration<CustomerRefundAllocation>
{
    public void Configure(EntityTypeBuilder<CustomerRefundAllocation> builder)
    {
        builder.ToTable("customer_refund_allocations", t =>
        {
            t.HasCheckConstraint("ck_customer_refund_allocations_no", "line_no > 0");
            t.HasCheckConstraint("ck_customer_refund_allocations_kind", "kind IN ('Advance','CreditNote')");
            t.HasCheckConstraint("ck_customer_refund_allocations_amount", "amount > 0 AND amount <= open_amount");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.DocumentRef).HasMaxLength(40).IsRequired();
        builder.Property(a => a.Kind).HasMaxLength(15).IsRequired();
        builder.Property(a => a.OpenAmount).HasPrecision(19, 4);
        builder.Property(a => a.Amount).HasPrecision(19, 4);
        builder.Property(a => a.IsPosted).HasDefaultValue(false);
        builder.HasOne<SalesOrderAdvance>().WithMany().HasForeignKey(a => a.AdvanceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.RefundId, a.OpenItemId }).IsUnique().HasDatabaseName("ux_customer_refund_allocations_item");
        builder.HasIndex(a => a.AdvanceId).HasFilter("advance_id IS NOT NULL").HasDatabaseName("ix_customer_refund_allocations_advance");
    }
}
