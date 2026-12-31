using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Inventory.Domain.Masters;
using Nexora.Inventory.Domain.Organizations;
using Nexora.Inventory.Domain.Rates;
using Nexora.Inventory.Domain.Stock;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Inventory.Infrastructure.Persistence;

/// <summary>
/// Database of the Inventory service (<c>nexora_inventory</c>, schema <c>inventory</c>; Phase4_Database_Design.md §8). The
/// service connects as <see cref="RuntimeRole"/>; migrations run as the owner. Masters and board rates are company-level
/// (every read filters by the company); warehouses and locations are branch-scoped (data-scope query filters).
/// </summary>
public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options, IDataScope dataScope) : DbContext(options), IDataScopedDbContext
{
    public const string Schema = "inventory";
    public const string WolverineSchema = "wolverine";
    public const string RuntimeRole = "nexora_inventory_app";

    public DbSet<InventoryOrganization> Organizations => Set<InventoryOrganization>();

    public DbSet<Metal> Metals => Set<Metal>();

    public DbSet<Purity> Purities => Set<Purity>();

    public DbSet<MainCategory> MainCategories => Set<MainCategory>();

    public DbSet<ItemCategory> Categories => Set<ItemCategory>();

    public DbSet<Design> Designs => Set<Design>();

    public DbSet<Warehouse> Warehouses => Set<Warehouse>();

    public DbSet<Location> Locations => Set<Location>();

    public DbSet<BoardRate> BoardRates => Set<BoardRate>();

    public DbSet<RateLock> RateLocks => Set<RateLock>();

    public DbSet<StockDocument> StockDocuments => Set<StockDocument>();

    public DbSet<StockPiece> StockPieces => Set<StockPiece>();

    public DbSet<StockLot> StockLots => Set<StockLot>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<StockReservation> StockReservations => Set<StockReservation>();

    public DbSet<StockAccountingEvent> StockAccountingEvents => Set<StockAccountingEvent>();

    internal DbSet<MetalCostPoolRow> MetalCostPools => Set<MetalCostPoolRow>();

    public DataScopeFilterValues DataScopeFilter { get; } = new(dataScope);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);

        // Last: every scoped entity (warehouses, locations, stock documents, pieces, lots, movements) gets the data-scope filter.
        modelBuilder.ApplyNexoraDataScopeFilters(this);
    }
}

/// <summary>Used only by <c>dotnet ef</c>; never connects (no credentials in the connection string).</summary>
internal sealed class InventoryDbContextDesignTimeFactory : IDesignTimeDbContextFactory<InventoryDbContext>
{
    public InventoryDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_inventory", typeof(InventoryDbContext).Assembly.GetName().Name!);
        return new InventoryDbContext(options.Options, new DataScopeState());
    }
}

internal sealed class InventoryOrganizationConfiguration : IEntityTypeConfiguration<InventoryOrganization>
{
    public void Configure(EntityTypeBuilder<InventoryOrganization> builder)
    {
        builder.ToTable("organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Code).HasMaxLength(InventoryOrganization.CodeMaxLength).IsRequired();
        builder.Property(o => o.Name).HasMaxLength(InventoryOrganization.NameMaxLength).IsRequired();
        builder.Property(o => o.BaseCurrencyCode).HasColumnType("char(3)");
        builder.Property(o => o.Path).HasMaxLength(InventoryOrganization.PathMaxLength);
        builder.Property(o => o.IsFinancialEntity).HasDefaultValue(false);
        builder.Property(o => o.Active).HasDefaultValue(true).HasSentinel(true);
        builder.Property(o => o.LastEventAt).IsRequired();
        builder.HasIndex(o => o.Path).HasOperators("varchar_pattern_ops");
    }
}

/// <summary>Metals (§8.3); <c>ux_metals_code_ci</c> is created in the migration (expression index).</summary>
internal sealed class MetalConfiguration : IEntityTypeConfiguration<Metal>
{
    public void Configure(EntityTypeBuilder<Metal> builder)
    {
        builder.ToTable("metals", t => t.HasCheckConstraint("ck_metals_weight_unit", "weight_unit = 'g'"));
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(m => m.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(m => m.Code).HasMaxLength(MasterText.CodeMaxLength).IsRequired();
        builder.Property(m => m.Name).HasMaxLength(MasterText.NameMaxLength).IsRequired();
        builder.Property(m => m.WeightUnit).HasMaxLength(10).IsRequired().HasDefaultValue(Metal.DefaultWeightUnit).HasSentinel(Metal.DefaultWeightUnit);
        builder.Property(m => m.Active).HasDefaultValue(true).HasSentinel(true);
        AuditColumns.Map(builder);
        builder.Property(m => m.RowVersion).IsRowVersion();
    }
}

/// <summary>Purities (§8.3); <c>ux_purities_code_ci</c> is created in the migration.</summary>
internal sealed class PurityConfiguration : IEntityTypeConfiguration<Purity>
{
    public void Configure(EntityTypeBuilder<Purity> builder)
    {
        builder.ToTable("purities", t =>
        {
            t.HasCheckConstraint("ck_purities_percent", "purity_percent > 0 AND purity_percent <= 100");
            t.HasCheckConstraint("ck_purities_rate_mode", "rate_mode IN ('Derived','Manual')");
            t.HasCheckConstraint("ck_purities_basis_derived", "NOT is_rate_basis OR rate_mode = 'Derived'");
        });
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(p => p.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.Code).HasMaxLength(MasterText.CodeMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(MasterText.NameMaxLength).IsRequired();
        builder.Property(p => p.PurityPercent).HasPrecision(7, 4);
        builder.Property(p => p.IsRateBasis).HasDefaultValue(false);
        builder.Property(p => p.RateMode).HasMaxLength(10).IsRequired().HasDefaultValue(RateModes.Derived).HasSentinel(RateModes.Derived);
        builder.Property(p => p.SortOrder).HasDefaultValue(0);
        builder.Property(p => p.Active).HasDefaultValue(true).HasSentinel(true);
        AuditColumns.Map(builder);
        builder.Property(p => p.RowVersion).IsRowVersion();
        builder.HasIndex(p => p.MetalId).IsUnique().HasFilter("is_rate_basis AND active").HasDatabaseName("ux_purities_basis");
        builder.HasIndex(p => p.OrganizationId);
    }
}

/// <summary>Main categories; <c>ux_main_categories_code_ci</c> is created in the migration.</summary>
internal sealed class MainCategoryConfiguration : IEntityTypeConfiguration<MainCategory>
{
    public void Configure(EntityTypeBuilder<MainCategory> builder)
    {
        builder.ToTable("main_categories");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.Code).HasMaxLength(MasterText.CodeMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(MasterText.NameMaxLength).IsRequired();
        builder.Property(c => c.SortOrder).HasDefaultValue(0);
        builder.Property(c => c.Active).HasDefaultValue(true).HasSentinel(true);
        AuditColumns.Map(builder);
        builder.Property(c => c.RowVersion).IsRowVersion();
    }
}

/// <summary>Item categories (§8.4); <c>ux_item_categories_code_ci</c> is created in the migration.</summary>
internal sealed class ItemCategoryConfiguration : IEntityTypeConfiguration<ItemCategory>
{
    public void Configure(EntityTypeBuilder<ItemCategory> builder)
    {
        builder.ToTable("item_categories", t =>
        {
            t.HasCheckConstraint("ck_item_categories_kind", "kind IN ('Jewellery','Metal','Stone','Service')");
            t.HasCheckConstraint("ck_item_categories_metal", "(kind IN ('Jewellery','Metal')) = (metal_id IS NOT NULL AND purity_id IS NOT NULL)");
            t.HasCheckConstraint("ck_item_categories_making_basis", "making_basis IN ('PerGram','Fixed','PercentOfMetal')");
            t.HasCheckConstraint("ck_item_categories_making", "making_value >= 0 AND (making_basis <> 'PercentOfMetal' OR making_value <= 100)");
            t.HasCheckConstraint("ck_item_categories_wastage", "wastage_percent BETWEEN 0 AND 100");
            t.HasCheckConstraint("ck_item_categories_hallmark", "hallmark_charge >= 0");
            t.HasCheckConstraint("ck_item_categories_huid", "NOT huid_required OR kind = 'Jewellery'");
            t.HasCheckConstraint("ck_item_categories_hsn", "hsn_code IS NULL OR hsn_code ~ '^[0-9]{4,8}$'");
        });
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(c => c.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purity>().WithMany().HasForeignKey(c => c.PurityId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.Code).HasMaxLength(MasterText.CodeMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(MasterText.NameMaxLength).IsRequired();
        builder.Property(c => c.Kind).HasMaxLength(10).IsRequired();
        builder.Property(c => c.MakingBasis).HasMaxLength(15).IsRequired().HasDefaultValue(MakingBases.PerGram).HasSentinel(MakingBases.PerGram);
        builder.Property(c => c.MakingValue).HasPrecision(19, 4);
        builder.Property(c => c.WastagePercent).HasPrecision(7, 4);
        builder.Property(c => c.HallmarkCharge).HasPrecision(19, 4);
        builder.Property(c => c.HuidRequired).HasDefaultValue(false);
        builder.Property(c => c.HsnCode).HasMaxLength(8);
        builder.Property(c => c.SortOrder).HasDefaultValue(0);
        builder.Property(c => c.Active).HasDefaultValue(true).HasSentinel(true);
        AuditColumns.Map(builder);
        builder.Property(c => c.RowVersion).IsRowVersion();
        builder.HasOne<MainCategory>().WithMany().HasForeignKey(c => c.MainCategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(c => c.MainCategoryId);
        builder.HasIndex(c => new { c.OrganizationId, c.Active }).HasDatabaseName("ix_item_categories_organization_id_active");
        builder.HasIndex(c => c.MetalId);
        builder.HasIndex(c => c.PurityId);
    }
}

/// <summary>Designs (§8.5); <c>ux_designs_code_ci</c> and the trigram index <c>ix_designs_search</c> are created in the migration.</summary>
internal sealed class DesignConfiguration : IEntityTypeConfiguration<Design>
{
    public void Configure(EntityTypeBuilder<Design> builder)
    {
        builder.ToTable("designs", t =>
        {
            t.HasCheckConstraint("ck_designs_weights",
                "(est_net_weight_min IS NULL OR est_net_weight_min >= 0) AND (est_net_weight_max IS NULL OR est_net_weight_max >= 0) AND (est_net_weight_min IS NULL OR est_net_weight_max IS NULL OR est_net_weight_max >= est_net_weight_min)");
            t.HasCheckConstraint("ck_designs_making", "making_value IS NULL OR making_value >= 0");
            t.HasCheckConstraint("ck_designs_wastage", "wastage_percent IS NULL OR wastage_percent BETWEEN 0 AND 100");
        });
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ItemCategory>().WithMany().HasForeignKey(d => d.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.Code).HasMaxLength(MasterText.CodeMaxLength).IsRequired();
        builder.Property(d => d.Name).HasMaxLength(MasterText.NameMaxLength).IsRequired();
        builder.Property(d => d.EstNetWeightMin).HasPrecision(12, 3);
        builder.Property(d => d.EstNetWeightMax).HasPrecision(12, 3);
        builder.Property(d => d.MakingValue).HasPrecision(19, 4);
        builder.Property(d => d.WastagePercent).HasPrecision(7, 4);
        builder.Property(d => d.Notes).HasMaxLength(Design.NotesMaxLength);
        builder.Property(d => d.Active).HasDefaultValue(true).HasSentinel(true);
        AuditColumns.Map(builder);
        builder.Property(d => d.RowVersion).IsRowVersion();
        builder.HasIndex(d => d.CategoryId);
    }
}

/// <summary>Design code sequences per company (§8.5): written only by raw SQL.</summary>
internal sealed class DesignCodeSequence
{
    public Guid OrganizationId { get; set; }

    public long NextValue { get; set; }
}

internal sealed class DesignCodeSequenceConfiguration : IEntityTypeConfiguration<DesignCodeSequence>
{
    public void Configure(EntityTypeBuilder<DesignCodeSequence> builder)
    {
        builder.ToTable("design_code_sequences", t => t.HasCheckConstraint("ck_design_code_sequences_next", "next_value >= 1"));
        builder.HasKey(s => s.OrganizationId);
        builder.Property(s => s.OrganizationId).ValueGeneratedNever();
        builder.Property(s => s.NextValue).HasDefaultValue(1L);
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Warehouses (§8.6), branch-scoped by <c>unit_id</c>; <c>ux_warehouses_code_ci</c> is created in the migration.</summary>
internal sealed class WarehouseConfiguration : IEntityTypeConfiguration<Warehouse>
{
    public void Configure(EntityTypeBuilder<Warehouse> builder)
    {
        builder.ToTable("warehouses");
        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(w => w.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(w => w.OrganizationUnitId).HasColumnName("unit_id");
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(w => w.OrganizationUnitId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(w => w.Code).HasMaxLength(MasterText.CodeMaxLength).IsRequired();
        builder.Property(w => w.Name).HasMaxLength(MasterText.NameMaxLength).IsRequired();
        builder.Property(w => w.Active).HasDefaultValue(true).HasSentinel(true);
        AuditColumns.Map(builder);
        builder.Property(w => w.RowVersion).IsRowVersion();
        builder.HasIndex(w => w.OrganizationUnitId).HasDatabaseName("ix_warehouses_unit_id");
    }
}

/// <summary>Locations (§8.6), branch-scoped by the warehouse's <c>unit_id</c>; <c>ux_locations_code_ci</c> is created in the migration.</summary>
internal sealed class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> builder)
    {
        builder.ToTable("locations", t =>
        {
            t.HasCheckConstraint("ck_locations_type", "type IN ('Showroom','Counter','Safe','Karigar','InTransit','Melting')");
            t.HasCheckConstraint("ck_locations_party", "(type = 'Karigar') = (party_id IS NOT NULL)");
        });
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(l => l.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Warehouse>().WithMany().HasForeignKey(l => l.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.OrganizationUnitId).HasColumnName("unit_id");
        builder.Property(l => l.Code).HasMaxLength(MasterText.CodeMaxLength).IsRequired();
        builder.Property(l => l.Name).HasMaxLength(MasterText.NameMaxLength).IsRequired();
        builder.Property(l => l.Type).HasMaxLength(10).IsRequired();
        builder.Property(l => l.Active).HasDefaultValue(true).HasSentinel(true);
        AuditColumns.Map(builder);
        builder.Property(l => l.RowVersion).IsRowVersion();
        builder.HasIndex(l => l.OrganizationUnitId).HasDatabaseName("ix_locations_unit_id");
        builder.HasIndex(l => new { l.WarehouseId, l.PartyId }).IsUnique().HasFilter("active AND type = 'Karigar'").HasDatabaseName("ux_locations_karigar");
        builder.HasIndex(l => l.WarehouseId).IsUnique().HasFilter("type = 'InTransit'").HasDatabaseName("ux_locations_transit");
    }
}

/// <summary>Board rates (§8.7): append-only; the creation pair only, no row version (trigger <c>board_rates_guard</c>).</summary>
internal sealed class BoardRateConfiguration : IEntityTypeConfiguration<BoardRate>
{
    public void Configure(EntityTypeBuilder<BoardRate> builder)
    {
        builder.ToTable("board_rates", t =>
        {
            t.HasCheckConstraint("ck_board_rates_rate", "rate_per_gram > 0");
            t.HasCheckConstraint("ck_board_rates_source", "source IN ('Manual','Derived')");
            t.HasCheckConstraint("ck_board_rates_basis", "(source = 'Derived') = (basis_rate_id IS NOT NULL)");
            t.HasCheckConstraint("ck_board_rates_status", "status IN ('PendingApproval','Active','Rejected')");
        });
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(r => r.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(r => r.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purity>().WithMany().HasForeignKey(r => r.PurityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BoardRate>().WithMany().HasForeignKey(r => r.BasisRateId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.RatePerGram).HasPrecision(19, 4);
        builder.Property(r => r.Source).HasMaxLength(10).IsRequired();
        builder.Property(r => r.Status).HasMaxLength(20).IsRequired().HasDefaultValue(RateStatuses.Active).HasSentinel(RateStatuses.Active);
        builder.Property(r => r.ApprovedBy).HasMaxLength(100);
        builder.Property(r => r.Note).HasMaxLength(BoardRate.NoteMaxLength);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CreatedBy).HasMaxLength(100);
        builder.Ignore(r => r.ModifiedAt);
        builder.Ignore(r => r.ModifiedBy);
        builder.HasIndex(r => new { r.OrganizationId, r.PurityId, r.RateDate, r.EffectiveAt })
            .IsDescending(false, false, false, true).HasFilter("status = 'Active'").HasDatabaseName("ix_board_rates_lookup");
        builder.HasIndex(r => new { r.OrganizationId, r.MetalId, r.RateDate }).HasDatabaseName("ix_board_rates_history");
        builder.HasIndex(r => r.EntryId).HasDatabaseName("ix_board_rates_entry_id");
        builder.HasIndex(r => r.ApprovalSubmissionId).HasDatabaseName("ix_board_rates_approval_submission_id");
    }
}

/// <summary>Rate locks (§8.8): immutable (trigger <c>rate_locks_guard</c>).</summary>
internal sealed class RateLockConfiguration : IEntityTypeConfiguration<RateLock>
{
    public void Configure(EntityTypeBuilder<RateLock> builder)
    {
        builder.ToTable("rate_locks");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.HasOne<InventoryOrganization>().WithMany().HasForeignKey(l => l.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Metal>().WithMany().HasForeignKey(l => l.MetalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purity>().WithMany().HasForeignKey(l => l.PurityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BoardRate>().WithMany().HasForeignKey(l => l.BoardRateId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.RatePerGram).HasPrecision(19, 4);
        builder.Property(l => l.OwnerType).HasMaxLength(RateLock.OwnerTypeMaxLength).IsRequired();
        builder.Property(l => l.CreatedAt).IsRequired();
        builder.Property(l => l.CreatedBy).HasMaxLength(100);
        builder.Ignore(l => l.ModifiedAt);
        builder.Ignore(l => l.ModifiedBy);
        builder.HasIndex(l => new { l.OwnerType, l.OwnerId, l.PurityId }).IsUnique().HasDatabaseName("ux_rate_locks_owner");
    }
}

/// <summary>The audit columns of the editable masters (<c>created_*</c>, <c>modified_*</c>).</summary>
internal static class AuditColumns
{
    public static void Map<T>(EntityTypeBuilder<T> builder)
        where T : Nexora.BuildingBlocks.Domain.AuditableAggregateRoot<Guid>
    {
        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.CreatedBy).HasMaxLength(100);
        builder.Property(e => e.ModifiedBy).HasMaxLength(100);
    }
}
