using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Returns;

namespace Nexora.Purchasing.Infrastructure.Persistence;

/// <summary>Job orders (Phase4_Database_Design.md §16.2); the guard trigger lives in the migration.</summary>
internal sealed class JobOrderConfiguration : IEntityTypeConfiguration<JobOrder>
{
    public void Configure(EntityTypeBuilder<JobOrder> builder)
    {
        builder.ToTable("job_orders", t =>
        {
            t.HasCheckConstraint("ck_job_orders_status", "status IN ('Draft','Open','Completed','Cancelled')");
            t.HasCheckConstraint("ck_job_orders_dates", "promised_date IS NULL OR promised_date >= order_date");
        });
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(o => o.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(o => o.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(o => o.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(o => o.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(o => o.PartyCode).HasMaxLength(30).IsRequired();
        builder.Property(o => o.Number).HasMaxLength(40);
        builder.Property(o => o.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(o => o.Status).HasMaxLength(15).IsRequired().HasDefaultValue(JobOrderStatuses.Draft).HasSentinel(JobOrderStatuses.Draft);
        builder.Property(o => o.Note).HasMaxLength(JobOrder.NoteMaxLength);
        builder.Property(o => o.ConfirmedBy).HasMaxLength(100);
        builder.Property(o => o.CompletedBy).HasMaxLength(100);
        builder.Property(o => o.SalesOrderNumber).HasMaxLength(40);
        builder.Property(o => o.CustomerName).HasMaxLength(200);
        builder.Property(o => o.CreatedAt).IsRequired();
        builder.Property(o => o.CreatedBy).HasMaxLength(100);
        builder.Property(o => o.ModifiedBy).HasMaxLength(100);
        builder.Property(o => o.RowVersion).IsRowVersion();
        builder.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.JobOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(o => o.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(o => o.OrganizationUnitId).HasDatabaseName("ix_job_orders_unit_id");
        builder.HasIndex(o => new { o.OrganizationId, o.OrderDate }).IsDescending(false, true).HasDatabaseName("ix_job_orders_org_date");
        builder.HasIndex(o => new { o.OrganizationId, o.PartyId }).HasDatabaseName("ix_job_orders_party");

        // C8b (Phase4_Database_Design.md §19): one job order per sales order.
        builder.HasIndex(o => new { o.OrganizationId, o.SalesOrderId }).IsUnique().HasFilter("sales_order_id IS NOT NULL").HasDatabaseName("ux_job_orders_sales_order");
        builder.HasIndex(o => new { o.OrganizationId, o.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_job_orders_number");
    }
}

internal sealed class JobOrderLineConfiguration : IEntityTypeConfiguration<JobOrderLine>
{
    public void Configure(EntityTypeBuilder<JobOrderLine> builder)
    {
        builder.ToTable("job_order_lines", t =>
        {
            t.HasCheckConstraint("ck_job_order_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_job_order_lines_pieces", "pieces_ordered > 0 AND pieces_received >= 0 AND pieces_received <= pieces_ordered");
            t.HasCheckConstraint("ck_job_order_lines_weights",
                "(est_gross_weight IS NULL OR est_gross_weight >= 0) AND (est_net_weight IS NULL OR est_net_weight >= 0)"
                + " AND (est_gross_weight IS NULL OR est_net_weight IS NULL OR est_net_weight <= est_gross_weight)");
            t.HasCheckConstraint("ck_job_order_lines_terms", "wastage_percent >= 0 AND wastage_percent <= 30 AND making_per_gram >= 0");
            t.HasCheckConstraint("ck_job_order_lines_purity", "purity_percent > 0 AND purity_percent <= 100");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.DesignCode).HasMaxLength(30);
        builder.Property(l => l.Description).HasMaxLength(JobOrder.DescriptionMaxLength).IsRequired();
        builder.Property(l => l.StoneDetails).HasMaxLength(JobOrder.StoneDetailsMaxLength);
        builder.Property(l => l.PiecesOrdered).HasDefaultValue(1).HasSentinel(0);
        builder.Property(l => l.PiecesReceived).HasDefaultValue(0);
        builder.Property(l => l.EstGrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.EstNetWeight).HasPrecision(12, 3);
        builder.Property(l => l.WastagePercent).HasPrecision(7, 4);
        builder.Property(l => l.MakingPerGram).HasPrecision(19, 4);
        builder.Ignore(l => l.PiecesOpen);
        builder.HasIndex(l => new { l.JobOrderId, l.LineNo }).IsUnique().HasDatabaseName("ux_job_order_lines_no");
    }
}

/// <summary>Karigar metal issues and returns (§16.3).</summary>
internal sealed class KarigarMetalDocumentConfiguration : IEntityTypeConfiguration<KarigarMetalDocument>
{
    public void Configure(EntityTypeBuilder<KarigarMetalDocument> builder)
    {
        builder.ToTable("karigar_metal_documents", t =>
        {
            t.HasCheckConstraint("ck_karigar_metal_documents_kind", "kind IN ('Issue','Return')");
            t.HasCheckConstraint("ck_karigar_metal_documents_status", "status IN ('Draft','Posted','Cancelled')");
            t.HasCheckConstraint("ck_karigar_metal_documents_fine", "total_fine_weight >= 0");
            t.HasCheckConstraint("ck_karigar_metal_documents_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
            t.HasCheckConstraint("ck_karigar_metal_documents_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(d => d.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JobOrder>().WithMany().HasForeignKey(d => d.JobOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.Kind).HasMaxLength(10).IsRequired();
        builder.Property(d => d.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(d => d.PartyCode).HasMaxLength(30).IsRequired();
        builder.Property(d => d.JobOrderNumber).HasMaxLength(40);
        builder.Property(d => d.Number).HasMaxLength(40);
        builder.Property(d => d.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(d => d.Status).HasMaxLength(15).IsRequired().HasDefaultValue(JobWorkDocumentStatuses.Draft).HasSentinel(JobWorkDocumentStatuses.Draft);
        builder.Property(d => d.TotalFineWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(d => d.StockValue).HasPrecision(19, 4);
        builder.Property(d => d.StockStatus).HasMaxLength(15).IsRequired().HasDefaultValue(ReturnStockStatuses.NotRequired).HasSentinel(ReturnStockStatuses.NotRequired);
        builder.Property(d => d.StockDocumentNumber).HasMaxLength(40);
        builder.Property(d => d.StockMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(d => d.AccountingStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(BillAccountingStatuses.NotRequired).HasSentinel(BillAccountingStatuses.NotRequired);
        builder.Property(d => d.JournalNumber).HasMaxLength(40);
        builder.Property(d => d.AccountingMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(d => d.PostedBy).HasMaxLength(100);
        builder.Property(d => d.Note).HasMaxLength(KarigarMetalDocument.NoteMaxLength);
        builder.Property(d => d.CreatedAt).IsRequired();
        builder.Property(d => d.CreatedBy).HasMaxLength(100);
        builder.Property(d => d.ModifiedBy).HasMaxLength(100);
        builder.Property(d => d.RowVersion).IsRowVersion();
        builder.Ignore(d => d.IsIssue);
        builder.Ignore(d => d.DocumentType);
        builder.HasMany(d => d.Lines).WithOne().HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(d => d.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(d => d.OrganizationUnitId).HasDatabaseName("ix_karigar_metal_documents_unit_id");
        builder.HasIndex(d => new { d.OrganizationId, d.DocumentDate }).IsDescending(false, true).HasDatabaseName("ix_karigar_metal_documents_org_date");
        builder.HasIndex(d => new { d.OrganizationId, d.PartyId }).HasDatabaseName("ix_karigar_metal_documents_party");
        builder.HasIndex(d => d.JobOrderId).HasDatabaseName("ix_karigar_metal_documents_job_order_id");
        builder.HasIndex(d => new { d.OrganizationId, d.Kind, d.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_karigar_metal_documents_number");
    }
}

internal sealed class KarigarMetalLineConfiguration : IEntityTypeConfiguration<KarigarMetalLine>
{
    public void Configure(EntityTypeBuilder<KarigarMetalLine> builder)
    {
        builder.ToTable("karigar_metal_document_lines", t =>
        {
            t.HasCheckConstraint("ck_karigar_metal_document_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_karigar_metal_document_lines_weights", "gross_weight > 0 AND fine_weight > 0");
            t.HasCheckConstraint("ck_karigar_metal_document_lines_purity", "purity_percent > 0 AND purity_percent <= 100");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.LotNumber).HasMaxLength(40);
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3);
        builder.Property(l => l.StockValue).HasPrecision(19, 4);
        builder.HasIndex(l => new { l.DocumentId, l.LineNo }).IsUnique().HasDatabaseName("ux_karigar_metal_document_lines_no");
    }
}

/// <summary>Job-work receipts (§16.4).</summary>
internal sealed class JobReceiptConfiguration : IEntityTypeConfiguration<JobReceipt>
{
    public void Configure(EntityTypeBuilder<JobReceipt> builder)
    {
        builder.ToTable("job_receipts", t =>
        {
            t.HasCheckConstraint("ck_job_receipts_status", "status IN ('Draft','Posted','Cancelled')");
            t.HasCheckConstraint("ck_job_receipts_owed", "from_balance_weight + owed_weight = consumed_weight AND from_balance_weight >= 0 AND owed_weight >= 0");
            t.HasCheckConstraint("ck_job_receipts_consumed", "consumed_weight = net_fine_weight + allowance_weight");
            t.HasCheckConstraint("ck_job_receipts_rate", "owed_weight = 0 OR (board_rate > 0 AND basis_purity_percent > 0)");
            t.HasCheckConstraint("ck_job_receipts_amounts", "owed_value >= 0 AND making_amount >= 0 AND stone_amount >= 0 AND hallmark_amount >= 0");
            t.HasCheckConstraint("ck_job_receipts_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
            t.HasCheckConstraint("ck_job_receipts_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(r => r.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JobOrder>().WithMany().HasForeignKey(r => r.JobOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(r => r.PartyCode).HasMaxLength(30).IsRequired();
        builder.Property(r => r.JobOrderNumber).HasMaxLength(40).IsRequired();
        builder.Property(r => r.Number).HasMaxLength(40);
        builder.Property(r => r.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(15).IsRequired().HasDefaultValue(JobWorkDocumentStatuses.Draft).HasSentinel(JobWorkDocumentStatuses.Draft);
        builder.Property(r => r.KarigarRef).HasMaxLength(JobReceipt.KarigarRefMaxLength);
        builder.Property(r => r.NetFineWeight).HasPrecision(12, 3);
        builder.Property(r => r.AllowanceWeight).HasPrecision(12, 3);
        builder.Property(r => r.ConsumedWeight).HasPrecision(12, 3);
        builder.Property(r => r.FromBalanceWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(r => r.OwedWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(r => r.BoardRate).HasPrecision(19, 4);
        builder.Property(r => r.BasisPurityPercent).HasPrecision(7, 4);
        builder.Property(r => r.OwedValue).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(r => r.MakingAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(r => r.StoneAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(r => r.HallmarkAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(r => r.ConsumedValue).HasPrecision(19, 4);
        builder.Property(r => r.StockStatus).HasMaxLength(15).IsRequired().HasDefaultValue(ReturnStockStatuses.NotRequired).HasSentinel(ReturnStockStatuses.NotRequired);
        builder.Property(r => r.StockDocumentNumber).HasMaxLength(40);
        builder.Property(r => r.StockMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(r => r.AccountingStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(BillAccountingStatuses.NotRequired).HasSentinel(BillAccountingStatuses.NotRequired);
        builder.Property(r => r.JournalNumber).HasMaxLength(40);
        builder.Property(r => r.AccountingMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(r => r.PostedBy).HasMaxLength(100);
        builder.Property(r => r.Note).HasMaxLength(JobReceipt.NoteMaxLength);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Property(r => r.ModifiedBy).HasMaxLength(100);
        builder.Property(r => r.RowVersion).IsRowVersion();
        builder.Ignore(r => r.Charges);
        builder.HasMany(r => r.Pieces).WithOne().HasForeignKey(p => p.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Pieces).HasField("pieces").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(r => r.OrganizationUnitId).HasDatabaseName("ix_job_receipts_unit_id");
        builder.HasIndex(r => r.JobOrderId).HasDatabaseName("ix_job_receipts_job_order_id");
        builder.HasIndex(r => new { r.OrganizationId, r.ReceiptDate }).IsDescending(false, true).HasDatabaseName("ix_job_receipts_org_date");
        builder.HasIndex(r => new { r.OrganizationId, r.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_job_receipts_number");
    }
}

internal sealed class JobReceiptPieceConfiguration : IEntityTypeConfiguration<JobReceiptPiece>
{
    public void Configure(EntityTypeBuilder<JobReceiptPiece> builder)
    {
        builder.ToTable("job_receipt_pieces", t =>
        {
            t.HasCheckConstraint("ck_job_receipt_pieces_no", "line_no > 0");
            t.HasCheckConstraint("ck_job_receipt_pieces_weights",
                "gross_weight > 0 AND stone_weight >= 0 AND net_weight = gross_weight - stone_weight AND net_weight > 0 AND fine_weight > 0 AND allowance_weight >= 0");
            t.HasCheckConstraint("ck_job_receipt_pieces_huid", "huid IS NULL OR huid ~ '^[A-Z0-9]{6}$'");
            t.HasCheckConstraint("ck_job_receipt_pieces_amounts", "stone_value >= 0 AND hallmark_charge >= 0 AND making_amount >= 0 AND owed_value >= 0");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<JobOrderLine>().WithMany().HasForeignKey(p => p.JobOrderLineId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(p => p.PurityPercent).HasPrecision(7, 4);
        builder.Property(p => p.Description).HasMaxLength(JobOrder.DescriptionMaxLength).IsRequired();
        builder.Property(p => p.StoneDetails).HasMaxLength(JobOrder.StoneDetailsMaxLength);
        builder.Property(p => p.GrossWeight).HasPrecision(12, 3);
        builder.Property(p => p.StoneWeight).HasPrecision(12, 3);
        builder.Property(p => p.NetWeight).HasPrecision(12, 3);
        builder.Property(p => p.FineWeight).HasPrecision(12, 3);
        builder.Property(p => p.AllowanceWeight).HasPrecision(12, 3);
        builder.Property(p => p.WastagePercent).HasPrecision(7, 4);
        builder.Property(p => p.MakingPerGram).HasPrecision(19, 4);
        builder.Property(p => p.Huid).HasMaxLength(6);
        builder.Property(p => p.StoneValue).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.HallmarkCharge).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.MakingAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.OwedValue).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.TagNo).HasMaxLength(40);
        builder.Property(p => p.CostValue).HasPrecision(19, 4);
        builder.Ignore(p => p.Consumption);
        builder.HasIndex(p => new { p.ReceiptId, p.LineNo }).IsUnique().HasDatabaseName("ux_job_receipt_pieces_no");
        builder.HasIndex(p => new { p.ReceiptId, p.Huid }).IsUnique().HasFilter("huid IS NOT NULL").HasDatabaseName("ux_job_receipt_pieces_huid");
        builder.HasIndex(p => p.JobOrderLineId).HasDatabaseName("ix_job_receipt_pieces_job_order_line_id");
    }
}

/// <summary>The append-only karigar metal ledger (§16.5); the guard trigger lives in the migration.</summary>
internal sealed class KarigarMetalLedgerConfiguration : IEntityTypeConfiguration<KarigarMetalLedgerEntry>
{
    public void Configure(EntityTypeBuilder<KarigarMetalLedgerEntry> builder)
    {
        builder.ToTable("karigar_metal_ledger", t =>
        {
            t.HasCheckConstraint("ck_karigar_metal_ledger_side", "debit_weight >= 0 AND credit_weight >= 0 AND (debit_weight > 0) <> (credit_weight > 0)");
            t.HasCheckConstraint("ck_karigar_metal_ledger_type", "document_type IN ('MetalIssue','MetalReturn','JobReceipt','MetalSettlement')");
        });
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(e => e.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.DocumentType).HasMaxLength(20).IsRequired();
        builder.Property(e => e.DocumentNumber).HasMaxLength(40).IsRequired();
        builder.Property(e => e.DebitWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(e => e.CreditWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(e => e.OwedValueChange).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(e => e.CreatedBy).HasMaxLength(100);
        builder.HasIndex(e => new { e.OrganizationId, e.OrganizationUnitId, e.PartyId, e.MetalId, e.EntryDate, e.CreatedAt })
            .HasDatabaseName("ix_karigar_metal_ledger_account");
        builder.HasIndex(e => new { e.DocumentType, e.DocumentId, e.MetalId }).IsUnique().HasDatabaseName("ux_karigar_metal_ledger_document");
    }
}

/// <summary>Karigar metal balances (§16.5): one row per company, branch, karigar and metal, locked by every posting.</summary>
internal sealed class KarigarMetalBalanceConfiguration : IEntityTypeConfiguration<KarigarMetalBalance>
{
    public void Configure(EntityTypeBuilder<KarigarMetalBalance> builder)
    {
        builder.ToTable("karigar_metal_balances", t => t.HasCheckConstraint("ck_karigar_metal_balances_owed",
            "owed_fine = GREATEST(-fine_balance, 0) AND (owed_fine = 0) = (owed_value = 0) AND owed_value >= 0"));
        builder.Property(b => b.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasKey(b => new { b.OrganizationId, b.OrganizationUnitId, b.PartyId, b.MetalId }).HasName("pk_karigar_metal_balances");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(b => b.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(b => b.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(b => b.FineBalance).HasPrecision(14, 3).HasDefaultValue(0m);
        builder.Property(b => b.OwedFine).HasPrecision(14, 3).HasDefaultValue(0m);
        builder.Property(b => b.OwedValue).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(b => b.RowVersion).IsRowVersion();
        builder.Ignore(b => b.Held);
    }
}

/// <summary>Fine-gold settlements (§16.6); the guard trigger lives in the migration.</summary>
internal sealed class MetalSettlementConfiguration : IEntityTypeConfiguration<MetalSettlement>
{
    public void Configure(EntityTypeBuilder<MetalSettlement> builder)
    {
        builder.ToTable("metal_settlements", t =>
        {
            t.HasCheckConstraint("ck_metal_settlements_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
            t.HasCheckConstraint("ck_metal_settlements_fine", "total_fine_weight > 0");
            t.HasCheckConstraint("ck_metal_settlements_relieved", "payable_relieved IS NULL OR payable_relieved > 0");
            t.HasCheckConstraint("ck_metal_settlements_posted", "status <> 'Posted' OR (number IS NOT NULL AND payable_relieved IS NOT NULL)");
            t.HasCheckConstraint("ck_metal_settlements_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
            t.HasCheckConstraint("ck_metal_settlements_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(s => s.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(s => s.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(s => s.PartyCode).HasMaxLength(30).IsRequired();
        builder.Property(s => s.Number).HasMaxLength(40);
        builder.Property(s => s.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(s => s.Status).HasMaxLength(15).IsRequired().HasDefaultValue(MetalSettlementStatuses.Draft).HasSentinel(MetalSettlementStatuses.Draft);
        builder.Property(s => s.TotalFineWeight).HasPrecision(12, 3);
        builder.Property(s => s.PayableRelieved).HasPrecision(19, 4);
        builder.Property(s => s.InventoryCost).HasPrecision(19, 4);
        builder.Property(s => s.GainLoss).HasPrecision(19, 4);
        builder.Property(s => s.ApprovedBy).HasMaxLength(100);
        builder.Property(s => s.RejectionReason).HasMaxLength(PurchaseBill.TextMaxLength);
        builder.Property(s => s.StockStatus).HasMaxLength(15).IsRequired().HasDefaultValue(ReturnStockStatuses.NotRequired).HasSentinel(ReturnStockStatuses.NotRequired);
        builder.Property(s => s.StockDocumentNumber).HasMaxLength(40);
        builder.Property(s => s.StockMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(s => s.AccountingStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(BillAccountingStatuses.NotRequired).HasSentinel(BillAccountingStatuses.NotRequired);
        builder.Property(s => s.JournalNumber).HasMaxLength(40);
        builder.Property(s => s.AccountingMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(s => s.PostedBy).HasMaxLength(100);
        builder.Property(s => s.Note).HasMaxLength(MetalSettlement.NoteMaxLength);
        builder.Property(s => s.CreatedAt).IsRequired();
        builder.Property(s => s.CreatedBy).HasMaxLength(100);
        builder.Property(s => s.ModifiedBy).HasMaxLength(100);
        builder.Property(s => s.RowVersion).IsRowVersion();
        builder.HasMany(s => s.Lines).WithOne().HasForeignKey(l => l.SettlementId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(s => s.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(s => s.OrganizationUnitId).HasDatabaseName("ix_metal_settlements_unit_id");
        builder.HasIndex(s => new { s.OrganizationId, s.SettlementDate }).IsDescending(false, true).HasDatabaseName("ix_metal_settlements_org_date");
        builder.HasIndex(s => new { s.OrganizationId, s.PartyId }).HasDatabaseName("ix_metal_settlements_party");
        builder.HasIndex(s => s.ApprovalSubmissionId).HasDatabaseName("ix_metal_settlements_approval_submission_id");
        builder.HasIndex(s => new { s.OrganizationId, s.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_metal_settlements_number");
    }
}

internal sealed class MetalSettlementLineConfiguration : IEntityTypeConfiguration<MetalSettlementLine>
{
    public void Configure(EntityTypeBuilder<MetalSettlementLine> builder)
    {
        builder.ToTable("metal_settlement_lines", t =>
        {
            t.HasCheckConstraint("ck_metal_settlement_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_metal_settlement_lines_weights", "gross_weight > 0 AND fine_weight > 0");
            t.HasCheckConstraint("ck_metal_settlement_lines_purity", "purity_percent > 0 AND purity_percent <= 100");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.LotNumber).HasMaxLength(40).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3);
        builder.Property(l => l.StockValue).HasPrecision(19, 4);
        builder.HasIndex(l => new { l.SettlementId, l.LineNo }).IsUnique().HasDatabaseName("ux_metal_settlement_lines_no");
    }
}
