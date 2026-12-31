using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "inventory");

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_financial_entity = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    base_currency_code = table.Column<string>(type: "char(3)", nullable: true),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organizations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "processed_integration_events",
                schema: "inventory",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consumer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_integration_events", x => new { x.event_id, x.consumer });
                });

            migrationBuilder.CreateTable(
                name: "design_code_sequences",
                schema: "inventory",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    next_value = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_design_code_sequences", x => x.organization_id);
                    table.CheckConstraint("ck_design_code_sequences_next", "next_value >= 1");
                    table.ForeignKey(
                        name: "fk_design_code_sequences_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "metals",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    weight_unit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "g"),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_metals", x => x.id);
                    table.CheckConstraint("ck_metals_weight_unit", "weight_unit = 'g'");
                    table.ForeignKey(
                        name: "fk_metals_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "warehouses",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_warehouses", x => x.id);
                    table.ForeignKey(
                        name: "fk_warehouses_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_warehouses_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purities",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    is_rate_basis = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    rate_mode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "Derived"),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purities", x => x.id);
                    table.CheckConstraint("ck_purities_basis_derived", "NOT is_rate_basis OR rate_mode = 'Derived'");
                    table.CheckConstraint("ck_purities_percent", "purity_percent > 0 AND purity_percent <= 100");
                    table.CheckConstraint("ck_purities_rate_mode", "rate_mode IN ('Derived','Manual')");
                    table.ForeignKey(
                        name: "fk_purities_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purities_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "locations",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_locations", x => x.id);
                    table.CheckConstraint("ck_locations_party", "(type = 'Karigar') = (party_id IS NOT NULL)");
                    table.CheckConstraint("ck_locations_type", "type IN ('Showroom','Counter','Safe','Karigar','InTransit','Melting')");
                    table.ForeignKey(
                        name: "fk_locations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_locations_warehouses_warehouse_id",
                        column: x => x.warehouse_id,
                        principalSchema: "inventory",
                        principalTable: "warehouses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "board_rates",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rate_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate_date = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    basis_rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Active"),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_board_rates", x => x.id);
                    table.CheckConstraint("ck_board_rates_basis", "(source = 'Derived') = (basis_rate_id IS NOT NULL)");
                    table.CheckConstraint("ck_board_rates_rate", "rate_per_gram > 0");
                    table.CheckConstraint("ck_board_rates_source", "source IN ('Manual','Derived')");
                    table.CheckConstraint("ck_board_rates_status", "status IN ('PendingApproval','Active','Rejected')");
                    table.ForeignKey(
                        name: "fk_board_rates_board_rates_basis_rate_id",
                        column: x => x.basis_rate_id,
                        principalSchema: "inventory",
                        principalTable: "board_rates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_board_rates_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_board_rates_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_board_rates_purities_purity_id",
                        column: x => x.purity_id,
                        principalSchema: "inventory",
                        principalTable: "purities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "item_categories",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    making_basis = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "PerGram"),
                    making_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    wastage_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    hallmark_charge = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    huid_required = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    hsn_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    tax_code_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_categories", x => x.id);
                    table.CheckConstraint("ck_item_categories_hallmark", "hallmark_charge >= 0");
                    table.CheckConstraint("ck_item_categories_hsn", "hsn_code IS NULL OR hsn_code ~ '^[0-9]{4,8}$'");
                    table.CheckConstraint("ck_item_categories_huid", "NOT huid_required OR kind = 'Jewellery'");
                    table.CheckConstraint("ck_item_categories_kind", "kind IN ('Jewellery','Metal','Stone','Service')");
                    table.CheckConstraint("ck_item_categories_making", "making_value >= 0 AND (making_basis <> 'PercentOfMetal' OR making_value <= 100)");
                    table.CheckConstraint("ck_item_categories_making_basis", "making_basis IN ('PerGram','Fixed','PercentOfMetal')");
                    table.CheckConstraint("ck_item_categories_metal", "(kind IN ('Jewellery','Metal')) = (metal_id IS NOT NULL AND purity_id IS NOT NULL)");
                    table.CheckConstraint("ck_item_categories_wastage", "wastage_percent BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "fk_item_categories_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_item_categories_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_item_categories_purities_purity_id",
                        column: x => x.purity_id,
                        principalSchema: "inventory",
                        principalTable: "purities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rate_locks",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    board_rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rate_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    owner_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rate_locks", x => x.id);
                    table.ForeignKey(
                        name: "fk_rate_locks_board_rates_board_rate_id",
                        column: x => x.board_rate_id,
                        principalSchema: "inventory",
                        principalTable: "board_rates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rate_locks_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rate_locks_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rate_locks_purities_purity_id",
                        column: x => x.purity_id,
                        principalSchema: "inventory",
                        principalTable: "purities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "designs",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    est_net_weight_min = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    est_net_weight_max = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    making_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    wastage_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_designs", x => x.id);
                    table.CheckConstraint("ck_designs_making", "making_value IS NULL OR making_value >= 0");
                    table.CheckConstraint("ck_designs_wastage", "wastage_percent IS NULL OR wastage_percent BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_designs_weights", "(est_net_weight_min IS NULL OR est_net_weight_min >= 0) AND (est_net_weight_max IS NULL OR est_net_weight_max >= 0) AND (est_net_weight_min IS NULL OR est_net_weight_max IS NULL OR est_net_weight_max >= est_net_weight_min)");
                    table.ForeignKey(
                        name: "fk_designs_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "inventory",
                        principalTable: "item_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_designs_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_approval_submission_id",
                schema: "inventory",
                table: "board_rates",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_basis_rate_id",
                schema: "inventory",
                table: "board_rates",
                column: "basis_rate_id");

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_entry_id",
                schema: "inventory",
                table: "board_rates",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_history",
                schema: "inventory",
                table: "board_rates",
                columns: new[] { "organization_id", "metal_id", "rate_date" });

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_lookup",
                schema: "inventory",
                table: "board_rates",
                columns: new[] { "organization_id", "purity_id", "rate_date", "effective_at" },
                descending: new[] { false, false, false, true },
                filter: "status = 'Active'");

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_metal_id",
                schema: "inventory",
                table: "board_rates",
                column: "metal_id");

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_purity_id",
                schema: "inventory",
                table: "board_rates",
                column: "purity_id");

            migrationBuilder.CreateIndex(
                name: "ix_designs_category_id",
                schema: "inventory",
                table: "designs",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_designs_organization_id",
                schema: "inventory",
                table: "designs",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_item_categories_metal_id",
                schema: "inventory",
                table: "item_categories",
                column: "metal_id");

            migrationBuilder.CreateIndex(
                name: "ix_item_categories_organization_id_active",
                schema: "inventory",
                table: "item_categories",
                columns: new[] { "organization_id", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_item_categories_purity_id",
                schema: "inventory",
                table: "item_categories",
                column: "purity_id");

            migrationBuilder.CreateIndex(
                name: "ix_locations_organization_id",
                schema: "inventory",
                table: "locations",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_locations_unit_id",
                schema: "inventory",
                table: "locations",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_locations_karigar",
                schema: "inventory",
                table: "locations",
                columns: new[] { "warehouse_id", "party_id" },
                unique: true,
                filter: "active AND type = 'Karigar'");

            migrationBuilder.CreateIndex(
                name: "ux_locations_transit",
                schema: "inventory",
                table: "locations",
                column: "warehouse_id",
                unique: true,
                filter: "type = 'InTransit'");

            migrationBuilder.CreateIndex(
                name: "ix_metals_organization_id",
                schema: "inventory",
                table: "metals",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_organizations_path",
                schema: "inventory",
                table: "organizations",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_purities_organization_id",
                schema: "inventory",
                table: "purities",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ux_purities_basis",
                schema: "inventory",
                table: "purities",
                column: "metal_id",
                unique: true,
                filter: "is_rate_basis AND active");

            migrationBuilder.CreateIndex(
                name: "ix_rate_locks_board_rate_id",
                schema: "inventory",
                table: "rate_locks",
                column: "board_rate_id");

            migrationBuilder.CreateIndex(
                name: "ix_rate_locks_metal_id",
                schema: "inventory",
                table: "rate_locks",
                column: "metal_id");

            migrationBuilder.CreateIndex(
                name: "ix_rate_locks_organization_id",
                schema: "inventory",
                table: "rate_locks",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_rate_locks_purity_id",
                schema: "inventory",
                table: "rate_locks",
                column: "purity_id");

            migrationBuilder.CreateIndex(
                name: "ux_rate_locks_owner",
                schema: "inventory",
                table: "rate_locks",
                columns: new[] { "owner_type", "owner_id", "purity_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_warehouses_organization_id",
                schema: "inventory",
                table: "warehouses",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_warehouses_unit_id",
                schema: "inventory",
                table: "warehouses",
                column: "unit_id");

            // Phase4_Database_Design.md §8: expression and trigram indexes, guard triggers, runtime-role grants.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_metals_code_ci ON inventory.metals (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_purities_code_ci ON inventory.purities (metal_id, lower(code));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_item_categories_code_ci ON inventory.item_categories (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_designs_code_ci ON inventory.designs (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE INDEX ix_designs_search ON inventory.designs USING gin ((lower(code) || ' ' || lower(name)) gin_trgm_ops);");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_warehouses_code_ci ON inventory.warehouses (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_locations_code_ci ON inventory.locations (warehouse_id, lower(code));");
            migrationBuilder.Sql(
                """
                CREATE FUNCTION inventory.guard_board_rate() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['status','approved_by','approved_at'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Board rates are never removed.';
                  END IF;
                  IF OLD.status <> 'PendingApproval' OR NEW.status = 'PendingApproval' OR (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Board rate % cannot be changed; only a pending rate is approved or rejected once.', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER board_rates_guard BEFORE UPDATE OR DELETE ON inventory.board_rates
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_board_rate();

                CREATE FUNCTION inventory.guard_rate_lock() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  RAISE EXCEPTION 'record_immutable: Rate locks are never changed or removed.';
                END $$;

                CREATE TRIGGER rate_locks_guard BEFORE UPDATE OR DELETE ON inventory.rate_locks
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_rate_lock();
                """);
            migrationBuilder.Sql(
                """
                REVOKE ALL ON SCHEMA inventory FROM PUBLIC;
                GRANT USAGE ON SCHEMA inventory TO nexora_inventory_app;
                GRANT SELECT, INSERT, UPDATE ON inventory.organizations, inventory.metals, inventory.purities, inventory.item_categories, inventory.designs,
                  inventory.design_code_sequences, inventory.warehouses, inventory.locations, inventory.board_rates, inventory.rate_locks TO nexora_inventory_app;
                GRANT SELECT, INSERT, DELETE ON inventory.processed_integration_events TO nexora_inventory_app;

                CREATE SCHEMA IF NOT EXISTS wolverine;
                REVOKE ALL ON SCHEMA wolverine FROM PUBLIC;
                GRANT USAGE, CREATE ON SCHEMA wolverine TO nexora_inventory_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_rate_lock() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_board_rate() CASCADE;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_locations_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_warehouses_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ix_designs_search;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_designs_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_item_categories_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_purities_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_metals_code_ci;");

            migrationBuilder.DropTable(
                name: "design_code_sequences",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "designs",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "locations",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "rate_locks",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "item_categories",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "warehouses",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "board_rates",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "purities",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "metals",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "organizations",
                schema: "inventory");
        }
    }
}
