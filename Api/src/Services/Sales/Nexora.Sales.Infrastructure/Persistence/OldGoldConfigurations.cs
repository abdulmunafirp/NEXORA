using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>Old-gold receipts (OldGoldExchange.md §1.2, C14a); the guard trigger lives in the migration.</summary>
internal sealed class OldGoldReceiptConfiguration : IEntityTypeConfiguration<OldGoldReceipt>
{
    public void Configure(EntityTypeBuilder<OldGoldReceipt> builder)
    {
        builder.ToTable("old_gold_receipts", t =>
        {
            t.HasCheckConstraint("ck_old_gold_receipts_status", "status IN ('Draft','Submitted','Posted','Cancelled')");
            t.HasCheckConstraint("ck_old_gold_receipts_settlement", "settlement IN ('PayOut','MetalCredit')");
            t.HasCheckConstraint("ck_old_gold_receipts_payment",
                "(settlement = 'PayOut') = (payment_mode IS NOT NULL AND bank_account_id IS NOT NULL)"
                + " AND (payment_mode IS NULL OR (payment_mode IN ('Cash','Card','Upi','BankTransfer','Cheque') AND (payment_mode = 'Cash') = (bank_account_kind = 'Cash')))");
            t.HasCheckConstraint("ck_old_gold_receipts_order", "order_id IS NULL OR settlement = 'MetalCredit'");
            t.HasCheckConstraint("ck_old_gold_receipts_walk_in", "NOT is_walk_in OR (settlement = 'PayOut' AND walk_in_name IS NOT NULL AND walk_in_mobile IS NOT NULL)");
            t.HasCheckConstraint("ck_old_gold_receipts_figures", "fine_weight > 0 AND credited_fine_weight > 0 AND credited_fine_weight <= fine_weight AND total_value > 0");
            t.HasCheckConstraint("ck_old_gold_receipts_number", "status <> 'Posted' OR number IS NOT NULL");
            t.HasCheckConstraint("ck_old_gold_receipts_stock_status", "stock_status IN ('None','Pending','Received','Failed')");
            t.HasCheckConstraint("ck_old_gold_receipts_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(r => r.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesOrder>().WithMany().HasForeignKey(r => r.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(r => r.CustomerCode).HasMaxLength(30).IsRequired();
        builder.Property(r => r.WalkInName).HasMaxLength(SalesInvoice.NameMaxLength);
        builder.Property(r => r.WalkInMobile).HasMaxLength(SalesInvoice.MobileMaxLength);
        builder.Property(r => r.CustomerRegistrationType).HasMaxLength(20);
        builder.Property(r => r.Number).HasMaxLength(40);
        builder.Property(r => r.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(20).IsRequired().HasDefaultValue(OldGoldStatuses.Draft).HasSentinel(OldGoldStatuses.Draft);
        builder.Property(r => r.Settlement).HasMaxLength(15).IsRequired();
        builder.Property(r => r.OrderNumber).HasMaxLength(40);
        builder.Property(r => r.LocationName).HasMaxLength(200).IsRequired();
        builder.Property(r => r.PaymentMode).HasMaxLength(15);
        builder.Property(r => r.BankAccountName).HasMaxLength(200);
        builder.Property(r => r.BankAccountKind).HasMaxLength(10);
        builder.Property(r => r.PaymentReference).HasMaxLength(OldGoldReceipt.ReferenceMaxLength);
        builder.Property(r => r.MetalCode).HasMaxLength(20).IsRequired();
        builder.Property(r => r.FineWeight).HasPrecision(12, 3);
        builder.Property(r => r.CreditedFineWeight).HasPrecision(12, 3);
        builder.Property(r => r.TotalValue).HasPrecision(19, 4);
        builder.Property(r => r.Note).HasMaxLength(OldGoldReceipt.NoteMaxLength);
        builder.Property(r => r.RejectionReason).HasMaxLength(OldGoldReceipt.NoteMaxLength);
        builder.Property(r => r.SubmittedBy).HasMaxLength(100);
        builder.Property(r => r.PostedBy).HasMaxLength(100);
        builder.Property(r => r.CancelledBy).HasMaxLength(100);
        builder.Property(r => r.StockStatus).HasMaxLength(10).IsRequired().HasDefaultValue(OldGoldStockStatuses.None).HasSentinel(OldGoldStockStatuses.None);
        builder.Property(r => r.StockDocumentNumber).HasMaxLength(40);
        builder.Property(r => r.StockMessage).HasMaxLength(OldGoldReceipt.MessageMaxLength);
        builder.Property(r => r.AccountingStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesAccountingStatuses.NotRequired).HasSentinel(SalesAccountingStatuses.NotRequired);
        builder.Property(r => r.JournalNumber).HasMaxLength(40);
        builder.Property(r => r.AccountingMessage).HasMaxLength(OldGoldReceipt.MessageMaxLength);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Property(r => r.ModifiedBy).HasMaxLength(100);
        builder.Property(r => r.RowVersion).IsRowVersion();

        // Draft lines are rewritten on every save (DELETE granted; the guard refuses it once the receipt left the draft).
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(r => r.OrganizationUnitId).HasDatabaseName("ix_old_gold_receipts_unit_id");
        builder.HasIndex(r => new { r.OrganizationId, r.ReceiptDate }).IsDescending(false, true).HasDatabaseName("ix_old_gold_receipts_org_date");
        builder.HasIndex(r => new { r.OrganizationId, r.CustomerId }).HasDatabaseName("ix_old_gold_receipts_customer");
        builder.HasIndex(r => r.OrderId).HasDatabaseName("ix_old_gold_receipts_order");
        builder.HasIndex(r => new { r.OrganizationId, r.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_old_gold_receipts_number");
        builder.HasIndex(r => r.ApprovalSubmissionId).HasDatabaseName("ix_old_gold_receipts_approval_submission_id");
    }
}

/// <summary>Old-gold lines (§1.2): weights 3 decimals, purity 4, money 4 stored / 2 used; the lot is set once by Inventory's answer.</summary>
internal sealed class OldGoldReceiptLineConfiguration : IEntityTypeConfiguration<OldGoldReceiptLine>
{
    public void Configure(EntityTypeBuilder<OldGoldReceiptLine> builder)
    {
        builder.ToTable("old_gold_receipt_lines", t =>
        {
            t.HasCheckConstraint("ck_old_gold_receipt_lines_no", "line_no > 0 AND pieces > 0");
            t.HasCheckConstraint("ck_old_gold_receipt_lines_weights",
                "gross_weight > 0 AND less_weight >= 0 AND less_weight < gross_weight AND net_weight = gross_weight - less_weight AND fine_weight > 0"
                + " AND credited_fine_weight > 0 AND credited_fine_weight <= fine_weight");
            t.HasCheckConstraint("ck_old_gold_receipt_lines_purity", "tested_purity_percent > 0 AND tested_purity_percent <= 100");
            t.HasCheckConstraint("ck_old_gold_receipt_lines_deduction", "deduction_percent >= 0 AND deduction_percent <= 30");
            t.HasCheckConstraint("ck_old_gold_receipt_lines_value", "fine_rate > 0 AND value > 0");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityCode).HasMaxLength(20).IsRequired();
        builder.Property(l => l.Description).HasMaxLength(OldGoldReceipt.DescriptionMaxLength);
        foreach (var weight in new[]
                 {
                     nameof(OldGoldReceiptLine.GrossWeight), nameof(OldGoldReceiptLine.LessWeight), nameof(OldGoldReceiptLine.NetWeight), nameof(OldGoldReceiptLine.FineWeight),
                     nameof(OldGoldReceiptLine.CreditedFineWeight),
                 })
        {
            builder.Property<decimal>(weight).HasPrecision(12, 3);
        }

        builder.Property(l => l.TestedPurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.DeductionPercent).HasPrecision(5, 2);
        builder.Property(l => l.FineRate).HasPrecision(19, 4);
        builder.Property(l => l.Value).HasPrecision(19, 4);
        builder.Property(l => l.LotNumber).HasMaxLength(40);
        builder.Property(l => l.IsPosted).HasDefaultValue(false);
        builder.HasIndex(l => l.ReceiptId).HasDatabaseName("ix_old_gold_receipt_lines_receipt");
    }
}

/// <summary>
/// Customer metal balances (§1.1, V17): one row per company + branch + customer + metal, changed only under <c>FOR UPDATE</c> in a posting
/// transaction together with a ledger row; never removed (guard trigger, no DELETE grant).
/// </summary>
internal sealed class CustomerMetalBalanceConfiguration : IEntityTypeConfiguration<CustomerMetalBalance>
{
    public void Configure(EntityTypeBuilder<CustomerMetalBalance> builder)
    {
        builder.ToTable("customer_metal_balances", t =>
        {
            t.HasCheckConstraint("ck_customer_metal_balances_amounts", "fine_weight >= 0 AND carried_value >= 0");
        });
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(b => b.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(b => b.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(b => b.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(b => b.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(b => b.CustomerCode).HasMaxLength(30).IsRequired();
        builder.Property(b => b.MetalCode).HasMaxLength(20).IsRequired();
        builder.Property(b => b.FineWeight).HasPrecision(12, 3);
        builder.Property(b => b.CarriedValue).HasPrecision(19, 4);
        builder.Property(b => b.RowVersion).IsRowVersion();
        builder.HasIndex(b => new { b.OrganizationId, b.OrganizationUnitId, b.CustomerId, b.MetalId }).IsUnique().HasDatabaseName("ux_customer_metal_balances_key");
        builder.HasIndex(b => b.OrganizationUnitId).HasDatabaseName("ix_customer_metal_balances_unit_id");
    }
}

/// <summary>The append-only customer metal ledger (§1.1): no UPDATE / DELETE (guard trigger and grants).</summary>
internal sealed class CustomerMetalLedgerEntryConfiguration : IEntityTypeConfiguration<CustomerMetalLedgerEntry>
{
    public void Configure(EntityTypeBuilder<CustomerMetalLedgerEntry> builder)
    {
        builder.ToTable("customer_metal_ledger", t =>
        {
            t.HasCheckConstraint("ck_customer_metal_ledger_source", "source_type IN ('OldGoldReceipt','SalesInvoice','OldGoldReturn')");
            t.HasCheckConstraint("ck_customer_metal_ledger_amounts", "fine_weight <> 0 AND balance_fine_after >= 0");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasOne<CustomerMetalBalance>().WithMany().HasForeignKey(e => e.BalanceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(e => e.FineWeight).HasPrecision(12, 3);
        builder.Property(e => e.CarriedValue).HasPrecision(19, 4);
        builder.Property(e => e.BalanceFineAfter).HasPrecision(12, 3);
        builder.Property(e => e.SourceType).HasMaxLength(20).IsRequired();
        builder.Property(e => e.SourceNumber).HasMaxLength(40).IsRequired();
        builder.HasIndex(e => new { e.BalanceId, e.CreatedAt }).HasDatabaseName("ix_customer_metal_ledger_balance");
        builder.HasIndex(e => e.SourceId).HasDatabaseName("ix_customer_metal_ledger_source");
        builder.HasIndex(e => e.OrganizationUnitId).HasDatabaseName("ix_customer_metal_ledger_unit_id");
    }
}

/// <summary>Old-gold balance returns (OldGoldExchange.md §3, C14b); the guard trigger lives in the migration.</summary>
internal sealed class OldGoldReturnConfiguration : IEntityTypeConfiguration<OldGoldReturn>
{
    public void Configure(EntityTypeBuilder<OldGoldReturn> builder)
    {
        builder.ToTable("old_gold_returns", t =>
        {
            t.HasCheckConstraint("ck_old_gold_returns_status", "status IN ('Draft','Submitted','Posted','Cancelled')");
            t.HasCheckConstraint("ck_old_gold_returns_mode", "mode IN ('Cash','Bank','Gold')");
            t.HasCheckConstraint("ck_old_gold_returns_payment",
                "(mode = 'Gold') = (payment_mode IS NULL AND bank_account_id IS NULL)"
                + " AND (payment_mode IS NULL OR (payment_mode IN ('Cash','Card','Upi','BankTransfer','Cheque') AND (payment_mode = 'Cash') = (mode = 'Cash')"
                + " AND (payment_mode = 'Cash') = (bank_account_kind = 'Cash')))");
            t.HasCheckConstraint("ck_old_gold_returns_figures",
                "fine_weight > 0 AND fine_rate >= 0 AND amount >= 0 AND ((mode = 'Gold') = (fine_rate = 0 AND amount = 0))"
                + " AND (carried_released IS NULL OR carried_released >= 0) AND (cost IS NULL OR cost >= 0)");
            t.HasCheckConstraint("ck_old_gold_returns_number", "status <> 'Posted' OR (number IS NOT NULL AND carried_released IS NOT NULL)");
            t.HasCheckConstraint("ck_old_gold_returns_stock_status", "stock_status IN ('None','Pending','Issued','Failed') AND (mode = 'Gold' OR stock_status = 'None')");
            t.HasCheckConstraint("ck_old_gold_returns_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(r => r.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(r => r.CustomerCode).HasMaxLength(30).IsRequired();
        builder.Property(r => r.MetalCode).HasMaxLength(20).IsRequired();
        builder.Property(r => r.Number).HasMaxLength(40);
        builder.Property(r => r.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(20).IsRequired().HasDefaultValue(OldGoldStatuses.Draft).HasSentinel(OldGoldStatuses.Draft);
        builder.Property(r => r.Mode).HasMaxLength(10).IsRequired();
        builder.Property(r => r.PaymentMode).HasMaxLength(15);
        builder.Property(r => r.BankAccountName).HasMaxLength(200);
        builder.Property(r => r.BankAccountKind).HasMaxLength(10);
        builder.Property(r => r.PaymentReference).HasMaxLength(OldGoldReturn.ReferenceMaxLength);
        builder.Property(r => r.FineWeight).HasPrecision(12, 3);
        builder.Property(r => r.FineRate).HasPrecision(19, 4);
        builder.Property(r => r.Amount).HasPrecision(19, 4);
        builder.Property(r => r.CarriedReleased).HasPrecision(19, 4);
        builder.Property(r => r.Cost).HasPrecision(19, 4);
        builder.Property(r => r.Note).HasMaxLength(OldGoldReturn.NoteMaxLength);
        builder.Property(r => r.RejectionReason).HasMaxLength(OldGoldReturn.NoteMaxLength);
        builder.Property(r => r.SubmittedBy).HasMaxLength(100);
        builder.Property(r => r.PostedBy).HasMaxLength(100);
        builder.Property(r => r.CancelledBy).HasMaxLength(100);
        builder.Property(r => r.StockStatus).HasMaxLength(10).IsRequired().HasDefaultValue(SalesStockStatuses.None).HasSentinel(SalesStockStatuses.None);
        builder.Property(r => r.StockDocumentNumber).HasMaxLength(40);
        builder.Property(r => r.StockMessage).HasMaxLength(OldGoldReturn.MessageMaxLength);
        builder.Property(r => r.AccountingStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesAccountingStatuses.NotRequired).HasSentinel(SalesAccountingStatuses.NotRequired);
        builder.Property(r => r.JournalNumber).HasMaxLength(40);
        builder.Property(r => r.AccountingMessage).HasMaxLength(OldGoldReturn.MessageMaxLength);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Property(r => r.ModifiedBy).HasMaxLength(100);
        builder.Property(r => r.RowVersion).IsRowVersion();
        builder.Ignore(r => r.ValueGiven);
        builder.Ignore(r => r.GainLoss);

        // Draft lines are rewritten on every save (DELETE granted; the guard refuses it once the return left the draft).
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.ReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(r => r.OrganizationUnitId).HasDatabaseName("ix_old_gold_returns_unit_id");
        builder.HasIndex(r => new { r.OrganizationId, r.ReturnDate }).IsDescending(false, true).HasDatabaseName("ix_old_gold_returns_org_date");
        builder.HasIndex(r => new { r.OrganizationId, r.CustomerId }).HasDatabaseName("ix_old_gold_returns_customer");
        builder.HasIndex(r => new { r.OrganizationId, r.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_old_gold_returns_number");
        builder.HasIndex(r => r.ApprovalSubmissionId).HasDatabaseName("ix_old_gold_returns_approval_submission_id");
    }
}

/// <summary>Lots given back by a gold return (§3.1): weights 3 decimals, purity 4, cost 4 stored / 2 used; the cost is set once by Inventory's answer.</summary>
internal sealed class OldGoldReturnLineConfiguration : IEntityTypeConfiguration<OldGoldReturnLine>
{
    public void Configure(EntityTypeBuilder<OldGoldReturnLine> builder)
    {
        builder.ToTable("old_gold_return_lines", t =>
        {
            t.HasCheckConstraint("ck_old_gold_return_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_old_gold_return_lines_weights", "gross_weight > 0 AND fine_weight > 0 AND purity_percent > 0 AND purity_percent <= 100");
            t.HasCheckConstraint("ck_old_gold_return_lines_cost", "cost IS NULL OR cost >= 0");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.LotNumber).HasMaxLength(40).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityCode).HasMaxLength(20);
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3);
        builder.Property(l => l.Cost).HasPrecision(19, 4);
        builder.Property(l => l.IsPosted).HasDefaultValue(false);
        builder.HasIndex(l => l.ReturnId).HasDatabaseName("ix_old_gold_return_lines_return");
        builder.HasIndex(l => new { l.ReturnId, l.LotId }).IsUnique().HasDatabaseName("ux_old_gold_return_lines_lot");
    }
}
