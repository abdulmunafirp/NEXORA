using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Purchasing.Domain;
using Nexora.Purchasing.Domain.Bills;
using Nexora.Purchasing.Domain.JobWork;
using Nexora.Purchasing.Domain.Organizations;
using Nexora.Purchasing.Domain.Payments;
using Nexora.Purchasing.Domain.Returns;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Purchasing.Infrastructure.Persistence;

/// <summary>
/// Database of the Purchasing service (<c>nexora_purchasing</c>, schema <c>purchasing</c>; Phase4_Database_Design.md §12). The
/// service connects as <see cref="RuntimeRole"/>; migrations run as the owner. Bills are branch-scoped (data-scope query filters).
/// </summary>
public sealed class PurchasingDbContext(DbContextOptions<PurchasingDbContext> options, IDataScope dataScope) : DbContext(options), IDataScopedDbContext
{
    public const string Schema = "purchasing";
    public const string WolverineSchema = "wolverine";
    public const string RuntimeRole = "nexora_purchasing_app";

    public DbSet<PurchasingOrganization> Organizations => Set<PurchasingOrganization>();

    public DbSet<PurchaseBill> Bills => Set<PurchaseBill>();

    public DbSet<PurchaseBillLine> BillLines => Set<PurchaseBillLine>();

    public DbSet<PurchaseAccountingEvent> AccountingEvents => Set<PurchaseAccountingEvent>();

    public DbSet<SupplierPayment> Payments => Set<SupplierPayment>();

    public DbSet<SupplierPaymentAllocation> PaymentAllocations => Set<SupplierPaymentAllocation>();

    public DbSet<PurchaseReturn> Returns => Set<PurchaseReturn>();

    public DbSet<PurchaseReturnLine> ReturnLines => Set<PurchaseReturnLine>();

    public DbSet<JobOrder> JobOrders => Set<JobOrder>();

    public DbSet<KarigarMetalDocument> MetalDocuments => Set<KarigarMetalDocument>();

    public DbSet<JobReceipt> JobReceipts => Set<JobReceipt>();

    public DbSet<KarigarMetalLedgerEntry> KarigarLedger => Set<KarigarMetalLedgerEntry>();

    public DbSet<KarigarMetalBalance> KarigarBalances => Set<KarigarMetalBalance>();

    public DbSet<MetalSettlement> MetalSettlements => Set<MetalSettlement>();

    internal DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();

    public DataScopeFilterValues DataScopeFilter { get; } = new(dataScope);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PurchasingDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);

        // Last: every scoped entity (bills) gets the data-scope filter.
        modelBuilder.ApplyNexoraDataScopeFilters(this);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class PurchasingDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PurchasingDbContext>
{
    public PurchasingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PurchasingDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_purchasing", typeof(PurchasingDbContext).Assembly.GetName().Name!);
        return new PurchasingDbContext(options.Options, new DataScopeState());
    }
}

internal sealed class PurchasingOrganizationConfiguration : IEntityTypeConfiguration<PurchasingOrganization>
{
    public void Configure(EntityTypeBuilder<PurchasingOrganization> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Code).HasMaxLength(PurchasingOrganization.CodeMaxLength).IsRequired();
        builder.Property(o => o.Name).HasMaxLength(PurchasingOrganization.NameMaxLength).IsRequired();
        builder.Property(o => o.BaseCurrencyCode).HasColumnType("char(3)");
        builder.Property(o => o.Path).HasMaxLength(PurchasingOrganization.PathMaxLength);
        builder.Property(o => o.IsFinancialEntity).HasDefaultValue(false);
        builder.Property(o => o.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(o => o.LastEventAt).IsRequired();
        builder.HasIndex(o => o.Path).HasOperators("varchar_pattern_ops");
    }
}

/// <summary>Supplier bills (§12.3); the guard trigger and <c>ux_purchase_bills_supplier_no</c> live in the migration.</summary>
internal sealed class PurchaseBillConfiguration : IEntityTypeConfiguration<PurchaseBill>
{
    public void Configure(EntityTypeBuilder<PurchaseBill> builder)
    {
        builder.ToTable("purchase_bills", t =>
        {
            t.HasCheckConstraint("ck_purchase_bills_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
            t.HasCheckConstraint("ck_purchase_bills_due", "due_date >= bill_date");
            t.HasCheckConstraint("ck_purchase_bills_tax_treatment", "tax_treatment IN ('Charged','NotCharged')");
            t.HasCheckConstraint("ck_purchase_bills_amounts", "taxable_amount >= 0 AND tax_amount >= 0 AND total_amount >= 0");
            t.HasCheckConstraint("ck_purchase_bills_attachments", "attachment_count >= 0");
            t.HasCheckConstraint("ck_purchase_bills_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
            t.HasCheckConstraint("ck_purchase_bills_stock", "stock_status IN ('NotRequired','Pending','Received')");
        });
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(b => b.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(b => b.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(b => b.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(b => b.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(b => b.PartyCode).HasMaxLength(30).IsRequired();
        builder.Property(b => b.PartyGstin).HasMaxLength(15);
        builder.Property(b => b.PartyStateCode).HasMaxLength(2);
        builder.Property(b => b.PartyRegistrationType).HasMaxLength(20);
        builder.Property(b => b.PartyAddress).HasMaxLength(600);
        builder.Property(b => b.SupplierBillNo).HasMaxLength(PurchaseBill.SupplierBillNoMaxLength).IsRequired();
        builder.Property(b => b.SupplierBillKey).HasMaxLength(PurchaseBill.SupplierBillNoMaxLength).IsRequired();
        builder.Property(b => b.Number).HasMaxLength(40);
        builder.Property(b => b.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(b => b.Status).HasMaxLength(15).IsRequired().HasDefaultValue(BillStatuses.Draft).HasSentinel(BillStatuses.Draft);
        builder.Property(b => b.InterState).HasDefaultValue(false);
        builder.Property(b => b.TaxTreatment).HasMaxLength(15).IsRequired().HasDefaultValue(TaxTreatments.Charged).HasSentinel(TaxTreatments.Charged);
        builder.Property(b => b.TaxableAmount).HasPrecision(19, 4);
        builder.Property(b => b.TaxAmount).HasPrecision(19, 4);
        builder.Property(b => b.RoundOff).HasPrecision(19, 4);
        builder.Property(b => b.TotalAmount).HasPrecision(19, 4);
        builder.Property(b => b.TaxOverridden).HasDefaultValue(false);
        builder.Property(b => b.RateVersionIds).HasDefaultValueSql("'{}'::uuid[]");
        builder.Property(b => b.AttachmentCount).HasDefaultValue(0);
        builder.Property(b => b.Note).HasMaxLength(PurchaseBill.NoteMaxLength);
        builder.Property(b => b.ApprovalType).HasMaxLength(40);
        builder.Property(b => b.ApprovedBy).HasMaxLength(100);
        builder.Property(b => b.PostedBy).HasMaxLength(100);
        builder.Property(b => b.RejectionReason).HasMaxLength(PurchaseBill.TextMaxLength);
        builder.Property(b => b.AccountingStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(BillAccountingStatuses.NotRequired).HasSentinel(BillAccountingStatuses.NotRequired);
        builder.Property(b => b.JournalNumber).HasMaxLength(40);
        builder.Property(b => b.AccountingMessage).HasMaxLength(PurchaseBill.MessageMaxLength);
        builder.Property(b => b.StockStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(BillStockStatuses.NotRequired).HasSentinel(BillStockStatuses.NotRequired);
        builder.Property(b => b.StockDocumentNumber).HasMaxLength(40);
        builder.Property(b => b.CreatedAt).IsRequired();
        builder.Property(b => b.CreatedBy).HasMaxLength(100);
        builder.Property(b => b.ModifiedBy).HasMaxLength(100);
        builder.Property(b => b.RowVersion).IsRowVersion();
        builder.Ignore(b => b.HasStockLines);
        builder.Ignore(b => b.IsDraft);

        // Draft lines are replaced on every save: a line removed from the collection is deleted (orphan; guarded by the trigger).
        builder.HasMany(b => b.Lines).WithOne().HasForeignKey(l => l.BillId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(b => b.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(b => b.OrganizationUnitId).HasDatabaseName("ix_purchase_bills_unit_id");
        builder.HasIndex(b => new { b.OrganizationId, b.BillDate }).IsDescending(false, true).HasDatabaseName("ix_purchase_bills_org_date");
        builder.HasIndex(b => b.PartyId).HasDatabaseName("ix_purchase_bills_party_id");
        builder.HasIndex(b => new { b.OrganizationId, b.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_purchase_bills_number");
        builder.HasIndex(b => new { b.OrganizationId, b.PartyId, b.YearId, b.SupplierBillKey }).IsUnique()
            .HasFilter("status NOT IN ('Cancelled','Rejected')").HasDatabaseName("ux_purchase_bills_supplier_no");
        builder.HasIndex(b => b.ApprovalSubmissionId).HasDatabaseName("ix_purchase_bills_approval_submission_id");
    }
}

/// <summary>Bill lines (§12.4).</summary>
internal sealed class PurchaseBillLineConfiguration : IEntityTypeConfiguration<PurchaseBillLine>
{
    public void Configure(EntityTypeBuilder<PurchaseBillLine> builder)
    {
        builder.ToTable("purchase_bill_lines", t =>
        {
            t.HasCheckConstraint("ck_purchase_bill_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_purchase_bill_lines_kind", "line_kind IN ('Metal','Jewellery','Stone','Service')");
            t.HasCheckConstraint("ck_purchase_bill_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
            t.HasCheckConstraint("ck_purchase_bill_lines_weights",
                "(gross_weight IS NULL OR gross_weight >= 0) AND (stone_weight IS NULL OR stone_weight >= 0) AND (net_weight IS NULL OR net_weight >= 0) AND (fine_weight IS NULL OR fine_weight >= 0)");
            t.HasCheckConstraint("ck_purchase_bill_lines_stock",
                "(line_kind IN ('Metal','Jewellery') AND purity_id IS NOT NULL AND purity_percent IS NOT NULL AND gross_weight > 0 AND fine_weight > 0)"
                + " OR (line_kind IN ('Stone','Service') AND gross_weight IS NULL AND stone_weight IS NULL AND net_weight IS NULL AND fine_weight IS NULL)");
            t.HasCheckConstraint("ck_purchase_bill_lines_amount", "amount > 0");
            t.HasCheckConstraint("ck_purchase_bill_lines_tax",
                "cgst_amount >= 0 AND sgst_amount >= 0 AND utgst_amount >= 0 AND igst_amount >= 0 AND cess_amount >= 0 AND tax_amount >= 0");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.LineKind).HasMaxLength(10).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.Description).HasMaxLength(PurchaseBillLine.DescriptionMaxLength).IsRequired();
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.StoneWeight).HasPrecision(12, 3);
        builder.Property(l => l.NetWeight).HasPrecision(12, 3);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3);
        builder.Property(l => l.Amount).HasPrecision(19, 4);
        builder.Property(l => l.HsnCode).HasMaxLength(10);
        builder.Property(l => l.TaxCode).HasMaxLength(20);
        builder.Property(l => l.TaxRatePercent).HasPrecision(7, 4);
        builder.Property(l => l.CgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.SgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.UtgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.IgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.CessAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.TaxAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.LotNumber).HasMaxLength(40);
        builder.HasIndex(l => new { l.BillId, l.LineNo }).IsUnique().HasDatabaseName("ux_purchase_bill_lines_no");
    }
}

/// <summary>
/// A gapless document number sequence row (§14.5, was <c>purchase_bill_sequences</c>): read and written only by raw SQL (row lock
/// inside the posting transaction). <see cref="DocumentType"/> is <c>PurchaseBill</c>, <c>SupplierPayment</c>, <c>PurchaseReturn</c>, <c>JobOrder</c>, <c>MetalIssue</c>, <c>MetalReturn</c> or <c>JobReceipt</c>.
/// </summary>
internal sealed class DocumentSequence
{
    public Guid OrganizationId { get; set; }

    public string DocumentType { get; set; } = string.Empty;

    public Guid ScopeUnitId { get; set; }

    public Guid YearId { get; set; }

    public long NextValue { get; set; }
}

internal sealed class DocumentSequenceConfiguration : IEntityTypeConfiguration<DocumentSequence>
{
    public void Configure(EntityTypeBuilder<DocumentSequence> builder)
    {
        builder.ToTable("document_sequences", t =>
        {
            t.HasCheckConstraint("ck_document_sequences_next", "next_value > 0");
            t.HasCheckConstraint("ck_document_sequences_type", "document_type IN ('PurchaseBill','SupplierPayment','PurchaseReturn','JobOrder','MetalIssue','MetalReturn','JobReceipt','MetalSettlement')");
        });
        builder.HasKey(s => new { s.OrganizationId, s.DocumentType, s.ScopeUnitId, s.YearId }).HasName("pk_document_sequences");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_document_sequences_organizations_organization_id");
        builder.Property(s => s.DocumentType).HasMaxLength(20).IsRequired().HasDefaultValue(DocumentTypes.PurchaseBill).HasSentinel(string.Empty);
        builder.Property(s => s.NextValue).HasDefaultValue(1L).HasSentinel(0L);
    }
}

/// <summary>Accounting events of posted bills, payments and returns and the Engine's answers (§12.5, §14.5): exactly one owner per row.</summary>
internal sealed class PurchaseAccountingEventConfiguration : IEntityTypeConfiguration<PurchaseAccountingEvent>
{
    public void Configure(EntityTypeBuilder<PurchaseAccountingEvent> builder)
    {
        builder.ToTable("purchase_accounting_events", t =>
        {
            t.HasCheckConstraint("ck_purchase_accounting_events_status", "status IN ('Pending','Posted','Failed')");
            t.HasCheckConstraint("ck_purchase_accounting_events_owner", "num_nonnulls(bill_id, payment_id, return_id, metal_document_id, job_receipt_id, settlement_id) = 1");
        });
        builder.HasKey(e => e.EventId);
        builder.Property(e => e.EventId).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseBill>().WithMany().HasForeignKey(e => e.BillId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierPayment>().WithMany().HasForeignKey(e => e.PaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseReturn>().WithMany().HasForeignKey(e => e.ReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<KarigarMetalDocument>().WithMany().HasForeignKey(e => e.MetalDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JobReceipt>().WithMany().HasForeignKey(e => e.JobReceiptId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MetalSettlement>().WithMany().HasForeignKey(e => e.SettlementId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.EventCode).HasMaxLength(60).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(10).IsRequired().HasDefaultValue(BillAccountingStatuses.Pending).HasSentinel(BillAccountingStatuses.Pending);
        builder.Property(e => e.JournalNumber).HasMaxLength(40);
        builder.Property(e => e.ReasonCode).HasMaxLength(60);
        builder.Property(e => e.Message).HasMaxLength(PurchaseBill.MessageMaxLength);
        builder.HasIndex(e => e.BillId).HasDatabaseName("ix_purchase_accounting_events_bill_id");
        builder.HasIndex(e => e.PaymentId).HasDatabaseName("ix_purchase_accounting_events_payment_id");
        builder.HasIndex(e => e.ReturnId).HasDatabaseName("ix_purchase_accounting_events_return_id");
        builder.HasIndex(e => e.MetalDocumentId).HasDatabaseName("ix_purchase_accounting_events_metal_document_id");
        builder.HasIndex(e => e.JobReceiptId).HasDatabaseName("ix_purchase_accounting_events_job_receipt_id");
        builder.HasIndex(e => e.SettlementId).HasDatabaseName("ix_purchase_accounting_events_settlement_id");
    }
}

/// <summary>Supplier payments (§14.2); the guard trigger lives in the migration.</summary>
internal sealed class SupplierPaymentConfiguration : IEntityTypeConfiguration<SupplierPayment>
{
    public void Configure(EntityTypeBuilder<SupplierPayment> builder)
    {
        builder.ToTable("supplier_payments", t =>
        {
            t.HasCheckConstraint("ck_supplier_payments_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
            t.HasCheckConstraint("ck_supplier_payments_mode", "mode IN ('BankTransfer','Cheque','Cash','Upi')");
            t.HasCheckConstraint("ck_supplier_payments_mode_kind", "bank_account_kind IN ('Bank','Cash') AND (mode = 'Cash') = (bank_account_kind = 'Cash')");
            t.HasCheckConstraint("ck_supplier_payments_cheque", "mode <> 'Cheque' OR (instrument_no IS NOT NULL AND instrument_date IS NOT NULL)");
            t.HasCheckConstraint("ck_supplier_payments_amounts", "paid_amount >= 0 AND discount_amount >= 0 AND allocated_amount >= 0 AND advance_amount >= 0");
            t.HasCheckConstraint("ck_supplier_payments_totals",
                "allocated_amount = paid_amount - advance_amount + discount_amount AND paid_amount + discount_amount > 0");
            t.HasCheckConstraint("ck_supplier_payments_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(p => p.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(p => p.PartyCode).HasMaxLength(30).IsRequired();
        builder.Property(p => p.Number).HasMaxLength(40);
        builder.Property(p => p.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(p => p.Status).HasMaxLength(15).IsRequired().HasDefaultValue(BillStatuses.Draft).HasSentinel(BillStatuses.Draft);
        builder.Property(p => p.Mode).HasMaxLength(15).IsRequired();
        builder.Property(p => p.BankAccountName).HasMaxLength(200).IsRequired();
        builder.Property(p => p.BankAccountKind).HasMaxLength(10).IsRequired();
        builder.Property(p => p.InstrumentNo).HasMaxLength(SupplierPayment.InstrumentNoMaxLength);
        builder.Property(p => p.PaidAmount).HasPrecision(19, 4);
        builder.Property(p => p.DiscountAmount).HasPrecision(19, 4);
        builder.Property(p => p.AllocatedAmount).HasPrecision(19, 4);
        builder.Property(p => p.AdvanceAmount).HasPrecision(19, 4);
        builder.Property(p => p.Note).HasMaxLength(SupplierPayment.NoteMaxLength);
        builder.Property(p => p.ApprovedBy).HasMaxLength(100);
        builder.Property(p => p.PostedBy).HasMaxLength(100);
        builder.Property(p => p.RejectionReason).HasMaxLength(PurchaseBill.TextMaxLength);
        builder.Property(p => p.AccountingStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(BillAccountingStatuses.NotRequired).HasSentinel(BillAccountingStatuses.NotRequired);
        builder.Property(p => p.JournalNumber).HasMaxLength(40);
        builder.Property(p => p.AccountingMessage).HasMaxLength(PurchaseBill.MessageMaxLength);
        builder.Property(p => p.CreatedAt).IsRequired();
        builder.Property(p => p.CreatedBy).HasMaxLength(100);
        builder.Property(p => p.ModifiedBy).HasMaxLength(100);
        builder.Property(p => p.RowVersion).IsRowVersion();

        // Draft allocations are replaced on every save (orphans deleted; guarded by the trigger).
        builder.HasMany(p => p.Allocations).WithOne().HasForeignKey(a => a.PaymentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Allocations).HasField("allocations").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(p => p.OrganizationUnitId).HasDatabaseName("ix_supplier_payments_unit_id");
        builder.HasIndex(p => new { p.OrganizationId, p.PaymentDate }).IsDescending(false, true).HasDatabaseName("ix_supplier_payments_org_date");
        builder.HasIndex(p => new { p.OrganizationId, p.PartyId, p.PaymentDate }).HasDatabaseName("ix_supplier_payments_party_date");
        builder.HasIndex(p => new { p.OrganizationId, p.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_supplier_payments_number");
        builder.HasIndex(p => p.ApprovalSubmissionId).HasDatabaseName("ix_supplier_payments_approval_submission_id");
    }
}

/// <summary>Allocation lines of supplier payments (§14.3).</summary>
internal sealed class SupplierPaymentAllocationConfiguration : IEntityTypeConfiguration<SupplierPaymentAllocation>
{
    public void Configure(EntityTypeBuilder<SupplierPaymentAllocation> builder)
    {
        builder.ToTable("supplier_payment_allocations", t =>
        {
            t.HasCheckConstraint("ck_supplier_payment_allocations_no", "line_no > 0");
            t.HasCheckConstraint("ck_supplier_payment_allocations_amounts",
                "amount >= 0 AND discount_amount >= 0 AND outstanding_amount > 0 AND amount + discount_amount > 0 AND amount + discount_amount <= outstanding_amount");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.DocumentRef).HasMaxLength(SupplierPaymentAllocation.DocumentRefMaxLength).IsRequired();
        builder.Property(a => a.OutstandingAmount).HasPrecision(19, 4);
        builder.Property(a => a.DiscountAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(a => a.DiscountOverridden).HasDefaultValue(false);
        builder.Property(a => a.Amount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Ignore(a => a.Settled);
        builder.HasIndex(a => new { a.PaymentId, a.DocumentRef }).IsUnique().HasDatabaseName("ux_supplier_payment_allocations_ref");
        builder.HasIndex(a => new { a.PaymentId, a.LineNo }).IsUnique().HasDatabaseName("ux_supplier_payment_allocations_no");
    }
}

/// <summary>Purchase returns / debit notes (§14.4); the guard trigger lives in the migration.</summary>
internal sealed class PurchaseReturnConfiguration : IEntityTypeConfiguration<PurchaseReturn>
{
    public void Configure(EntityTypeBuilder<PurchaseReturn> builder)
    {
        builder.ToTable("purchase_returns", t =>
        {
            t.HasCheckConstraint("ck_purchase_returns_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
            t.HasCheckConstraint("ck_purchase_returns_tax_treatment", "tax_treatment IN ('Charged','NotCharged')");
            t.HasCheckConstraint("ck_purchase_returns_amounts", "taxable_amount >= 0 AND tax_amount >= 0 AND total_amount >= 0");
            t.HasCheckConstraint("ck_purchase_returns_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
            t.HasCheckConstraint("ck_purchase_returns_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<PurchasingOrganization>().WithMany().HasForeignKey(r => r.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PurchaseBill>().WithMany().HasForeignKey(r => r.BillId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.BillNumber).HasMaxLength(40).IsRequired();
        builder.Property(r => r.PartyName).HasMaxLength(200).IsRequired();
        builder.Property(r => r.PartyCode).HasMaxLength(30).IsRequired();
        builder.Property(r => r.PartyGstin).HasMaxLength(15);
        builder.Property(r => r.PartyStateCode).HasMaxLength(2);
        builder.Property(r => r.PartyRegistrationType).HasMaxLength(20);
        builder.Property(r => r.PartyAddress).HasMaxLength(600);
        builder.Property(r => r.Number).HasMaxLength(40);
        builder.Property(r => r.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(15).IsRequired().HasDefaultValue(BillStatuses.Draft).HasSentinel(BillStatuses.Draft);
        builder.Property(r => r.Reason).HasMaxLength(PurchaseReturn.ReasonMaxLength).IsRequired();
        builder.Property(r => r.InterState).HasDefaultValue(false);
        builder.Property(r => r.TaxTreatment).HasMaxLength(15).IsRequired().HasDefaultValue(TaxTreatments.Charged).HasSentinel(TaxTreatments.Charged);
        builder.Property(r => r.TaxableAmount).HasPrecision(19, 4);
        builder.Property(r => r.TaxAmount).HasPrecision(19, 4);
        builder.Property(r => r.RoundOff).HasPrecision(19, 4);
        builder.Property(r => r.TotalAmount).HasPrecision(19, 4);
        builder.Property(r => r.StockValue).HasPrecision(19, 4);
        builder.Property(r => r.ApprovedBy).HasMaxLength(100);
        builder.Property(r => r.PostedBy).HasMaxLength(100);
        builder.Property(r => r.RejectionReason).HasMaxLength(PurchaseBill.TextMaxLength);
        builder.Property(r => r.AccountingStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(BillAccountingStatuses.NotRequired).HasSentinel(BillAccountingStatuses.NotRequired);
        builder.Property(r => r.JournalNumber).HasMaxLength(40);
        builder.Property(r => r.AccountingMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(r => r.StockStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(ReturnStockStatuses.NotRequired).HasSentinel(ReturnStockStatuses.NotRequired);
        builder.Property(r => r.StockDocumentNumber).HasMaxLength(40);
        builder.Property(r => r.StockMessage).HasMaxLength(PurchaseReturn.MessageMaxLength);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Property(r => r.ModifiedBy).HasMaxLength(100);
        builder.Property(r => r.RowVersion).IsRowVersion();
        builder.Ignore(r => r.HasStockLines);

        // Draft lines are replaced on every save (orphans deleted; guarded by the trigger).
        builder.HasMany(r => r.Lines).WithOne().HasForeignKey(l => l.ReturnId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(r => r.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(r => r.OrganizationUnitId).HasDatabaseName("ix_purchase_returns_unit_id");
        builder.HasIndex(r => r.BillId).HasDatabaseName("ix_purchase_returns_bill_id");
        builder.HasIndex(r => new { r.OrganizationId, r.ReturnDate }).IsDescending(false, true).HasDatabaseName("ix_purchase_returns_org_date");
        builder.HasIndex(r => new { r.OrganizationId, r.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_purchase_returns_number");
        builder.HasIndex(r => r.ApprovalSubmissionId).HasDatabaseName("ix_purchase_returns_approval_submission_id");
    }
}

/// <summary>Return lines (§14.4).</summary>
internal sealed class PurchaseReturnLineConfiguration : IEntityTypeConfiguration<PurchaseReturnLine>
{
    public void Configure(EntityTypeBuilder<PurchaseReturnLine> builder)
    {
        builder.ToTable("purchase_return_lines", t =>
        {
            t.HasCheckConstraint("ck_purchase_return_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_purchase_return_lines_kind", "line_kind IN ('Metal','Jewellery','Stone','Service')");
            t.HasCheckConstraint("ck_purchase_return_lines_stock",
                "((line_kind IN ('Metal','Jewellery') AND gross_weight > 0 AND net_weight > 0 AND net_weight <= gross_weight AND fine_weight > 0)"
                + " OR (line_kind IN ('Stone','Service') AND gross_weight IS NULL AND net_weight IS NULL AND fine_weight IS NULL AND lot_id IS NULL AND cardinality(piece_ids) = 0))"
                + " AND (lot_id IS NULL OR cardinality(piece_ids) = 0)");
            t.HasCheckConstraint("ck_purchase_return_lines_amount", "amount > 0");
            t.HasCheckConstraint("ck_purchase_return_lines_tax",
                "cgst_amount >= 0 AND sgst_amount >= 0 AND utgst_amount >= 0 AND igst_amount >= 0 AND cess_amount >= 0 AND tax_amount >= 0");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.HasOne<PurchaseBillLine>().WithMany().HasForeignKey(l => l.BillLineId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.LineKind).HasMaxLength(10).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PieceIds).HasDefaultValueSql("'{}'::uuid[]");
        builder.Property(l => l.TagNumbers).HasColumnType("varchar(40)[]").HasDefaultValueSql("'{}'::varchar(40)[]");
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.NetWeight).HasPrecision(12, 3);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3);
        builder.Property(l => l.Amount).HasPrecision(19, 4);
        builder.Property(l => l.CgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.SgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.UtgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.IgstAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.CessAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.TaxAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.StockValue).HasPrecision(19, 4);
        builder.HasIndex(l => new { l.ReturnId, l.LineNo }).IsUnique().HasDatabaseName("ux_purchase_return_lines_no");
        builder.HasIndex(l => l.BillLineId).HasDatabaseName("ix_purchase_return_lines_bill_line_id");
    }
}
