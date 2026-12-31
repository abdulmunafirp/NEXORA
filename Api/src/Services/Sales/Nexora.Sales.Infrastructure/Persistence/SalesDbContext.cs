using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Sales.Application;
using Nexora.Sales.Domain.Invoices;
using Nexora.Sales.Domain.OldGold;
using Nexora.Sales.Domain.Orders;
using Nexora.Sales.Domain.Organizations;
using Nexora.Sales.Domain.Receipts;
using Nexora.Sales.Domain.Returns;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Sales.Infrastructure.Persistence;

/// <summary>
/// Database of the Sales service (<c>nexora_sales</c>, schema <c>sales</c>; Phase4_Database_Design.md §18). The service connects as
/// <see cref="RuntimeRole"/>; migrations run as the owner. Orders are branch-scoped (data-scope query filters).
/// </summary>
public sealed class SalesDbContext(DbContextOptions<SalesDbContext> options, IDataScope dataScope) : DbContext(options), IDataScopedDbContext
{
    public const string Schema = "sales";
    public const string WolverineSchema = "wolverine";
    public const string RuntimeRole = "nexora_sales_app";

    public DbSet<SalesOrganization> Organizations => Set<SalesOrganization>();

    public DbSet<SalesOrder> Orders => Set<SalesOrder>();

    public DbSet<SalesOrderLine> OrderLines => Set<SalesOrderLine>();

    public DbSet<SalesOrderRateLock> RateLocks => Set<SalesOrderRateLock>();

    public DbSet<SalesOrderAdvance> Advances => Set<SalesOrderAdvance>();

    public DbSet<SalesAccountingEvent> AccountingEvents => Set<SalesAccountingEvent>();

    public DbSet<SalesInvoice> Invoices => Set<SalesInvoice>();

    public DbSet<SalesInvoiceLine> InvoiceLines => Set<SalesInvoiceLine>();

    public DbSet<SalesInvoiceTender> InvoiceTenders => Set<SalesInvoiceTender>();

    public DbSet<CustomerReceipt> Receipts => Set<CustomerReceipt>();

    public DbSet<CustomerReceiptAllocation> ReceiptAllocations => Set<CustomerReceiptAllocation>();

    public DbSet<CustomerRefund> Refunds => Set<CustomerRefund>();

    public DbSet<CustomerRefundAllocation> RefundAllocations => Set<CustomerRefundAllocation>();

    public DbSet<SalesReturn> Returns => Set<SalesReturn>();

    public DbSet<SalesReturnLine> ReturnLines => Set<SalesReturnLine>();

    public DbSet<SalesReturnTender> ReturnTenders => Set<SalesReturnTender>();

    public DbSet<OldGoldReceipt> OldGoldReceipts => Set<OldGoldReceipt>();

    public DbSet<OldGoldReceiptLine> OldGoldReceiptLines => Set<OldGoldReceiptLine>();

    public DbSet<OldGoldReturn> OldGoldReturns => Set<OldGoldReturn>();

    public DbSet<OldGoldReturnLine> OldGoldReturnLines => Set<OldGoldReturnLine>();

    public DbSet<CustomerMetalBalance> CustomerMetalBalances => Set<CustomerMetalBalance>();

    public DbSet<CustomerMetalLedgerEntry> CustomerMetalLedger => Set<CustomerMetalLedgerEntry>();

    internal DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();

    public DataScopeFilterValues DataScopeFilter { get; } = new(dataScope);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SalesDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);

        // Last: every scoped entity (orders) gets the data-scope filter.
        modelBuilder.ApplyNexoraDataScopeFilters(this);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class SalesDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SalesDbContext>
{
    public SalesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SalesDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_sales", typeof(SalesDbContext).Assembly.GetName().Name!);
        return new SalesDbContext(options.Options, new DataScopeState());
    }
}

internal sealed class SalesOrganizationConfiguration : IEntityTypeConfiguration<SalesOrganization>
{
    public void Configure(EntityTypeBuilder<SalesOrganization> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Code).HasMaxLength(SalesOrganization.CodeMaxLength).IsRequired();
        builder.Property(o => o.Name).HasMaxLength(SalesOrganization.NameMaxLength).IsRequired();
        builder.Property(o => o.BaseCurrencyCode).HasColumnType("char(3)");
        builder.Property(o => o.Path).HasMaxLength(SalesOrganization.PathMaxLength);
        builder.Property(o => o.IsFinancialEntity).HasDefaultValue(false);
        builder.Property(o => o.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(o => o.LastEventAt).IsRequired();
        builder.HasIndex(o => o.Path).HasOperators("varchar_pattern_ops");
    }
}

/// <summary>Sales orders (§18.3, C8a columns); the guard trigger lives in the migration.</summary>
internal sealed class SalesOrderConfiguration : IEntityTypeConfiguration<SalesOrder>
{
    public void Configure(EntityTypeBuilder<SalesOrder> builder)
    {
        builder.ToTable("sales_orders", t =>
        {
            t.HasCheckConstraint("ck_sales_orders_type", "order_type IN ('Custom','StockReservation','Repair')");
            t.HasCheckConstraint("ck_sales_orders_dates", "promised_date >= booking_date");
            t.HasCheckConstraint("ck_sales_orders_karigar", "karigar_id IS NULL OR order_type = 'Custom'");
            t.HasCheckConstraint("ck_sales_orders_rate_option",
                "(order_type = 'Repair' AND rate_option = 'NotApplicable') OR (order_type <> 'Repair' AND rate_option IN ('Fixed','Unfixed'))");
            t.HasCheckConstraint("ck_sales_orders_status",
                "status IN ('Draft','Confirmed','InProduction','Ready','PartlyInvoiced','Invoiced','CancelPending','Cancelled')");
            t.HasCheckConstraint("ck_sales_orders_amounts", "est_taxable >= 0 AND est_tax >= 0 AND est_total >= 0 AND suggested_advance >= 0");
            t.HasCheckConstraint("ck_sales_orders_cancel_split", "refund_amount >= 0 AND forfeit_amount >= 0 AND advance_held >= 0");
            t.HasCheckConstraint("ck_sales_orders_job_order_status", "job_order_status IN ('NotRequired','Pending','Created','Open','Completed','Cancelled','Failed')");
            t.HasCheckConstraint("ck_sales_orders_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
        });
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(o => o.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(o => o.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(o => o.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(o => o.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(o => o.CustomerCode).HasMaxLength(30).IsRequired();
        builder.Property(o => o.CustomerGstin).HasMaxLength(15);
        builder.Property(o => o.CustomerStateCode).HasMaxLength(2);
        builder.Property(o => o.CustomerRegistrationType).HasMaxLength(20);
        builder.Property(o => o.OrderType).HasMaxLength(20).IsRequired();
        builder.Property(o => o.KarigarName).HasMaxLength(200);
        builder.Property(o => o.KarigarCode).HasMaxLength(30);
        builder.Property(o => o.RateOption).HasMaxLength(15).IsRequired();
        builder.Property(o => o.Number).HasMaxLength(40);
        builder.Property(o => o.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(o => o.Status).HasMaxLength(15).IsRequired().HasDefaultValue(SalesOrderStatuses.Draft).HasSentinel(SalesOrderStatuses.Draft);
        builder.Property(o => o.EstTaxable).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(o => o.EstTax).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(o => o.EstTotal).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(o => o.SuggestedAdvance).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(o => o.InterState).HasDefaultValue(false);
        builder.Property(o => o.RateVersionIds).HasDefaultValueSql("'{}'::uuid[]");
        builder.Property(o => o.Note).HasMaxLength(SalesOrder.NoteMaxLength);
        builder.Property(o => o.ConfirmedBy).HasMaxLength(100);
        builder.Property(o => o.ReadyBy).HasMaxLength(100);
        builder.Property(o => o.CancelledBy).HasMaxLength(100);
        builder.Property(o => o.CancelReason).HasMaxLength(SalesOrder.ReasonMaxLength);
        builder.Property(o => o.CreatedAt).IsRequired();
        builder.Property(o => o.CreatedBy).HasMaxLength(100);
        builder.Property(o => o.ModifiedBy).HasMaxLength(100);
        builder.Property(o => o.RowVersion).IsRowVersion();
        builder.Property(o => o.SnapshotVersion).HasDefaultValue(0L);
        builder.Ignore(o => o.IsDraft);
        builder.Property(o => o.AdvanceHeld).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(o => o.JobOrderStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesJobOrderStatuses.NotRequired).HasSentinel(SalesJobOrderStatuses.NotRequired);
        builder.Property(o => o.JobOrderNumber).HasMaxLength(40);
        builder.Property(o => o.JobOrderMessage).HasMaxLength(SalesOrderAdvance.MessageMaxLength);
        builder.Property(o => o.RefundAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(o => o.ForfeitAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(o => o.RefundMode).HasMaxLength(15);
        builder.Property(o => o.RefundBankAccountName).HasMaxLength(200);
        builder.Property(o => o.PreviousStatus).HasMaxLength(15);
        builder.Property(o => o.RejectionReason).HasMaxLength(SalesOrder.ReasonMaxLength);
        builder.Property(o => o.AccountingStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesAccountingStatuses.NotRequired).HasSentinel(SalesAccountingStatuses.NotRequired);
        builder.Property(o => o.JournalNumber).HasMaxLength(40);
        builder.Property(o => o.AccountingMessage).HasMaxLength(SalesOrderAdvance.MessageMaxLength);
        builder.Ignore(o => o.NeedsJobOrder);
        builder.Ignore(o => o.IsOpenConfirmed);
        builder.HasMany(o => o.Advances).WithOne().HasForeignKey(a => a.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(o => o.Advances).HasField("advances").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(o => o.ApprovalSubmissionId).HasDatabaseName("ix_sales_orders_approval_submission_id");

        // Draft lines keep their ids (design photos); a line removed from the collection is deleted (guarded by the trigger).
        builder.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(o => o.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(o => o.RateLocks).WithOne().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(o => o.RateLocks).HasField("rateLocks").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(o => o.OrganizationUnitId).HasDatabaseName("ix_sales_orders_unit_id");
        builder.HasIndex(o => new { o.OrganizationId, o.BookingDate }).IsDescending(false, true).HasDatabaseName("ix_sales_orders_org_date");
        builder.HasIndex(o => new { o.OrganizationId, o.CustomerId }).HasDatabaseName("ix_sales_orders_customer");
        builder.HasIndex(o => new { o.OrganizationId, o.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_sales_orders_number");
    }
}

/// <summary>
/// Order lines (§18.4). <c>ux_sales_order_lines_no</c> (<c>order_id</c>, <c>line_no</c>) is a DEFERRABLE constraint created in the migration:
/// a draft save renumbers the lines it keeps.
/// </summary>
internal sealed class SalesOrderLineConfiguration : IEntityTypeConfiguration<SalesOrderLine>
{
    public void Configure(EntityTypeBuilder<SalesOrderLine> builder)
    {
        builder.ToTable("sales_order_lines", t =>
        {
            t.HasCheckConstraint("ck_sales_order_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_sales_order_lines_kind", "category_kind IN ('Jewellery','Metal','Service')");
            t.HasCheckConstraint("ck_sales_order_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
            t.HasCheckConstraint("ck_sales_order_lines_weights",
                "(est_gross_weight IS NULL OR est_gross_weight >= 0) AND (est_net_weight IS NULL OR est_net_weight >= 0) AND (est_fine_weight IS NULL OR est_fine_weight >= 0)"
                + " AND (est_gross_weight IS NULL OR est_net_weight IS NULL OR est_net_weight <= est_gross_weight)");
            t.HasCheckConstraint("ck_sales_order_lines_pieces", "pieces > 0");
            t.HasCheckConstraint("ck_sales_order_lines_making",
                "(making_basis IS NULL OR making_basis IN ('PerGram','Fixed','PercentOfMetal')) AND (making_value IS NULL OR making_value >= 0)"
                + " AND (default_making_value IS NULL OR default_making_value >= 0)");
            t.HasCheckConstraint("ck_sales_order_lines_wastage",
                "(wastage_percent IS NULL OR (wastage_percent >= 0 AND wastage_percent <= 30)) AND (default_wastage_percent IS NULL OR (default_wastage_percent >= 0 AND default_wastage_percent <= 30))");
            t.HasCheckConstraint("ck_sales_order_lines_service", "service_charge IS NULL OR service_charge > 0");
            t.HasCheckConstraint("ck_sales_order_lines_amounts",
                "hallmark_charge >= 0 AND est_stone_value >= 0 AND est_metal_value >= 0 AND est_value_addition >= 0 AND est_making >= 0 AND est_hallmarking >= 0"
                + " AND est_line_value >= 0 AND est_tax >= 0");
            t.HasCheckConstraint("ck_sales_order_lines_photos", "photo_count >= 0");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Description).HasMaxLength(SalesOrder.DescriptionMaxLength).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.CategoryKind).HasMaxLength(15).IsRequired();
        builder.Property(l => l.PurityCode).HasMaxLength(20);
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.EstGrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.EstNetWeight).HasPrecision(12, 3);
        builder.Property(l => l.EstFineWeight).HasPrecision(12, 3);
        builder.Property(l => l.Pieces).HasDefaultValue(1).HasSentinel(0);
        builder.Property(l => l.MakingBasis).HasMaxLength(15);
        builder.Property(l => l.MakingValue).HasPrecision(19, 4);
        builder.Property(l => l.DefaultMakingValue).HasPrecision(19, 4);
        builder.Property(l => l.WastagePercent).HasPrecision(7, 4);
        builder.Property(l => l.DefaultWastagePercent).HasPrecision(7, 4);
        builder.Property(l => l.HallmarkCharge).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.StoneDetails).HasMaxLength(SalesOrder.StoneDetailsMaxLength);
        builder.Property(l => l.EstStoneValue).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.ServiceCharge).HasPrecision(19, 4);
        builder.Property(l => l.CustomerPiece).HasMaxLength(SalesOrder.CustomerPieceMaxLength);
        builder.Property(l => l.DesignRef).HasMaxLength(SalesOrder.DesignRefMaxLength);
        builder.Property(l => l.TagNo).HasMaxLength(40);
        builder.Property(l => l.HsnCode).HasMaxLength(10);
        builder.Property(l => l.TaxCode).HasMaxLength(20);
        builder.Property(l => l.RatePerGram).HasPrecision(19, 4);
        builder.Property(l => l.EstMetalValue).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.EstValueAddition).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.EstMaking).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.EstHallmarking).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.EstLineValue).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.EstTax).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.PricingOverridden).HasDefaultValue(false);
        builder.Property(l => l.PhotoCount).HasDefaultValue(0);
        builder.HasIndex(l => l.OrderId).HasDatabaseName("ix_sales_order_lines_order_id");
        builder.HasIndex(l => l.InvoicedInvoiceId).HasFilter("invoiced_invoice_id IS NOT NULL").HasDatabaseName("ix_sales_order_lines_invoiced");
    }
}

/// <summary>Rate locks of rate-fixed orders (§18.5): insert-only; C9b: <c>invoiced_weight</c> grows as invoices consume the lock.</summary>
internal sealed class SalesOrderRateLockConfiguration : IEntityTypeConfiguration<SalesOrderRateLock>
{
    public void Configure(EntityTypeBuilder<SalesOrderRateLock> builder)
    {
        builder.ToTable("sales_order_rate_locks", t =>
        {
            t.HasCheckConstraint("ck_sales_order_rate_locks_rate", "rate_per_gram > 0");
            t.HasCheckConstraint("ck_sales_order_rate_locks_weight", "est_net_weight >= 0 AND locked_net_weight >= est_net_weight");
            t.HasCheckConstraint("ck_sales_order_rate_locks_tolerance", "tolerance_percent >= 0 AND tolerance_percent <= 100");
            t.HasCheckConstraint("ck_sales_order_rate_locks_invoiced", "invoiced_weight >= 0 AND invoiced_weight <= locked_net_weight");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.RatePerGram).HasPrecision(19, 4);
        builder.Property(l => l.EstNetWeight).HasPrecision(12, 3);
        builder.Property(l => l.LockedNetWeight).HasPrecision(12, 3);
        builder.Property(l => l.TolerancePercent).HasPrecision(7, 4);
        builder.Property(l => l.InvoicedWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.HasIndex(l => new { l.OrderId, l.PurityId }).IsUnique().HasDatabaseName("ux_sales_order_rate_locks_purity");
    }
}


/// <summary>Booking advances (§18.6, C8b); the guard trigger lives in the migration.</summary>
internal sealed class SalesOrderAdvanceConfiguration : IEntityTypeConfiguration<SalesOrderAdvance>
{
    public void Configure(EntityTypeBuilder<SalesOrderAdvance> builder)
    {
        builder.ToTable("sales_order_advances", t =>
        {
            t.HasCheckConstraint("ck_sales_order_advances_amount", "amount > 0");
            t.HasCheckConstraint("ck_sales_order_advances_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque')");
            t.HasCheckConstraint("ck_sales_order_advances_accounting_status", "accounting_status IN ('Pending','Posted','Failed')");
            t.HasCheckConstraint("ck_sales_order_advances_adjusted", "adjusted_amount >= 0 AND adjusted_amount <= amount");
            t.HasCheckConstraint("ck_sales_order_advances_refunded", "refunded_amount >= 0 AND adjusted_amount + refunded_amount <= amount");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(a => a.Number).HasMaxLength(40).IsRequired();
        builder.Property(a => a.Mode).HasMaxLength(15).IsRequired();
        builder.Property(a => a.BankAccountName).HasMaxLength(200).IsRequired();
        builder.Property(a => a.BankAccountKind).HasMaxLength(10).IsRequired();
        builder.Property(a => a.Amount).HasPrecision(19, 4);
        builder.Property(a => a.Reference).HasMaxLength(SalesOrderAdvance.ReferenceMaxLength);
        builder.Property(a => a.AdjustedAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(a => a.RefundedAmount).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Ignore(a => a.Remaining);
        builder.Property(a => a.AccountingStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesAccountingStatuses.Pending).HasSentinel(SalesAccountingStatuses.Pending);
        builder.Property(a => a.JournalNumber).HasMaxLength(40);
        builder.Property(a => a.AccountingMessage).HasMaxLength(SalesOrderAdvance.MessageMaxLength);
        builder.Property(a => a.CreatedBy).HasMaxLength(100);
        builder.HasIndex(a => a.OrderId).HasDatabaseName("ix_sales_order_advances_order");
        builder.HasIndex(a => new { a.OrganizationId, a.Number }).IsUnique().HasDatabaseName("ux_sales_order_advances_number");
    }
}

/// <summary>Sales invoices (§20.2; C9b: the order invoiced); the guard trigger lives in the migration.</summary>
internal sealed class SalesInvoiceConfiguration : IEntityTypeConfiguration<SalesInvoice>
{
    private const string Money = "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0"
        + " AND service_charges >= 0 AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND utgst >= 0 AND igst >= 0 AND cess >= 0 AND total >= 0";

    public void Configure(EntityTypeBuilder<SalesInvoice> builder)
    {
        builder.ToTable("sales_invoices", t =>
        {
            t.HasCheckConstraint("ck_sales_invoices_status", "status IN ('Draft','PendingApproval','Posted','Cancelled')");
            t.HasCheckConstraint("ck_sales_invoices_walk_in", "NOT is_walk_in OR walk_in_name IS NOT NULL");
            t.HasCheckConstraint("ck_sales_invoices_amounts", Money);
            t.HasCheckConstraint("ck_sales_invoices_total", "total = taxable + cgst + sgst + utgst + igst + cess + round_off AND discount <= making");
            t.HasCheckConstraint("ck_sales_invoices_number", "status NOT IN ('Posted') OR number IS NOT NULL");
            t.HasCheckConstraint("ck_sales_invoices_stock_status", "stock_status IN ('None','Pending','Issued','Failed')");
            t.HasCheckConstraint("ck_sales_invoices_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
            t.HasCheckConstraint("ck_sales_invoices_order", "(order_id IS NULL) = (order_number IS NULL)");
        });
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(i => i.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(i => i.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(i => i.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(i => i.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(i => i.CustomerCode).HasMaxLength(30).IsRequired();
        builder.Property(i => i.IsWalkIn).HasDefaultValue(false);
        builder.Property(i => i.WalkInName).HasMaxLength(SalesInvoice.NameMaxLength);
        builder.Property(i => i.WalkInMobile).HasMaxLength(SalesInvoice.MobileMaxLength);
        builder.Property(i => i.CustomerGstin).HasMaxLength(15);
        builder.Property(i => i.CustomerStateCode).HasMaxLength(2);
        builder.Property(i => i.PlaceOfSupply).HasMaxLength(SalesInvoice.StateCodeLength);
        builder.Property(i => i.CustomerRegistrationType).HasMaxLength(20);
        builder.Property(i => i.Number).HasMaxLength(40);
        builder.Property(i => i.OrderNumber).HasMaxLength(40);
        builder.Property(i => i.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(i => i.Status).HasMaxLength(20).IsRequired().HasDefaultValue(SalesInvoiceStatuses.Draft).HasSentinel(SalesInvoiceStatuses.Draft);
        builder.Property(i => i.InterState).HasDefaultValue(false);
        foreach (var amount in new[]
                 {
                     nameof(SalesInvoice.MetalValue), nameof(SalesInvoice.ValueAddition), nameof(SalesInvoice.Making), nameof(SalesInvoice.Discount), nameof(SalesInvoice.Stones),
                     nameof(SalesInvoice.Hallmarking), nameof(SalesInvoice.ServiceCharges), nameof(SalesInvoice.Taxable), nameof(SalesInvoice.Cgst), nameof(SalesInvoice.Sgst),
                     nameof(SalesInvoice.Utgst), nameof(SalesInvoice.Igst), nameof(SalesInvoice.Cess), nameof(SalesInvoice.RoundOff), nameof(SalesInvoice.Total),
                 })
        {
            builder.Property<decimal>(amount).HasPrecision(19, 4).HasDefaultValue(0m);
        }

        builder.Property(i => i.RateVersionIds).HasDefaultValueSql("'{}'::uuid[]");
        builder.Property(i => i.ApprovalReasons).HasMaxLength(SalesInvoice.ReasonsMaxLength);
        builder.Property(i => i.CreditWarning).HasMaxLength(SalesInvoice.ReasonsMaxLength);
        builder.Property(i => i.RejectionReason).HasMaxLength(SalesInvoice.ReasonMaxLength);
        builder.Property(i => i.SubmittedBy).HasMaxLength(100);
        builder.Property(i => i.PostedBy).HasMaxLength(100);
        builder.Property(i => i.CancelledBy).HasMaxLength(100);
        builder.Property(i => i.StockStatus).HasMaxLength(10).IsRequired().HasDefaultValue(SalesStockStatuses.None).HasSentinel(SalesStockStatuses.None);
        builder.Property(i => i.StockDocumentNumber).HasMaxLength(40);
        builder.Property(i => i.StockMessage).HasMaxLength(SalesInvoice.MessageMaxLength);
        builder.Property(i => i.AccountingStatus).HasMaxLength(15).IsRequired().HasDefaultValue(SalesAccountingStatuses.NotRequired).HasSentinel(SalesAccountingStatuses.NotRequired);
        builder.Property(i => i.JournalNumber).HasMaxLength(40);
        builder.Property(i => i.AccountingMessage).HasMaxLength(SalesInvoice.MessageMaxLength);
        builder.Property(i => i.CreatedAt).IsRequired();
        builder.Property(i => i.CreatedBy).HasMaxLength(100);
        builder.Property(i => i.ModifiedBy).HasMaxLength(100);
        builder.Property(i => i.RowVersion).IsRowVersion();
        builder.Ignore(i => i.IsEditable);

        // Draft lines and tenders are rewritten on every save (DELETE granted; the guards refuse it once posted).
        builder.HasMany(i => i.Lines).WithOne().HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(i => i.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(i => i.Tenders).WithOne().HasForeignKey(t => t.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(i => i.Tenders).HasField("tenders").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(i => i.OrganizationUnitId).HasDatabaseName("ix_sales_invoices_unit_id");
        builder.HasIndex(i => new { i.OrganizationId, i.InvoiceDate }).IsDescending(false, true).HasDatabaseName("ix_sales_invoices_org_date");
        builder.HasIndex(i => new { i.OrganizationId, i.CustomerId }).HasDatabaseName("ix_sales_invoices_customer");
        builder.HasIndex(i => new { i.OrganizationId, i.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_sales_invoices_number");
        builder.HasIndex(i => i.ApprovalSubmissionId).HasDatabaseName("ix_sales_invoices_approval_submission_id");
        builder.HasIndex(i => i.OrderId).HasFilter("order_id IS NOT NULL").HasDatabaseName("ix_sales_invoices_order");
    }
}

/// <summary>
/// Invoice lines (§20.3; C9b: order pieces with their locked part, repair services). <c>ux_sales_invoice_lines_no</c> (<c>invoice_id</c>, <c>line_no</c>) is a DEFERRABLE constraint created in the
/// migration: a draft save rewrites the lines.
/// </summary>
internal sealed class SalesInvoiceLineConfiguration : IEntityTypeConfiguration<SalesInvoiceLine>
{
    public void Configure(EntityTypeBuilder<SalesInvoiceLine> builder)
    {
        builder.ToTable("sales_invoice_lines", t =>
        {
            t.HasCheckConstraint("ck_sales_invoice_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_sales_invoice_lines_kind", "kind IN ('Piece','OrderPiece','Service')");
            t.HasCheckConstraint("ck_sales_invoice_lines_piece", "kind = 'Service' OR (piece_id IS NOT NULL AND tag_no IS NOT NULL)");
            t.HasCheckConstraint("ck_sales_invoice_lines_order", "(kind = 'Piece') = (order_line_id IS NULL)");
            t.HasCheckConstraint("ck_sales_invoice_lines_rate_source", "rate_source IN ('Board','Override','Locked')");
            t.HasCheckConstraint("ck_sales_invoice_lines_locked",
                "(rate_source = 'Locked') = (locked_rate IS NOT NULL) AND (locked_rate IS NULL OR locked_rate > 0) AND locked_weight >= 0 AND locked_weight <= net_weight");
            t.HasCheckConstraint("ck_sales_invoice_lines_weights",
                "gross_weight >= 0 AND stone_weight >= 0 AND net_weight >= 0 AND fine_weight >= 0 AND net_weight <= gross_weight");
            t.HasCheckConstraint("ck_sales_invoice_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
            t.HasCheckConstraint("ck_sales_invoice_lines_making",
                "making_basis IN ('PerGram','Fixed','PercentOfMetal') AND making_value >= 0 AND wastage_percent >= 0 AND wastage_percent <= 30");
            t.HasCheckConstraint("ck_sales_invoice_lines_amounts",
                "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0 AND service_charge >= 0"
                + " AND taxable >= 0 AND tax >= 0 AND line_value >= 0 AND (cost IS NULL OR cost >= 0) AND (rate IS NULL OR rate > 0) AND (board_rate IS NULL OR board_rate > 0)");
            t.HasCheckConstraint("ck_sales_invoice_lines_discount", "discount <= making");
            t.HasCheckConstraint("ck_sales_invoice_lines_old_gold", "old_gold_covered_net >= 0 AND old_gold_covered_net <= net_weight");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Kind).HasMaxLength(15).IsRequired();
        builder.Property(l => l.TagNo).HasMaxLength(40);
        builder.Property(l => l.Huid).HasMaxLength(6);
        builder.Property(l => l.Description).HasMaxLength(SalesOrder.DescriptionMaxLength).IsRequired();
        builder.Property(l => l.CategoryCode).HasMaxLength(30).IsRequired();
        builder.Property(l => l.PurityCode).HasMaxLength(20);
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(l => l.StoneWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(l => l.NetWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(l => l.RateSource).HasMaxLength(10).IsRequired().HasDefaultValue(RateSources.Board).HasSentinel(string.Empty);
        builder.Property(l => l.BoardRate).HasPrecision(19, 4);
        builder.Property(l => l.Rate).HasPrecision(19, 4);
        builder.Property(l => l.WastagePercent).HasPrecision(7, 4);
        builder.Property(l => l.MakingBasis).HasMaxLength(15).IsRequired();
        builder.Property(l => l.MakingValue).HasPrecision(19, 4);
        foreach (var amount in new[]
                 {
                     nameof(SalesInvoiceLine.MetalValue), nameof(SalesInvoiceLine.ValueAddition), nameof(SalesInvoiceLine.Making), nameof(SalesInvoiceLine.Discount),
                     nameof(SalesInvoiceLine.Stones), nameof(SalesInvoiceLine.Hallmarking), nameof(SalesInvoiceLine.ServiceCharge), nameof(SalesInvoiceLine.Taxable),
                     nameof(SalesInvoiceLine.Tax), nameof(SalesInvoiceLine.LineValue),
                 })
        {
            builder.Property<decimal>(amount).HasPrecision(19, 4).HasDefaultValue(0m);
        }

        builder.Property(l => l.TaxCode).HasMaxLength(20);
        builder.Property(l => l.TaxRatePercent).HasPrecision(7, 4).HasDefaultValue(0m);
        builder.Property(l => l.HsnCode).HasMaxLength(10);
        builder.Property(l => l.Cost).HasPrecision(19, 4);
        builder.Property(l => l.LockedRate).HasPrecision(19, 4);
        builder.Property(l => l.LockedWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(l => l.OldGoldCoveredNet).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(l => l.IsPosted).HasDefaultValue(false);
        builder.HasIndex(l => l.InvoiceId).HasDatabaseName("ix_sales_invoice_lines_invoice");
        builder.HasIndex(l => l.OrderLineId).IsUnique().HasFilter("order_line_id IS NOT NULL AND is_posted").HasDatabaseName("ux_sales_invoice_lines_order_line");
        // C10b: a piece is sold once at a time – a returned piece (on a posted sales return) can be sold again. The guard trigger
        // sales.guard_sales_invoice_line() refuses posting a line whose piece is on another posted, unreturned invoice line.
        builder.HasIndex(l => l.PieceId).HasFilter("piece_id IS NOT NULL AND is_posted").HasDatabaseName("ix_sales_invoice_lines_piece");
    }
}

/// <summary>
/// Invoice tenders (§20.4; C9b: <c>Advance</c> with its AR number, <c>Credit</c> with its due date, neither with an account; C14b: <c>OldGold</c>
/// with its metal and fine weight, the carried value released set at posting).
/// </summary>
internal sealed class SalesInvoiceTenderConfiguration : IEntityTypeConfiguration<SalesInvoiceTender>
{
    public void Configure(EntityTypeBuilder<SalesInvoiceTender> builder)
    {
        builder.ToTable("sales_invoice_tenders", t =>
        {
            t.HasCheckConstraint("ck_sales_invoice_tenders_no", "line_no > 0");
            t.HasCheckConstraint("ck_sales_invoice_tenders_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Advance','Credit','OldGold')");
            t.HasCheckConstraint("ck_sales_invoice_tenders_amount", "amount > 0");
            t.HasCheckConstraint("ck_sales_invoice_tenders_account",
                "(mode IN ('Advance','Credit','OldGold')) = (bank_account_id IS NULL)"
                + " AND (bank_account_id IS NULL OR (bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))))");
            t.HasCheckConstraint("ck_sales_invoice_tenders_advance", "(mode = 'Advance') = (advance_number IS NOT NULL)");
            t.HasCheckConstraint("ck_sales_invoice_tenders_credit", "(mode = 'Credit') = (due_date IS NOT NULL)");
            t.HasCheckConstraint("ck_sales_invoice_tenders_old_gold",
                "(mode = 'OldGold') = (old_gold_metal_id IS NOT NULL AND old_gold_fine IS NOT NULL) AND (old_gold_fine IS NULL OR old_gold_fine > 0)"
                + " AND (old_gold_carried IS NULL OR (mode = 'OldGold' AND old_gold_carried >= 0))");
        });
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Mode).HasMaxLength(15).IsRequired();
        builder.Property(t => t.Amount).HasPrecision(19, 4);
        builder.Property(t => t.BankAccountName).HasMaxLength(200);
        builder.Property(t => t.BankAccountKind).HasMaxLength(10);
        builder.Property(t => t.Reference).HasMaxLength(SalesInvoiceTender.ReferenceMaxLength);
        builder.Property(t => t.AdvanceNumber).HasMaxLength(40);
        builder.Property(t => t.OldGoldMetalCode).HasMaxLength(20);
        builder.Property(t => t.OldGoldFine).HasPrecision(12, 3);
        builder.Property(t => t.OldGoldCarried).HasPrecision(19, 4);
        builder.Property(t => t.IsPosted).HasDefaultValue(false);
        builder.HasIndex(t => t.InvoiceId).HasDatabaseName("ix_sales_invoice_tenders_invoice");
    }
}

/// <summary>Accounting events Sales published (§18.7, C8b; §20.6 C9; §22.7 C10a): one owner per row (an advance, a cancelled order, a posted invoice, receipt or refund).</summary>
internal sealed class SalesAccountingEventConfiguration : IEntityTypeConfiguration<SalesAccountingEvent>
{
    public void Configure(EntityTypeBuilder<SalesAccountingEvent> builder)
    {
        builder.ToTable("sales_accounting_events", t =>
        {
            t.HasCheckConstraint("ck_sales_accounting_events_status", "status IN ('Pending','Posted','Failed')");
            t.HasCheckConstraint("ck_sales_accounting_events_owner", "num_nonnulls(advance_id, order_id, invoice_id, receipt_id, refund_id, return_id, old_gold_receipt_id, old_gold_return_id) = 1");
        });
        builder.HasKey(e => e.EventId);
        builder.Property(e => e.EventId).ValueGeneratedNever();
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesOrderAdvance>().WithMany().HasForeignKey(e => e.AdvanceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesOrder>().WithMany().HasForeignKey(e => e.OrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesInvoice>().WithMany().HasForeignKey(e => e.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerReceipt>().WithMany().HasForeignKey(e => e.ReceiptId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerRefund>().WithMany().HasForeignKey(e => e.RefundId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SalesReturn>().WithMany().HasForeignKey(e => e.ReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OldGoldReceipt>().WithMany().HasForeignKey(e => e.OldGoldReceiptId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OldGoldReturn>().WithMany().HasForeignKey(e => e.OldGoldReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.EventCode).HasMaxLength(60).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(10).IsRequired().HasDefaultValue(SalesAccountingStatuses.Pending).HasSentinel(SalesAccountingStatuses.Pending);
        builder.Property(e => e.JournalNumber).HasMaxLength(40);
        builder.Property(e => e.ReasonCode).HasMaxLength(60);
        builder.Property(e => e.Message).HasMaxLength(SalesOrderAdvance.MessageMaxLength);
        builder.HasIndex(e => e.AdvanceId).HasDatabaseName("ix_sales_accounting_events_advance_id");
        builder.HasIndex(e => e.OrderId).HasDatabaseName("ix_sales_accounting_events_order_id");
        builder.HasIndex(e => e.InvoiceId).HasDatabaseName("ix_sales_accounting_events_invoice_id");
        builder.HasIndex(e => e.ReceiptId).HasDatabaseName("ix_sales_accounting_events_receipt_id");
        builder.HasIndex(e => e.RefundId).HasDatabaseName("ix_sales_accounting_events_refund_id");
        builder.HasIndex(e => e.ReturnId).HasDatabaseName("ix_sales_accounting_events_return_id");
        builder.HasIndex(e => e.OldGoldReceiptId).HasDatabaseName("ix_sales_accounting_events_old_gold_receipt_id");
        builder.HasIndex(e => e.OldGoldReturnId).HasDatabaseName("ix_sales_accounting_events_old_gold_return_id");
    }
}

/// <summary>A gapless document number sequence row (§18.7): read and written only by raw SQL (row lock inside the confirming transaction).</summary>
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
            t.HasCheckConstraint("ck_document_sequences_type", "document_type IN ('SalesOrder','SalesAdvance','SalesInvoice','CustomerReceipt','CustomerRefund','SalesReturn','OldGoldReceipt','OldGoldReturn')");
        });
        builder.HasKey(s => new { s.OrganizationId, s.DocumentType, s.ScopeUnitId, s.YearId }).HasName("pk_document_sequences");
        builder.HasOne<SalesOrganization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_document_sequences_organizations_organization_id");
        builder.Property(s => s.DocumentType).HasMaxLength(20).IsRequired().HasDefaultValue(SalesDocumentTypes.SalesOrder).HasSentinel(string.Empty);
        builder.Property(s => s.NextValue).HasDefaultValue(1L).HasSentinel(0L);
    }
}
