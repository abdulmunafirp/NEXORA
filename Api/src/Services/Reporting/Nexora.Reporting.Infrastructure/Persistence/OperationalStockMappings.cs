using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.Reporting.Domain.Operational;

namespace Nexora.Reporting.Infrastructure.Persistence;

// C12b operational projections (Phase4_Database_Design.md §26.6–§26.9): stock movements, karigar metal entries, board rates and the
// Inventory reference copies. Weights numeric(14,3), amounts numeric(19,4); every row carries seen_run_id and applied_at (§1.5 mark and
// sweep); no foreign keys to other databases. Author: admin@nexroa.com · © 2026 NEXORA.

internal sealed class ProjectedStockMovementConfiguration : IEntityTypeConfiguration<ProjectedStockMovement>
{
    public void Configure(EntityTypeBuilder<ProjectedStockMovement> builder)
    {
        builder.ToTable("stock_movements", t => t.HasCheckConstraint("ck_stock_movements_valuation", "valuation_method IN ('Specific','Average')"));
        builder.HasKey(m => m.MovementId);
        builder.Property(m => m.MovementId).ValueGeneratedNever();
        builder.Property(m => m.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(m => m.DocumentType).HasMaxLength(30).IsRequired();
        builder.Property(m => m.DocumentNumber).HasMaxLength(40).IsRequired();
        builder.Property(m => m.MovementType).HasMaxLength(20).IsRequired();
        builder.Property(m => m.TagNumber).HasMaxLength(40);
        builder.Property(m => m.LotNumber).HasMaxLength(40);
        builder.Property(m => m.Pieces).HasColumnType("smallint");
        builder.Property(m => m.ValuationMethod).HasMaxLength(10).IsRequired();
        OperationalColumns.Weights(builder, nameof(ProjectedStockMovement.GrossWeight), nameof(ProjectedStockMovement.NetWeight), nameof(ProjectedStockMovement.FineWeight));
        OperationalColumns.Amounts(builder, nameof(ProjectedStockMovement.CostValue));
        OperationalColumns.Applied(builder);
        builder.HasIndex(m => new { m.OrganizationId, m.BusinessDate, m.OccurredAt }).HasDatabaseName("ix_stock_movements_org_date");
        builder.HasIndex(m => m.DocumentId).HasDatabaseName("ix_stock_movements_document");
        builder.HasIndex(m => m.PieceId).HasDatabaseName("ix_stock_movements_piece");
        builder.HasIndex(m => m.LotId).HasDatabaseName("ix_stock_movements_lot");
        builder.HasIndex(m => new { m.OrganizationId, m.ToLocationId }).HasDatabaseName("ix_stock_movements_to_location");
        builder.HasIndex(m => new { m.OrganizationId, m.FromLocationId }).HasDatabaseName("ix_stock_movements_from_location");
        builder.HasIndex(m => new { m.OrganizationId, m.MetalId, m.ValuationMethod, m.BusinessDate }).HasDatabaseName("ix_stock_movements_pool");
    }
}

internal sealed class ProjectedKarigarEntryConfiguration : IEntityTypeConfiguration<ProjectedKarigarEntry>
{
    public void Configure(EntityTypeBuilder<ProjectedKarigarEntry> builder)
    {
        builder.ToTable("karigar_metal_entries");
        builder.HasKey(e => e.EntryId);
        builder.Property(e => e.EntryId).ValueGeneratedNever();
        builder.Property(e => e.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(e => e.DocumentType).HasMaxLength(30).IsRequired();
        builder.Property(e => e.DocumentNumber).HasMaxLength(40).IsRequired();
        OperationalColumns.Weights(builder, nameof(ProjectedKarigarEntry.DebitWeight), nameof(ProjectedKarigarEntry.CreditWeight));
        OperationalColumns.Amounts(builder, nameof(ProjectedKarigarEntry.OwedValueChange));
        OperationalColumns.Applied(builder);
        builder.HasIndex(e => new { e.OrganizationId, e.PartyId, e.MetalId, e.EntryDate }).HasDatabaseName("ix_karigar_metal_entries_party");
        builder.HasIndex(e => e.DocumentId).HasDatabaseName("ix_karigar_metal_entries_document");
    }
}

internal sealed class ProjectedBoardRateConfiguration : IEntityTypeConfiguration<ProjectedBoardRate>
{
    public void Configure(EntityTypeBuilder<ProjectedBoardRate> builder)
    {
        builder.ToTable("board_rates");
        builder.HasKey(r => r.RateId);
        builder.Property(r => r.RateId).ValueGeneratedNever();
        builder.Property(r => r.PurityCode).HasMaxLength(30).IsRequired();
        builder.Property(r => r.RatePerGram).HasPrecision(19, 4);
        builder.Property(r => r.Source).HasMaxLength(10).IsRequired();
        builder.Property(r => r.ApprovedBy).HasMaxLength(100);
        OperationalColumns.Applied(builder);
        builder.HasIndex(r => new { r.OrganizationId, r.MetalId, r.RateDate, r.EffectiveAt }).HasDatabaseName("ix_board_rates_org_metal_date");
    }
}

internal sealed class InventoryMetalRefConfiguration : IEntityTypeConfiguration<InventoryMetalRef>
{
    public void Configure(EntityTypeBuilder<InventoryMetalRef> builder)
    {
        builder.ToTable("inventory_metals");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Code).HasMaxLength(30).IsRequired();
        builder.Property(m => m.Name).HasMaxLength(100).IsRequired();
        OperationalColumns.Applied(builder);
        builder.HasIndex(m => m.OrganizationId).HasDatabaseName("ix_inventory_metals_org");
    }
}

internal sealed class InventoryPurityRefConfiguration : IEntityTypeConfiguration<InventoryPurityRef>
{
    public void Configure(EntityTypeBuilder<InventoryPurityRef> builder)
    {
        builder.ToTable("inventory_purities");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Code).HasMaxLength(30).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(100).IsRequired();
        builder.Property(p => p.PurityPercent).HasPrecision(7, 4);
        OperationalColumns.Applied(builder);
        builder.HasIndex(p => new { p.OrganizationId, p.MetalId }).HasDatabaseName("ix_inventory_purities_org_metal");
    }
}

internal sealed class InventoryCategoryRefConfiguration : IEntityTypeConfiguration<InventoryCategoryRef>
{
    public void Configure(EntityTypeBuilder<InventoryCategoryRef> builder)
    {
        builder.ToTable("inventory_categories");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Code).HasMaxLength(30).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(200).IsRequired();
        builder.Property(c => c.Kind).HasMaxLength(20).IsRequired();
        builder.Property(c => c.HsnCode).HasMaxLength(10);
        builder.Property(c => c.MainCategoryCode).HasMaxLength(30);
        builder.Property(c => c.MainCategoryName).HasMaxLength(100);
        OperationalColumns.Applied(builder);
        builder.HasIndex(c => c.OrganizationId).HasDatabaseName("ix_inventory_categories_org");
    }
}

internal sealed class InventoryLocationRefConfiguration : IEntityTypeConfiguration<InventoryLocationRef>
{
    public void Configure(EntityTypeBuilder<InventoryLocationRef> builder)
    {
        builder.ToTable("inventory_locations");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Code).HasMaxLength(30).IsRequired();
        builder.Property(l => l.Name).HasMaxLength(200).IsRequired();
        builder.Property(l => l.LocationType).HasMaxLength(20).IsRequired();
        OperationalColumns.Applied(builder);
        builder.HasIndex(l => new { l.OrganizationId, l.UnitId }).HasDatabaseName("ix_inventory_locations_org_unit");
    }
}
