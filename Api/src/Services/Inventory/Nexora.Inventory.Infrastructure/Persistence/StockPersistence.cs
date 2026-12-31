using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Infrastructure.Persistence;

// ---- Mappings (Phase4_Database_Design.md §10) ---------------------------------------------------------------------------

/// <summary>Stock documents (§10.2): branch-scoped; guard trigger <c>stock_documents_guard</c>.</summary>
internal sealed class StockDocumentConfiguration : IEntityTypeConfiguration<StockDocument>
{
    public void Configure(EntityTypeBuilder<StockDocument> builder)
    {
        builder.ToTable("stock_documents", t =>
        {
            t.HasCheckConstraint("ck_stock_documents_type", $"document_type IN ({string.Join(",", StockDocumentTypes.All.Select(s => $"'{s}'"))})");
            t.HasCheckConstraint("ck_stock_documents_status", "status IN ('Draft','Submitted','Posted','Dispatched','Received','Rejected','Cancelled','Open','Closed')");
            t.HasCheckConstraint("ck_stock_documents_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
            t.HasCheckConstraint("ck_stock_documents_value", "total_value >= 0");
        });
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(d => d.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.DocumentType).HasMaxLength(20).IsRequired();
        builder.Property(d => d.Number).HasMaxLength(40);
        builder.Property(d => d.DraftRef).HasMaxLength(40).IsRequired();
        builder.Property(d => d.Status).HasMaxLength(20).IsRequired().HasDefaultValue(StockDocumentStatuses.Draft).HasSentinel(StockDocumentStatuses.Draft);
        builder.Property(d => d.Reason).HasMaxLength(StockDocument.TextMaxLength);
        builder.Property(d => d.Note).HasMaxLength(StockDocument.TextMaxLength);
        builder.HasOne<Location>().WithMany().HasForeignKey(d => d.TargetLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(d => d.SourceLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLot>().WithMany().HasForeignKey(d => d.SourceLotId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(d => d.SourceCountId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.TotalValue).HasPrecision(19, 4);
        builder.Property(d => d.ApprovedBy).HasMaxLength(100);
        builder.Property(d => d.ReceivedBy).HasMaxLength(100);
        builder.Property(d => d.PostedBy).HasMaxLength(100);
        builder.Property(d => d.RejectionReason).HasMaxLength(StockDocument.TextMaxLength);
        builder.Property(d => d.AccountingStatus).HasMaxLength(15).IsRequired()
            .HasDefaultValue(StockAccountingStatuses.NotRequired).HasSentinel(StockAccountingStatuses.NotRequired);
        AuditColumns.Map(builder);
        builder.Property(d => d.RowVersion).IsRowVersion();
        builder.HasMany(d => d.Lines).WithOne().HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(d => d.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(d => d.OrganizationUnitId).HasDatabaseName("ix_stock_documents_unit_id");
        builder.HasIndex(d => d.TargetUnitId).HasDatabaseName("ix_stock_documents_target_unit_id");
        builder.HasIndex(d => new { d.OrganizationId, d.DocumentType, d.Number }).IsUnique().HasFilter("number IS NOT NULL").HasDatabaseName("ux_stock_documents_number");
        builder.HasIndex(d => d.SourceLocationId).IsUnique().HasFilter("document_type = 'Count' AND status = 'Open'").HasDatabaseName("ux_stock_documents_open_count");
        builder.HasIndex(d => d.ApprovalSubmissionId).HasDatabaseName("ix_stock_documents_approval_submission_id");
        builder.Ignore(d => d.IsSourced);
        builder.Property(d => d.SourceModule).HasMaxLength(30);
        builder.Property(d => d.SourceDocumentNumber).HasMaxLength(40);
        builder.HasIndex(d => new { d.SourceModule, d.SourceDocumentId }).IsUnique().HasFilter("source_document_id IS NOT NULL").HasDatabaseName("ux_stock_documents_source");
    }
}

internal sealed class StockDocumentLineConfiguration : IEntityTypeConfiguration<StockDocumentLine>
{
    public void Configure(EntityTypeBuilder<StockDocumentLine> builder)
    {
        builder.ToTable("stock_document_lines", t =>
        {
            t.HasCheckConstraint("ck_stock_document_lines_no", "line_no > 0");
            t.HasCheckConstraint("ck_stock_document_lines_direction", "direction IN ('In','Out')");
            t.HasCheckConstraint("ck_stock_document_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
            t.HasCheckConstraint("ck_stock_document_lines_weights",
                "(gross_weight IS NULL OR gross_weight >= 0) AND (stone_weight IS NULL OR stone_weight >= 0) AND (net_weight IS NULL OR net_weight >= 0) AND (fine_weight IS NULL OR fine_weight >= 0) AND (counted_gross_weight IS NULL OR counted_gross_weight >= 0)");
            t.HasCheckConstraint("ck_stock_document_lines_huid", "huid IS NULL OR huid ~ '^[A-Z0-9]{6}$'");
            t.HasCheckConstraint("ck_stock_document_lines_cost",
                "(cost_metal IS NULL OR cost_metal >= 0) AND (cost_making IS NULL OR cost_making >= 0) AND (cost_stone IS NULL OR cost_stone >= 0) AND (cost_hallmark IS NULL OR cost_hallmark >= 0) AND (cost_value IS NULL OR cost_value >= 0)");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Direction).HasMaxLength(3).IsRequired();
        builder.HasOne<StockPiece>().WithMany().HasForeignKey(l => l.PieceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLot>().WithMany().HasForeignKey(l => l.LotId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ItemCategory>().WithMany().HasForeignKey(l => l.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Design>().WithMany().HasForeignKey(l => l.DesignId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(l => l.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purity>().WithMany().HasForeignKey(l => l.PurityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.Description).HasMaxLength(StockPiece.DescriptionMaxLength);
        builder.Property(l => l.StoneDetails).HasMaxLength(StockPiece.StoneDetailsMaxLength);
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.StoneWeight).HasPrecision(12, 3);
        builder.Property(l => l.NetWeight).HasPrecision(12, 3);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3);
        builder.Property(l => l.CountedGrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.Huid).HasMaxLength(6);
        builder.Property(l => l.CostMetal).HasPrecision(19, 4);
        builder.Property(l => l.CostMaking).HasPrecision(19, 4);
        builder.Property(l => l.CostStone).HasPrecision(19, 4);
        builder.Property(l => l.CostHallmark).HasPrecision(19, 4);
        builder.Property(l => l.CostValue).HasPrecision(19, 4);
        builder.HasIndex(l => new { l.DocumentId, l.LineNo }).IsUnique().HasDatabaseName("ux_stock_document_lines_no");
        builder.HasIndex(l => l.SourceLineId).HasDatabaseName("ix_stock_document_lines_source_line_id");
    }
}

/// <summary>Pieces (§10.3); <c>ux_stock_pieces_tag_ci</c> and the trigram index are created in the migration.</summary>
internal sealed class StockPieceConfiguration : IEntityTypeConfiguration<StockPiece>
{
    public void Configure(EntityTypeBuilder<StockPiece> builder)
    {
        builder.ToTable("stock_pieces", t =>
        {
            t.HasCheckConstraint("ck_stock_pieces_tag", "tag_no ~ '^[A-Za-z0-9-]{1,30}$'");
            t.HasCheckConstraint("ck_stock_pieces_purity", "purity_percent > 0 AND purity_percent <= 100");
            t.HasCheckConstraint("ck_stock_pieces_weights",
                "gross_weight > 0 AND stone_weight >= 0 AND net_weight > 0 AND net_weight = gross_weight - stone_weight AND fine_weight > 0");
            t.HasCheckConstraint("ck_stock_pieces_huid", "huid IS NULL OR huid ~ '^[A-Z0-9]{6}$'");
            t.HasCheckConstraint("ck_stock_pieces_status", $"status IN ({string.Join(",", PieceStatuses.All.Select(s => $"'{s}'"))})");
            t.HasCheckConstraint("ck_stock_pieces_cost",
                "cost_metal >= 0 AND cost_making >= 0 AND cost_stone >= 0 AND cost_hallmark >= 0 AND cost_total = cost_metal + cost_making + cost_stone + cost_hallmark");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(p => p.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.TagNo).HasMaxLength(30).IsRequired();
        builder.HasOne<ItemCategory>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(p => p.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purity>().WithMany().HasForeignKey(p => p.PurityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Design>().WithMany().HasForeignKey(p => p.DesignId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.Description).HasMaxLength(StockPiece.DescriptionMaxLength).IsRequired();
        builder.Property(p => p.PurityPercent).HasPrecision(7, 4);
        builder.Property(p => p.GrossWeight).HasPrecision(12, 3);
        builder.Property(p => p.StoneWeight).HasPrecision(12, 3).HasDefaultValue(0m);
        builder.Property(p => p.NetWeight).HasPrecision(12, 3);
        builder.Property(p => p.FineWeight).HasPrecision(12, 3);
        builder.Property(p => p.StoneDetails).HasMaxLength(StockPiece.StoneDetailsMaxLength);
        builder.Property(p => p.Huid).HasMaxLength(6);
        builder.HasOne<Location>().WithMany().HasForeignKey(p => p.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.Status).HasMaxLength(20).IsRequired().HasDefaultValue(PieceStatuses.InStock).HasSentinel(PieceStatuses.InStock);
        builder.Property(p => p.CostMetal).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.CostMaking).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.CostStone).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.CostHallmark).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.CostTotal).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(p => p.SourceDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLot>().WithMany().HasForeignKey(p => p.SourceLotId).OnDelete(DeleteBehavior.Restrict);
        AuditColumns.Map(builder);
        builder.Property(p => p.RowVersion).IsRowVersion();
        builder.HasIndex(p => new { p.OrganizationId, p.Huid }).IsUnique().HasFilter("huid IS NOT NULL").HasDatabaseName("ux_stock_pieces_huid");
        builder.HasIndex(p => new { p.LocationId, p.Status }).HasDatabaseName("ix_stock_pieces_location_status");
        builder.HasIndex(p => new { p.OrganizationUnitId, p.Status }).HasDatabaseName("ix_stock_pieces_unit_status");
        builder.HasIndex(p => p.CategoryId).HasDatabaseName("ix_stock_pieces_category_id");
        builder.HasIndex(p => p.PurityId).HasDatabaseName("ix_stock_pieces_purity_id");
    }
}

/// <summary>Lots (§10.4); <c>ux_stock_lots_no_ci</c> is created in the migration.</summary>
internal sealed class StockLotConfiguration : IEntityTypeConfiguration<StockLot>
{
    public void Configure(EntityTypeBuilder<StockLot> builder)
    {
        builder.ToTable("stock_lots", t =>
        {
            t.HasCheckConstraint("ck_stock_lots_purity", "purity_percent > 0 AND purity_percent <= 100");
            t.HasCheckConstraint("ck_stock_lots_valuation", "valuation IN ('Average','Specific')");
            t.HasCheckConstraint("ck_stock_lots_weights", "gross_weight > 0 AND fine_weight > 0");
            t.HasCheckConstraint("ck_stock_lots_open",
                "open_gross_weight >= 0 AND open_gross_weight <= gross_weight AND open_fine_weight >= 0 AND open_fine_weight <= fine_weight");
            t.HasCheckConstraint("ck_stock_lots_cost",
                "cost_received >= 0 AND open_cost >= 0 AND open_cost <= cost_received AND (valuation = 'Specific' OR (cost_received = 0 AND open_cost = 0))");
            t.HasCheckConstraint("ck_stock_lots_status", "status IN ('Open','Closed')");
            t.HasCheckConstraint("ck_stock_lots_closed", "status = 'Open' OR open_fine_weight = 0");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(l => l.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(l => l.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.LotNo).HasMaxLength(30).IsRequired();
        builder.HasOne<ItemCategory>().WithMany().HasForeignKey(l => l.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(l => l.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purity>().WithMany().HasForeignKey(l => l.PurityId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.PurityPercent).HasPrecision(7, 4);
        builder.Property(l => l.Valuation).HasMaxLength(10).IsRequired();
        builder.Property(l => l.GrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.FineWeight).HasPrecision(12, 3);
        builder.Property(l => l.OpenGrossWeight).HasPrecision(12, 3);
        builder.Property(l => l.OpenFineWeight).HasPrecision(12, 3);
        builder.Property(l => l.CostReceived).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(l => l.OpenCost).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.HasOne<Location>().WithMany().HasForeignKey(l => l.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.Status).HasMaxLength(10).IsRequired().HasDefaultValue(LotStatuses.Open).HasSentinel(LotStatuses.Open);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(l => l.SourceDocumentId).OnDelete(DeleteBehavior.Restrict);
        AuditColumns.Map(builder);
        builder.Property(l => l.RowVersion).IsRowVersion();
        builder.HasIndex(l => new { l.LocationId, l.Status }).HasDatabaseName("ix_stock_lots_location_status");
        builder.HasIndex(l => l.OrganizationUnitId).HasDatabaseName("ix_stock_lots_unit_id");
        builder.HasIndex(l => l.CategoryId);
        builder.HasIndex(l => l.PurityId);
    }
}

/// <summary>Metal cost pools (§10.4): read and written only by raw SQL (<c>FOR UPDATE</c>).</summary>
internal sealed class MetalCostPoolRow
{
    public Guid OrganizationId { get; set; }

    public Guid MetalId { get; set; }

    public decimal FineWeight { get; set; }

    public decimal Value { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ModifiedAt { get; set; }
}

internal sealed class MetalCostPoolConfiguration : IEntityTypeConfiguration<MetalCostPoolRow>
{
    public void Configure(EntityTypeBuilder<MetalCostPoolRow> builder)
    {
        builder.ToTable("metal_cost_pools", t =>
        {
            t.HasCheckConstraint("ck_metal_cost_pools_values", "fine_weight >= 0 AND value >= 0");
            t.HasCheckConstraint("ck_metal_cost_pools_empty", "fine_weight > 0 OR value = 0");
        });
        builder.HasKey(p => new { p.OrganizationId, p.MetalId });
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(p => p.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.FineWeight).HasPrecision(14, 3).HasDefaultValue(0m);
        builder.Property(p => p.Value).HasPrecision(19, 4).HasDefaultValue(0m);
        builder.Property(p => p.CreatedAt).HasDefaultValueSql("now()");
    }
}

/// <summary>The stock ledger (§10.5): append-only (trigger <c>stock_movements_guard</c>).</summary>
internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("stock_movements", t =>
        {
            t.HasCheckConstraint("ck_stock_movements_type", $"movement_type IN ({string.Join(",", MovementTypes.All.Select(m => $"'{m}'"))})");
            t.HasCheckConstraint("ck_stock_movements_item", "(piece_id IS NULL) <> (lot_id IS NULL)");
            t.HasCheckConstraint("ck_stock_movements_locations",
                "(from_location_id IS NOT NULL OR to_location_id IS NOT NULL) AND (from_location_id IS NULL OR to_location_id IS NULL OR from_location_id <> to_location_id)");
            t.HasCheckConstraint("ck_stock_movements_pieces", "(piece_id IS NOT NULL AND pieces = 1) OR (piece_id IS NULL AND pieces = 0)");
            t.HasCheckConstraint("ck_stock_movements_weights", "gross_weight >= 0 AND net_weight >= 0 AND fine_weight > 0 AND cost_value >= 0");
        });
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(m => m.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(m => m.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(m => m.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.DocumentType).HasMaxLength(20).IsRequired();
        builder.Property(m => m.DocumentNumber).HasMaxLength(40).IsRequired();
        builder.Property(m => m.MovementType).HasMaxLength(20).IsRequired();
        builder.HasOne<StockPiece>().WithMany().HasForeignKey(m => m.PieceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockLot>().WithMany().HasForeignKey(m => m.LotId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(m => m.FromLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Location>().WithMany().HasForeignKey(m => m.ToLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.GrossWeight).HasPrecision(12, 3);
        builder.Property(m => m.NetWeight).HasPrecision(12, 3);
        builder.Property(m => m.FineWeight).HasPrecision(12, 3);
        builder.Property(m => m.CostValue).HasPrecision(19, 4);
        builder.Property(m => m.CreatedAt).IsRequired();
        builder.Property(m => m.CreatedBy).HasMaxLength(100).IsRequired();
        builder.HasIndex(m => m.DocumentId).HasDatabaseName("ix_stock_movements_document_id");
        builder.HasIndex(m => m.PieceId).HasDatabaseName("ix_stock_movements_piece_id");
        builder.HasIndex(m => m.LotId).HasDatabaseName("ix_stock_movements_lot_id");
        builder.HasIndex(m => new { m.OrganizationId, m.BusinessDate }).HasDatabaseName("ix_stock_movements_org_date");
        builder.HasIndex(m => new { m.SourceEventId, m.LineNo }).IsUnique().HasFilter("source_event_id IS NOT NULL").HasDatabaseName("ux_stock_movements_source_event");
    }
}

/// <summary>Reservations (§10.6): never deleted (trigger <c>stock_reservations_guard</c>).</summary>
internal sealed class StockReservationConfiguration : IEntityTypeConfiguration<StockReservation>
{
    public void Configure(EntityTypeBuilder<StockReservation> builder)
    {
        builder.ToTable("stock_reservations", t =>
        {
            t.HasCheckConstraint("ck_stock_reservations_reason", "release_reason IS NULL OR release_reason IN ('Owner','Expired','Issued','TakenOver')");
            t.HasCheckConstraint("ck_stock_reservations_release", "(released_at IS NULL) = (release_reason IS NULL)");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockPiece>().WithMany().HasForeignKey(r => r.PieceId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.OwnerType).HasMaxLength(StockReservation.OwnerTypeMaxLength).IsRequired();
        builder.Property(r => r.ReleaseReason).HasMaxLength(10);
        builder.Property(r => r.CreatedBy).HasMaxLength(100).IsRequired();
        builder.HasIndex(r => r.PieceId).IsUnique().HasFilter("released_at IS NULL").HasDatabaseName("ux_stock_reservations_active");
        builder.HasIndex(r => new { r.OwnerType, r.OwnerId }).HasFilter("released_at IS NULL").HasDatabaseName("ix_stock_reservations_owner");
        builder.HasIndex(r => r.ExpiresAt).HasFilter("released_at IS NULL AND expires_at IS NOT NULL").HasDatabaseName("ix_stock_reservations_expiry");
    }
}

/// <summary>Document number sequences (§10.7): written only by raw SQL (row lock inside the posting transaction, gapless).</summary>
internal sealed class StockDocumentSequence
{
    public Guid OrganizationId { get; set; }

    public string DocumentType { get; set; } = string.Empty;

    public Guid ScopeUnitId { get; set; }

    public Guid YearId { get; set; }

    public long NextValue { get; set; }
}

internal sealed class StockDocumentSequenceConfiguration : IEntityTypeConfiguration<StockDocumentSequence>
{
    public void Configure(EntityTypeBuilder<StockDocumentSequence> builder)
    {
        builder.ToTable("stock_document_sequences", t => t.HasCheckConstraint("ck_stock_document_sequences_next", "next_value >= 1"));
        builder.HasKey(s => new { s.OrganizationId, s.DocumentType, s.ScopeUnitId, s.YearId });
        builder.Property(s => s.DocumentType).HasMaxLength(20);
        builder.Property(s => s.NextValue).HasDefaultValue(1L);
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Tag / lot number sequences per branch (§10.7): written only by raw SQL.</summary>
internal sealed class StockCodeSequence
{
    public Guid OrganizationId { get; set; }

    public Guid UnitId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public long NextValue { get; set; }
}

internal sealed class StockCodeSequenceConfiguration : IEntityTypeConfiguration<StockCodeSequence>
{
    public void Configure(EntityTypeBuilder<StockCodeSequence> builder)
    {
        builder.ToTable("stock_code_sequences", t =>
        {
            t.HasCheckConstraint("ck_stock_code_sequences_next", "next_value >= 1");
            t.HasCheckConstraint("ck_stock_code_sequences_kind", "kind IN ('Tag','Lot')");
        });
        builder.HasKey(s => new { s.OrganizationId, s.UnitId, s.Kind });
        builder.Property(s => s.Kind).HasMaxLength(5);
        builder.Property(s => s.NextValue).HasDefaultValue(1L);
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(s => s.UnitId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Accounting events of stock documents (§10.7) and the Engine's answers.</summary>
internal sealed class StockAccountingEventConfiguration : IEntityTypeConfiguration<StockAccountingEvent>
{
    public void Configure(EntityTypeBuilder<StockAccountingEvent> builder)
    {
        builder.ToTable("stock_accounting_events", t => t.HasCheckConstraint("ck_stock_accounting_events_status", "status IN ('Pending','Posted','Failed')"));
        builder.HasKey(e => e.EventId);
        builder.Property(e => e.EventId).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(e => e.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockDocument>().WithMany().HasForeignKey(e => e.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(e => e.EventCode).HasMaxLength(60).IsRequired();
        builder.Property(e => e.Status).HasMaxLength(10).IsRequired().HasDefaultValue(StockAccountingStatuses.Pending).HasSentinel(StockAccountingStatuses.Pending);
        builder.Property(e => e.JournalNumber).HasMaxLength(40);
        builder.Property(e => e.ReasonCode).HasMaxLength(60);
        builder.Property(e => e.Message).HasMaxLength(StockAccountingEvent.MessageMaxLength);
        builder.HasIndex(e => e.DocumentId).HasDatabaseName("ix_stock_accounting_events_document_id");
    }
}

// ---- Repository ---------------------------------------------------------------------------------------------------------

/// <summary>
/// Stock persistence. Reads go through the data-scope filter unless <c>anyScope</c> (target-branch reads, service callers inside
/// <c>IgnoreDataScope</c>). Sequences and pools use raw SQL row locks inside the posting transaction (C1 F4: no EF composition).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockRepository(InventoryDbContext context) : IStockRepository
{
    private IQueryable<StockDocument> Documents(bool anyScope) => anyScope ? context.StockDocuments.IgnoreDataScope() : context.StockDocuments;

    private IQueryable<StockPiece> Pieces(bool anyScope) => anyScope ? context.StockPieces.IgnoreDataScope() : context.StockPieces;

    private IQueryable<StockLot> Lots(bool anyScope) => anyScope ? context.StockLots.IgnoreDataScope() : context.StockLots;

    public void Add(StockDocument document) => context.StockDocuments.Add(document);

    public Task<StockDocument?> GetDocumentAsync(Guid organizationId, Guid id, bool anyScope, CancellationToken cancellationToken) =>
        Documents(anyScope).Include(d => d.Lines).AsSplitQuery().FirstOrDefaultAsync(d => d.OrganizationId == organizationId && d.Id == id, cancellationToken);

    public Task<StockDocument?> FindBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken) =>
        context.StockDocuments.IgnoreDataScope().Include(d => d.Lines).AsSplitQuery().FirstOrDefaultAsync(d => d.ApprovalSubmissionId == submissionId, cancellationToken);

    public Task<StockDocument?> FindBySourceAsync(string module, Guid sourceDocumentId, CancellationToken cancellationToken) =>
        context.StockDocuments.IgnoreDataScope().Include(d => d.Lines).AsSplitQuery()
            .FirstOrDefaultAsync(d => d.SourceModule == module && d.SourceDocumentId == sourceDocumentId, cancellationToken);

    public async Task<PagedResult<StockDocument>> SearchDocumentsAsync(DocumentSearch search, IReadOnlyCollection<Guid>? targetUnits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        IQueryable<StockDocument> query;
        if (search.IncomingOnly)
        {
            // Transfers to the user's branches (also those of other branches, which the data-scope filter would hide).
            query = context.StockDocuments.IgnoreDataScope().Where(d => d.DocumentType == StockDocumentTypes.Transfer && d.TargetUnitId != null
                && (d.Status == StockDocumentStatuses.Dispatched || d.Status == StockDocumentStatuses.Received)
                && (targetUnits == null || targetUnits.Contains(d.TargetUnitId!.Value)));
        }
        else
        {
            query = context.StockDocuments.Where(d => d.DocumentType == search.DocumentType);
        }

        query = query.Where(d => d.OrganizationId == search.OrganizationId);
        if (search.Status is { } status)
        {
            query = query.Where(d => d.Status == status);
        }

        if (search.UnitId is { } unitId)
        {
            query = query.Where(d => d.OrganizationUnitId == unitId || d.TargetUnitId == unitId);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.Include(d => d.Lines).AsSplitQuery().AsNoTracking()
            .OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.CreatedAt)
            .Skip((search.PageNumber - 1) * search.PageSize).Take(search.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<StockDocument>(items, search.PageNumber, search.PageSize, total);
    }

    public Task<bool> OpenCountExistsAsync(Guid locationId, Guid? exceptId, CancellationToken cancellationToken) =>
        context.StockDocuments.IgnoreDataScope().AnyAsync(d => d.DocumentType == StockDocumentTypes.Count && d.Status == StockDocumentStatuses.Open
            && d.SourceLocationId == locationId && (exceptId == null || d.Id != exceptId), cancellationToken);

    public void Add(StockPiece piece) => context.StockPieces.Add(piece);

    public async Task<IReadOnlyList<StockPiece>> GetPiecesAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, bool anyScope, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await Pieces(anyScope).Where(p => p.OrganizationId == organizationId && ids.Contains(p.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StockPiece>> GetPiecesByTagAsync(Guid organizationId, IReadOnlyCollection<string> tags, bool anyScope, CancellationToken cancellationToken)
    {
        if (tags.Count == 0)
        {
            return [];
        }

        var lower = tags.Select(t => t.ToLowerInvariant()).ToList();
        return await Pieces(anyScope).Where(p => p.OrganizationId == organizationId && lower.Contains(p.TagNo.ToLower())).ToListAsync(cancellationToken);
    }

    public Task<bool> HuidExistsAsync(Guid organizationId, string huid, Guid? exceptPieceId, CancellationToken cancellationToken) =>
        context.StockPieces.IgnoreDataScope().AnyAsync(p => p.OrganizationId == organizationId && p.Huid == huid && (exceptPieceId == null || p.Id != exceptPieceId), cancellationToken);

    public async Task<PagedResult<StockPiece>> SearchPiecesAsync(PieceSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = context.StockPieces.Where(p => p.OrganizationId == search.OrganizationId);
        if (search.UnitId is { } unitId)
        {
            query = query.Where(p => p.OrganizationUnitId == unitId);
        }

        if (search.LocationId is { } locationId)
        {
            query = query.Where(p => p.LocationId == locationId);
        }

        if (search.CategoryId is { } categoryId)
        {
            query = query.Where(p => p.CategoryId == categoryId);
        }

        if (search.PurityId is { } purityId)
        {
            query = query.Where(p => p.PurityId == purityId);
        }

        if (search.DesignId is { } designId)
        {
            query = query.Where(p => p.DesignId == designId);
        }

        if (search.HasHuid is { } hasHuid)
        {
            query = query.Where(p => (p.Huid != null) == hasHuid);
        }

        // Without a status filter the list shows stock (pieces that left are found by status or tag).
        query = search.Status is { } status ? query.Where(p => p.Status == status) : query.Where(p => !PieceStatuses.Gone.Contains(p.Status));
        if (search.Text is { } text)
        {
            var pattern = $"%{Like(text)}%";
            query = query.Where(p => EF.Functions.ILike(p.TagNo + " " + p.Description, pattern, "\\"));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.AsNoTracking().OrderBy(p => p.TagNo).Skip((search.PageNumber - 1) * search.PageSize).Take(search.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<StockPiece>(items, search.PageNumber, search.PageSize, total);
    }

    public async Task<IReadOnlyList<StockPiece>> PiecesAtLocationAsync(Guid locationId, CancellationToken cancellationToken) =>
        await context.StockPieces.Where(p => p.LocationId == locationId).ToListAsync(cancellationToken);

    public void Add(StockLot lot) => context.StockLots.Add(lot);

    public async Task<IReadOnlyList<StockLot>> GetLotsAsync(Guid organizationId, IReadOnlyCollection<Guid> ids, bool anyScope, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await Lots(anyScope).Where(l => l.OrganizationId == organizationId && ids.Contains(l.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StockPiece>> GetPiecesByHuidAsync(Guid organizationId, IReadOnlyCollection<string> huids, bool anyScope, CancellationToken cancellationToken) =>
        huids.Count == 0 ? [] : await Pieces(anyScope).Where(p => p.OrganizationId == organizationId && p.Huid != null && huids.Contains(p.Huid)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StockLot>> KarigarLotsAsync(Guid organizationId, Guid unitId, Guid partyId, Guid metalId, bool lockRows, CancellationToken cancellationToken)
    {
        // The karigar's open lots of the branch and metal, oldest first (FIFO consumption, J13); locked while posting so two job-work
        // documents of one karigar consume one after the other instead of failing on the row version.
        var ids = lockRows
            ? await context.Database.SqlQuery<Guid>(
                    $"SELECT l.id AS \"Value\" FROM inventory.stock_lots l JOIN inventory.locations c ON c.id = l.location_id WHERE l.organization_id = {organizationId} AND l.unit_id = {unitId} AND l.metal_id = {metalId} AND l.status = 'Open' AND c.type = 'Karigar' AND c.party_id = {partyId} ORDER BY l.created_at, l.lot_no FOR UPDATE OF l")
                .ToListAsync(cancellationToken)
            : await (from l in context.StockLots.IgnoreDataScope()
                     join c in context.Locations.IgnoreDataScope() on l.LocationId equals c.Id
                     where l.OrganizationId == organizationId && l.OrganizationUnitId == unitId && l.MetalId == metalId && l.Status == LotStatuses.Open
                           && c.Type == LocationTypes.Karigar && c.PartyId == partyId
                     select l.Id).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return [];
        }

        var lots = await context.StockLots.IgnoreDataScope().Where(l => ids.Contains(l.Id)).ToListAsync(cancellationToken);
        return lots.OrderBy(l => l.CreatedAt).ThenBy(l => l.LotNo, StringComparer.Ordinal).ToList();
    }

    public async Task<PagedResult<StockLot>> SearchLotsAsync(LotSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var query = context.StockLots.Where(l => l.OrganizationId == search.OrganizationId);
        if (search.UnitId is { } unitId)
        {
            query = query.Where(l => l.OrganizationUnitId == unitId);
        }

        if (search.LocationId is { } locationId)
        {
            query = query.Where(l => l.LocationId == locationId);
        }

        if (search.CategoryId is { } categoryId)
        {
            query = query.Where(l => l.CategoryId == categoryId);
        }

        if (search.PurityId is { } purityId)
        {
            query = query.Where(l => l.PurityId == purityId);
        }

        query = query.Where(l => l.Status == (search.Status ?? LotStatuses.Open));
        if (search.Text is { } text)
        {
            var pattern = $"%{Like(text)}%";
            query = query.Where(l => EF.Functions.ILike(l.LotNo, pattern, "\\"));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.AsNoTracking().OrderBy(l => l.LotNo).Skip((search.PageNumber - 1) * search.PageSize).Take(search.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<StockLot>(items, search.PageNumber, search.PageSize, total);
    }

    public async Task<IReadOnlyList<StockLot>> OpenLotsAsync(Guid organizationId, Guid? locationId, Guid? metalId, Guid? categoryId, bool anyScope, CancellationToken cancellationToken) =>
        await Lots(anyScope).Where(l => l.OrganizationId == organizationId && l.Status == LotStatuses.Open
                && (locationId == null || l.LocationId == locationId) && (metalId == null || l.MetalId == metalId) && (categoryId == null || l.CategoryId == categoryId))
            .OrderBy(l => l.LotNo).ToListAsync(cancellationToken);

    public void Add(StockMovement movement) => context.StockMovements.Add(movement);

    public async Task<IReadOnlyList<StockMovement>> HistoryAsync(Guid organizationId, Guid? pieceId, Guid? lotId, CancellationToken cancellationToken) =>
        // The item is visible to the user (checked by the caller); its history includes the moves through other branches.
        await context.StockMovements.IgnoreDataScope().AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && ((pieceId != null && m.PieceId == pieceId) || (lotId != null && m.LotId == lotId)))
            .OrderBy(m => m.OccurredAt).ThenBy(m => m.LineNo).ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, StockItemFact>> ItemFactsAsync(
        Guid organizationId, IReadOnlyCollection<Guid> pieceIds, IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken)
    {
        var facts = new Dictionary<Guid, StockItemFact>();
        foreach (var p in context.StockPieces.Local.Where(p => p.OrganizationId == organizationId && pieceIds.Contains(p.Id)))
        {
            facts[p.Id] = new StockItemFact(p.CategoryId, p.PurityId, p.MetalId, p.TagNo, LotValuations.Specific);
        }

        foreach (var l in context.StockLots.Local.Where(l => l.OrganizationId == organizationId && lotIds.Contains(l.Id)))
        {
            facts[l.Id] = new StockItemFact(l.CategoryId, l.PurityId, l.MetalId, l.LotNo, l.Valuation);
        }

        var pieces = pieceIds.Where(id => !facts.ContainsKey(id)).ToList();
        if (pieces.Count > 0)
        {
            foreach (var p in await context.StockPieces.IgnoreDataScope().AsNoTracking().Where(p => p.OrganizationId == organizationId && pieces.Contains(p.Id))
                         .Select(p => new { p.Id, p.CategoryId, p.PurityId, p.MetalId, p.TagNo }).ToListAsync(cancellationToken))
            {
                facts[p.Id] = new StockItemFact(p.CategoryId, p.PurityId, p.MetalId, p.TagNo, LotValuations.Specific);
            }
        }

        var lots = lotIds.Where(id => !facts.ContainsKey(id)).ToList();
        if (lots.Count > 0)
        {
            foreach (var l in await context.StockLots.IgnoreDataScope().AsNoTracking().Where(l => l.OrganizationId == organizationId && lots.Contains(l.Id))
                         .Select(l => new { l.Id, l.CategoryId, l.PurityId, l.MetalId, l.LotNo, l.Valuation }).ToListAsync(cancellationToken))
            {
                facts[l.Id] = new StockItemFact(l.CategoryId, l.PurityId, l.MetalId, l.LotNo, l.Valuation);
            }
        }

        return facts;
    }

    public async Task<IReadOnlyList<StockMovement>> DocumentMovementsAsync(Guid documentId, CancellationToken cancellationToken) =>
        await context.StockMovements.IgnoreDataScope().AsNoTracking().Where(m => m.DocumentId == documentId).OrderBy(m => m.LineNo).ToListAsync(cancellationToken);

    /// <summary>Stock per location, category and purity from the current pieces and open lots (equal to the ledger balance).</summary>
    public async Task<IReadOnlyList<StockSummaryRow>> SummaryAsync(Guid organizationId, Guid? unitId, Guid? locationId, CancellationToken cancellationToken)
    {
        var pieces = await context.StockPieces.AsNoTracking()
            .Where(p => p.OrganizationId == organizationId && !PieceStatuses.Gone.Contains(p.Status) && (unitId == null || p.OrganizationUnitId == unitId)
                && (locationId == null || p.LocationId == locationId))
            .GroupBy(p => new { p.OrganizationUnitId, p.LocationId, p.CategoryId, p.PurityId })
            .Select(g => new
            {
                g.Key.OrganizationUnitId,
                g.Key.LocationId,
                g.Key.CategoryId,
                g.Key.PurityId,
                Pieces = g.Count(),
                Gross = g.Sum(p => p.GrossWeight),
                Net = g.Sum(p => p.NetWeight),
                Fine = g.Sum(p => p.FineWeight),
                Value = g.Sum(p => p.CostTotal),
            })
            .ToListAsync(cancellationToken);
        var lots = await context.StockLots.AsNoTracking()
            .Where(l => l.OrganizationId == organizationId && l.Status == LotStatuses.Open && (unitId == null || l.OrganizationUnitId == unitId)
                && (locationId == null || l.LocationId == locationId))
            .Select(l => new { l.OrganizationUnitId, l.LocationId, l.CategoryId, l.PurityId, l.MetalId, l.Valuation, l.OpenGrossWeight, l.OpenFineWeight, l.OpenCost })
            .ToListAsync(cancellationToken);
        var pools = (await PoolsAsync(organizationId, cancellationToken)).ToDictionary(p => p.MetalId);
        var rows = pieces.Select(p => new StockSummaryRow(p.OrganizationUnitId, p.LocationId, p.CategoryId, p.PurityId, p.Pieces, p.Gross, p.Net, p.Fine, p.Value)).ToList();
        foreach (var group in lots.GroupBy(l => new { l.OrganizationUnitId, l.LocationId, l.CategoryId, l.PurityId }))
        {
            var value = group.Sum(l => l.Valuation == LotValuations.Specific
                ? l.OpenCost
                : pools.GetValueOrDefault(l.MetalId) is { FineWeight: > 0 } pool ? StockMath.Money(pool.Value / pool.FineWeight * l.OpenFineWeight) : 0m);
            var gross = group.Sum(l => l.OpenGrossWeight);
            rows.Add(new StockSummaryRow(group.Key.OrganizationUnitId, group.Key.LocationId, group.Key.CategoryId, group.Key.PurityId, 0, gross, gross, group.Sum(l => l.OpenFineWeight), value));
        }

        return rows;
    }

    public void Add(StockReservation reservation) => context.StockReservations.Add(reservation);

    public async Task<IReadOnlyList<StockReservation>> ActiveReservationsAsync(Guid organizationId, IReadOnlyCollection<Guid> pieceIds, CancellationToken cancellationToken) =>
        pieceIds.Count == 0
            ? []
            : await context.StockReservations.IgnoreDataScope().Where(r => r.OrganizationId == organizationId && r.ReleasedAt == null && pieceIds.Contains(r.PieceId))
                .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StockReservation>> OwnerReservationsAsync(Guid organizationId, string ownerType, Guid ownerId, CancellationToken cancellationToken) =>
        await context.StockReservations.IgnoreDataScope()
            .Where(r => r.OrganizationId == organizationId && r.OwnerType == ownerType && r.OwnerId == ownerId && r.ReleasedAt == null).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StockReservation>> ExpiredReservationsAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        await context.StockReservations.IgnoreDataScope().Where(r => r.ReleasedAt == null && r.ExpiresAt != null && r.ExpiresAt <= now)
            .OrderBy(r => r.ExpiresAt).Take(limit).ToListAsync(cancellationToken);

    public async Task<(IReadOnlySet<Guid> Pieces, IReadOnlySet<Guid> Lots)> HeldAsync(Guid organizationId, Guid? exceptDocumentId, CancellationToken cancellationToken)
    {
        var lines = await context.StockDocuments.IgnoreDataScope().AsNoTracking()
            .Where(d => d.OrganizationId == organizationId && d.Status == StockDocumentStatuses.Submitted && (exceptDocumentId == null || d.Id != exceptDocumentId))
            .SelectMany(d => d.Lines).Where(l => l.Direction == LineDirections.Out)
            .Select(l => new { l.PieceId, l.LotId }).ToListAsync(cancellationToken);
        return (lines.Where(l => l.PieceId != null).Select(l => l.PieceId!.Value).ToHashSet(), lines.Where(l => l.LotId != null).Select(l => l.LotId!.Value).ToHashSet());
    }

    public void Add(StockAccountingEvent accountingEvent) => context.StockAccountingEvents.Add(accountingEvent);

    public Task<StockAccountingEvent?> GetAccountingEventAsync(Guid eventId, CancellationToken cancellationToken) =>
        context.StockAccountingEvents.IgnoreDataScope().FirstOrDefaultAsync(e => e.EventId == eventId, cancellationToken);

    /// <remarks>Tracked: a row changed in this unit of work is returned with its unsaved values (identity resolution).</remarks>
    public async Task<IReadOnlyList<StockAccountingEvent>> DocumentAccountingEventsAsync(Guid documentId, CancellationToken cancellationToken) =>
        await context.StockAccountingEvents.IgnoreDataScope().Where(e => e.DocumentId == documentId).OrderBy(e => e.PublishedAt).ToListAsync(cancellationToken);

    public async Task<long> NextDocumentValueAsync(Guid organizationId, string documentType, Guid scopeUnitId, Guid yearId, CancellationToken cancellationToken)
    {
        // Row lock until the posting transaction ends: a rolled-back posting gives its number back (gapless, D11).
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO inventory.stock_document_sequences (organization_id, document_type, scope_unit_id, year_id, next_value)
            VALUES ({organizationId}, {documentType}, {scopeUnitId}, {yearId}, 1) ON CONFLICT DO NOTHING
            """,
            cancellationToken);
        var values = await context.Database.SqlQuery<long>(
                $"""
                UPDATE inventory.stock_document_sequences SET next_value = next_value + 1
                WHERE organization_id = {organizationId} AND document_type = {documentType} AND scope_unit_id = {scopeUnitId} AND year_id = {yearId}
                RETURNING next_value - 1 AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return values.Single();
    }

    public async Task<long> NextCodeValueAsync(Guid organizationId, Guid unitId, string kind, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO inventory.stock_code_sequences (organization_id, unit_id, kind, next_value) VALUES ({organizationId}, {unitId}, {kind}, 1) ON CONFLICT DO NOTHING",
            cancellationToken);
        var values = await context.Database.SqlQuery<long>(
                $"""
                UPDATE inventory.stock_code_sequences SET next_value = next_value + 1
                WHERE organization_id = {organizationId} AND unit_id = {unitId} AND kind = {kind}
                RETURNING next_value - 1 AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return values.Single();
    }

    public async Task<PoolState> LockPoolAsync(Guid organizationId, Guid metalId, CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO inventory.metal_cost_pools (organization_id, metal_id, fine_weight, value) VALUES ({organizationId}, {metalId}, 0, 0) ON CONFLICT DO NOTHING",
            cancellationToken);
        var rows = await context.Database.SqlQuery<PoolValues>(
                $"SELECT fine_weight, value FROM inventory.metal_cost_pools WHERE organization_id = {organizationId} AND metal_id = {metalId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        var row = rows.Single();
        return new PoolState(metalId, row.FineWeight, row.Value);
    }

    public async Task SavePoolAsync(Guid organizationId, PoolState pool, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pool);
        await context.Database.ExecuteSqlAsync(
            $"""
            UPDATE inventory.metal_cost_pools SET fine_weight = {pool.FineWeight}, value = {pool.Value}, modified_at = now()
            WHERE organization_id = {organizationId} AND metal_id = {pool.MetalId}
            """,
            cancellationToken);
    }

    public async Task<IReadOnlyList<PoolState>> PoolsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await context.MetalCostPools.AsNoTracking().Where(p => p.OrganizationId == organizationId)
            .Select(p => new PoolState(p.MetalId, p.FineWeight, p.Value)).ToListAsync(cancellationToken);

    public async Task<bool> PurityHasStockAsync(Guid purityId, CancellationToken cancellationToken) =>
        await context.StockPieces.IgnoreDataScope().AnyAsync(p => p.PurityId == purityId, cancellationToken)
        || await context.StockLots.IgnoreDataScope().AnyAsync(l => l.PurityId == purityId, cancellationToken);

    public async Task<bool> CategoryHasStockAsync(Guid categoryId, CancellationToken cancellationToken) =>
        await context.StockPieces.IgnoreDataScope().AnyAsync(p => p.CategoryId == categoryId && !PieceStatuses.Gone.Contains(p.Status), cancellationToken)
        || await context.StockLots.IgnoreDataScope().AnyAsync(l => l.CategoryId == categoryId && l.Status == LotStatuses.Open, cancellationToken);

    public async Task<bool> LocationHoldsStockAsync(Guid locationId, CancellationToken cancellationToken) =>
        await context.StockPieces.IgnoreDataScope().AnyAsync(p => p.LocationId == locationId && !PieceStatuses.Gone.Contains(p.Status), cancellationToken)
        || await context.StockLots.IgnoreDataScope().AnyAsync(l => l.LocationId == locationId && l.Status == LotStatuses.Open, cancellationToken)
        || await OpenCountExistsAsync(locationId, null, cancellationToken);

    public async Task<IInventoryTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
        return new EfInventoryTransaction(context, transaction);
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConflictException(Nexora.BuildingBlocks.Messaging.Outbox.EfOutboxUnitOfWork<InventoryDbContext>.ConcurrencyConflictCode,
                "The record was changed by someone else. Reload it and try again.", ex);
        }
        catch (DbUpdateException ex) when (UniqueViolations.Translate(ex) is { } duplicate)
        {
            throw duplicate;
        }
    }

    public void DiscardItemChanges()
    {
        foreach (var entry in context.ChangeTracker.Entries().Where(e => e.Entity is StockPiece or StockLot or StockMovement or StockReservation).ToList())
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.CurrentValues.SetValues(entry.OriginalValues);
                entry.State = EntityState.Unchanged;
            }
        }
    }

    public void ClearChanges() => context.ChangeTracker.Clear();

    public void ExpectVersion(object entity, uint rowVersion) => context.Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    private static string Like(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

}

/// <summary>A pool row read by raw SQL (columns fine_weight, value: the snake_case naming convention applies).</summary>
internal sealed class PoolValues
{
    public decimal FineWeight { get; set; }

    public decimal Value { get; set; }
}
