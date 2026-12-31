using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "metal_cost_pools",
                schema: "inventory",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false, defaultValue: 0m),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_metal_cost_pools", x => new { x.organization_id, x.metal_id });
                    table.CheckConstraint("ck_metal_cost_pools_empty", "fine_weight > 0 OR value = 0");
                    table.CheckConstraint("ck_metal_cost_pools_values", "fine_weight >= 0 AND value >= 0");
                    table.ForeignKey(
                        name: "fk_metal_cost_pools_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_metal_cost_pools_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_code_sequences",
                schema: "inventory",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    next_value = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_code_sequences", x => new { x.organization_id, x.unit_id, x.kind });
                    table.CheckConstraint("ck_stock_code_sequences_kind", "kind IN ('Tag','Lot')");
                    table.CheckConstraint("ck_stock_code_sequences_next", "next_value >= 1");
                    table.ForeignKey(
                        name: "fk_stock_code_sequences_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_code_sequences_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_document_sequences",
                schema: "inventory",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    scope_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    next_value = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_document_sequences", x => new { x.organization_id, x.document_type, x.scope_unit_id, x.year_id });
                    table.CheckConstraint("ck_stock_document_sequences_next", "next_value >= 1");
                    table.ForeignKey(
                        name: "fk_stock_document_sequences_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_accounting_events",
                schema: "inventory",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "Pending"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    reason_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    answered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_accounting_events", x => x.event_id);
                    table.CheckConstraint("ck_stock_accounting_events_status", "status IN ('Pending','Posted','Failed')");
                    table.ForeignKey(
                        name: "fk_stock_accounting_events_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_document_lines",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    direction = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    design_id = table.Column<Guid>(type: "uuid", nullable: true),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    stone_details = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    stone_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    counted_gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    counted_found = table.Column<bool>(type: "boolean", nullable: true),
                    huid = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                    cost_metal = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    cost_making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    cost_stone = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    cost_hallmark = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    cost_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_document_lines", x => x.id);
                    table.CheckConstraint("ck_stock_document_lines_cost", "(cost_metal IS NULL OR cost_metal >= 0) AND (cost_making IS NULL OR cost_making >= 0) AND (cost_stone IS NULL OR cost_stone >= 0) AND (cost_hallmark IS NULL OR cost_hallmark >= 0) AND (cost_value IS NULL OR cost_value >= 0)");
                    table.CheckConstraint("ck_stock_document_lines_direction", "direction IN ('In','Out')");
                    table.CheckConstraint("ck_stock_document_lines_huid", "huid IS NULL OR huid ~ '^[A-Z0-9]{6}$'");
                    table.CheckConstraint("ck_stock_document_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_stock_document_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
                    table.CheckConstraint("ck_stock_document_lines_weights", "(gross_weight IS NULL OR gross_weight >= 0) AND (stone_weight IS NULL OR stone_weight >= 0) AND (net_weight IS NULL OR net_weight >= 0) AND (fine_weight IS NULL OR fine_weight >= 0) AND (counted_gross_weight IS NULL OR counted_gross_weight >= 0)");
                    table.ForeignKey(
                        name: "fk_stock_document_lines_designs_design_id",
                        column: x => x.design_id,
                        principalSchema: "inventory",
                        principalTable: "designs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_item_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "inventory",
                        principalTable: "item_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_locations_location_id",
                        column: x => x.location_id,
                        principalSchema: "inventory",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_document_lines_purities_purity_id",
                        column: x => x.purity_id,
                        principalSchema: "inventory",
                        principalTable: "purities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_documents",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    target_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_count_id = table.Column<Guid>(type: "uuid", nullable: true),
                    total_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    received_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dispatched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_documents", x => x.id);
                    table.CheckConstraint("ck_stock_documents_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_stock_documents_status", "status IN ('Draft','Submitted','Posted','Dispatched','Received','Rejected','Cancelled','Open','Closed')");
                    table.CheckConstraint("ck_stock_documents_type", "document_type IN ('Receipt','Tagging','Transfer','Adjustment','Melt','Count')");
                    table.CheckConstraint("ck_stock_documents_value", "total_value >= 0");
                    table.ForeignKey(
                        name: "fk_stock_documents_locations_source_location_id",
                        column: x => x.source_location_id,
                        principalSchema: "inventory",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_locations_target_location_id",
                        column: x => x.target_location_id,
                        principalSchema: "inventory",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_documents_stock_documents_source_count_id",
                        column: x => x.source_count_id,
                        principalSchema: "inventory",
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_lots",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lot_no = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    valuation = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    open_gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    open_fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    cost_received = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    open_cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "Open"),
                    source_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_lots", x => x.id);
                    table.CheckConstraint("ck_stock_lots_closed", "status = 'Open' OR open_fine_weight = 0");
                    table.CheckConstraint("ck_stock_lots_cost", "cost_received >= 0 AND open_cost >= 0 AND open_cost <= cost_received AND (valuation = 'Specific' OR (cost_received = 0 AND open_cost = 0))");
                    table.CheckConstraint("ck_stock_lots_open", "open_gross_weight >= 0 AND open_gross_weight <= gross_weight AND open_fine_weight >= 0 AND open_fine_weight <= fine_weight");
                    table.CheckConstraint("ck_stock_lots_purity", "purity_percent > 0 AND purity_percent <= 100");
                    table.CheckConstraint("ck_stock_lots_status", "status IN ('Open','Closed')");
                    table.CheckConstraint("ck_stock_lots_valuation", "valuation IN ('Average','Specific')");
                    table.CheckConstraint("ck_stock_lots_weights", "gross_weight > 0 AND fine_weight > 0");
                    table.ForeignKey(
                        name: "fk_stock_lots_item_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "inventory",
                        principalTable: "item_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lots_locations_location_id",
                        column: x => x.location_id,
                        principalSchema: "inventory",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lots_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lots_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lots_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lots_purities_purity_id",
                        column: x => x.purity_id,
                        principalSchema: "inventory",
                        principalTable: "purities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_lots_stock_documents_source_document_id",
                        column: x => x.source_document_id,
                        principalSchema: "inventory",
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_pieces",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tag_no = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    design_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    stone_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    stone_details = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    huid = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                    hallmarked_on = table.Column<DateOnly>(type: "date", nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "InStock"),
                    cost_metal = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cost_making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cost_stone = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cost_hallmark = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cost_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    source_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_pieces", x => x.id);
                    table.CheckConstraint("ck_stock_pieces_cost", "cost_metal >= 0 AND cost_making >= 0 AND cost_stone >= 0 AND cost_hallmark >= 0 AND cost_total = cost_metal + cost_making + cost_stone + cost_hallmark");
                    table.CheckConstraint("ck_stock_pieces_huid", "huid IS NULL OR huid ~ '^[A-Z0-9]{6}$'");
                    table.CheckConstraint("ck_stock_pieces_purity", "purity_percent > 0 AND purity_percent <= 100");
                    table.CheckConstraint("ck_stock_pieces_status", "status IN ('InStock','Reserved','InTransit','OnApproval','WithKarigar','Sold','Melted','WrittenOff')");
                    table.CheckConstraint("ck_stock_pieces_tag", "tag_no ~ '^[A-Za-z0-9-]{1,30}$'");
                    table.CheckConstraint("ck_stock_pieces_weights", "gross_weight > 0 AND stone_weight >= 0 AND net_weight > 0 AND net_weight = gross_weight - stone_weight AND fine_weight > 0");
                    table.ForeignKey(
                        name: "fk_stock_pieces_designs_design_id",
                        column: x => x.design_id,
                        principalSchema: "inventory",
                        principalTable: "designs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_item_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "inventory",
                        principalTable: "item_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_locations_location_id",
                        column: x => x.location_id,
                        principalSchema: "inventory",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_metals_metal_id",
                        column: x => x.metal_id,
                        principalSchema: "inventory",
                        principalTable: "metals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_purities_purity_id",
                        column: x => x.purity_id,
                        principalSchema: "inventory",
                        principalTable: "purities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_stock_documents_source_document_id",
                        column: x => x.source_document_id,
                        principalSchema: "inventory",
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_pieces_stock_lots_source_lot_id",
                        column: x => x.source_lot_id,
                        principalSchema: "inventory",
                        principalTable: "stock_lots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    movement_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    from_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pieces = table.Column<short>(type: "smallint", nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    cost_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movements", x => x.id);
                    table.CheckConstraint("ck_stock_movements_item", "(piece_id IS NULL) <> (lot_id IS NULL)");
                    table.CheckConstraint("ck_stock_movements_locations", "(from_location_id IS NOT NULL OR to_location_id IS NOT NULL) AND (from_location_id IS NULL OR to_location_id IS NULL OR from_location_id <> to_location_id)");
                    table.CheckConstraint("ck_stock_movements_pieces", "(piece_id IS NOT NULL AND pieces = 1) OR (piece_id IS NULL AND pieces = 0)");
                    table.CheckConstraint("ck_stock_movements_type", "movement_type IN ('Receipt','TagIssue','TagReceipt','TransferOut','TransferIn','Move','AdjustmentIn','AdjustmentOut','MeltIssue','MeltReceipt','PurchaseReceipt','PurchaseReturn','SaleIssue','SaleReturn','JobWorkIssue','JobWorkReceipt','SettlementIssue')");
                    table.CheckConstraint("ck_stock_movements_weights", "gross_weight >= 0 AND net_weight >= 0 AND fine_weight > 0 AND cost_value >= 0");
                    table.ForeignKey(
                        name: "fk_stock_movements_locations_from_location_id",
                        column: x => x.from_location_id,
                        principalSchema: "inventory",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_locations_to_location_id",
                        column: x => x.to_location_id,
                        principalSchema: "inventory",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_stock_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "inventory",
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_stock_lots_lot_id",
                        column: x => x.lot_id,
                        principalSchema: "inventory",
                        principalTable: "stock_lots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_stock_pieces_piece_id",
                        column: x => x.piece_id,
                        principalSchema: "inventory",
                        principalTable: "stock_pieces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_reservations",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reserved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    release_reason = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_reservations", x => x.id);
                    table.CheckConstraint("ck_stock_reservations_reason", "release_reason IS NULL OR release_reason IN ('Owner','Expired','Issued')");
                    table.CheckConstraint("ck_stock_reservations_release", "(released_at IS NULL) = (release_reason IS NULL)");
                    table.ForeignKey(
                        name: "fk_stock_reservations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_reservations_stock_pieces_piece_id",
                        column: x => x.piece_id,
                        principalSchema: "inventory",
                        principalTable: "stock_pieces",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_metal_cost_pools_metal_id",
                schema: "inventory",
                table: "metal_cost_pools",
                column: "metal_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_accounting_events_document_id",
                schema: "inventory",
                table: "stock_accounting_events",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_accounting_events_organization_id",
                schema: "inventory",
                table: "stock_accounting_events",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_code_sequences_unit_id",
                schema: "inventory",
                table: "stock_code_sequences",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_category_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_design_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "design_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_location_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_lot_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "lot_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_metal_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "metal_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_piece_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "piece_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_purity_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "purity_id");

            migrationBuilder.CreateIndex(
                name: "ux_stock_document_lines_no",
                schema: "inventory",
                table: "stock_document_lines",
                columns: new[] { "document_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_approval_submission_id",
                schema: "inventory",
                table: "stock_documents",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_source_count_id",
                schema: "inventory",
                table: "stock_documents",
                column: "source_count_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_source_lot_id",
                schema: "inventory",
                table: "stock_documents",
                column: "source_lot_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_target_location_id",
                schema: "inventory",
                table: "stock_documents",
                column: "target_location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_target_unit_id",
                schema: "inventory",
                table: "stock_documents",
                column: "target_unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_unit_id",
                schema: "inventory",
                table: "stock_documents",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_stock_documents_number",
                schema: "inventory",
                table: "stock_documents",
                columns: new[] { "organization_id", "document_type", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_stock_documents_open_count",
                schema: "inventory",
                table: "stock_documents",
                column: "source_location_id",
                unique: true,
                filter: "document_type = 'Count' AND status = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_category_id",
                schema: "inventory",
                table: "stock_lots",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_location_status",
                schema: "inventory",
                table: "stock_lots",
                columns: new[] { "location_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_metal_id",
                schema: "inventory",
                table: "stock_lots",
                column: "metal_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_organization_id",
                schema: "inventory",
                table: "stock_lots",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_purity_id",
                schema: "inventory",
                table: "stock_lots",
                column: "purity_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_source_document_id",
                schema: "inventory",
                table: "stock_lots",
                column: "source_document_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_lots_unit_id",
                schema: "inventory",
                table: "stock_lots",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_document_id",
                schema: "inventory",
                table: "stock_movements",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_from_location_id",
                schema: "inventory",
                table: "stock_movements",
                column: "from_location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_lot_id",
                schema: "inventory",
                table: "stock_movements",
                column: "lot_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_org_date",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "organization_id", "business_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_piece_id",
                schema: "inventory",
                table: "stock_movements",
                column: "piece_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_to_location_id",
                schema: "inventory",
                table: "stock_movements",
                column: "to_location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_unit_id",
                schema: "inventory",
                table: "stock_movements",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_stock_movements_source_event",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "source_event_id", "line_no" },
                unique: true,
                filter: "source_event_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_category_id",
                schema: "inventory",
                table: "stock_pieces",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_design_id",
                schema: "inventory",
                table: "stock_pieces",
                column: "design_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_location_status",
                schema: "inventory",
                table: "stock_pieces",
                columns: new[] { "location_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_metal_id",
                schema: "inventory",
                table: "stock_pieces",
                column: "metal_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_purity_id",
                schema: "inventory",
                table: "stock_pieces",
                column: "purity_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_source_document_id",
                schema: "inventory",
                table: "stock_pieces",
                column: "source_document_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_source_lot_id",
                schema: "inventory",
                table: "stock_pieces",
                column: "source_lot_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_pieces_unit_status",
                schema: "inventory",
                table: "stock_pieces",
                columns: new[] { "unit_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_stock_pieces_huid",
                schema: "inventory",
                table: "stock_pieces",
                columns: new[] { "organization_id", "huid" },
                unique: true,
                filter: "huid IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_stock_reservations_expiry",
                schema: "inventory",
                table: "stock_reservations",
                column: "expires_at",
                filter: "released_at IS NULL AND expires_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_stock_reservations_organization_id",
                schema: "inventory",
                table: "stock_reservations",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_reservations_owner",
                schema: "inventory",
                table: "stock_reservations",
                columns: new[] { "owner_type", "owner_id" },
                filter: "released_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_stock_reservations_active",
                schema: "inventory",
                table: "stock_reservations",
                column: "piece_id",
                unique: true,
                filter: "released_at IS NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_stock_accounting_events_stock_documents_document_id",
                schema: "inventory",
                table: "stock_accounting_events",
                column: "document_id",
                principalSchema: "inventory",
                principalTable: "stock_documents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_stock_document_lines_stock_documents_document_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "document_id",
                principalSchema: "inventory",
                principalTable: "stock_documents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_stock_document_lines_stock_lots_lot_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "lot_id",
                principalSchema: "inventory",
                principalTable: "stock_lots",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_stock_document_lines_stock_pieces_piece_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "piece_id",
                principalSchema: "inventory",
                principalTable: "stock_pieces",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_stock_documents_stock_lots_source_lot_id",
                schema: "inventory",
                table: "stock_documents",
                column: "source_lot_id",
                principalSchema: "inventory",
                principalTable: "stock_lots",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Expression indexes (Phase4_Database_Design.md §10.3, §10.4).
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_stock_pieces_tag_ci ON inventory.stock_pieces (organization_id, lower(tag_no));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_stock_lots_no_ci ON inventory.stock_lots (organization_id, lower(lot_no));");
            migrationBuilder.Sql("CREATE INDEX ix_stock_pieces_search ON inventory.stock_pieces USING gin ((tag_no || ' ' || description) gin_trgm_ops);");

            // Guard triggers (§10.2–§10.6). As built: draft lines may be deleted (a draft's lines are replaced on edit) and a lot's
            // received weights and cost may grow (an adjustment into an existing lot).
            migrationBuilder.Sql(
                """
                CREATE FUNCTION inventory.guard_stock_document() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['accounting_status','modified_at','modified_by'];
                DECLARE receipt text[] := ARRAY['status','received_by','received_at','accounting_status','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Stock documents are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Received','Closed','Rejected','Cancelled') AND (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Stock document % is %; only its accounting status changes.', OLD.id, OLD.status;
                  END IF;
                  IF OLD.status = 'Dispatched' AND (NEW.status NOT IN ('Dispatched','Received') OR (to_jsonb(NEW) - receipt) <> (to_jsonb(OLD) - receipt)) THEN
                    RAISE EXCEPTION 'record_immutable: Dispatched transfer % can only be received.', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER stock_documents_guard BEFORE UPDATE OR DELETE ON inventory.stock_documents
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_stock_document();

                CREATE FUNCTION inventory.guard_stock_document_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                BEGIN
                  SELECT status INTO parent_status FROM inventory.stock_documents WHERE id = OLD.document_id;
                  IF TG_OP = 'DELETE' THEN
                    IF parent_status = 'Draft' THEN
                      RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a % document are never removed.', parent_status;
                  END IF;
                  IF parent_status NOT IN ('Draft','Open','Submitted') THEN
                    RAISE EXCEPTION 'record_immutable: Lines of a % document cannot be changed.', parent_status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER stock_document_lines_guard BEFORE UPDATE OR DELETE ON inventory.stock_document_lines
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_stock_document_line();

                CREATE FUNCTION inventory.guard_stock_piece() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE mutable text[] := ARRAY['status','location_id','unit_id','huid','hallmarked_on','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Pieces are never removed.';
                  END IF;
                  IF (to_jsonb(NEW) - mutable) <> (to_jsonb(OLD) - mutable) THEN
                    RAISE EXCEPTION 'record_immutable: Weights, purity, category and cost of piece % never change.', OLD.tag_no;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER stock_pieces_guard BEFORE UPDATE OR DELETE ON inventory.stock_pieces
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_stock_piece();

                CREATE FUNCTION inventory.guard_stock_lot() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE mutable text[] := ARRAY['open_gross_weight','open_fine_weight','open_cost','status','location_id','gross_weight','fine_weight','cost_received','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Lots are never removed.';
                  END IF;
                  IF (to_jsonb(NEW) - mutable) <> (to_jsonb(OLD) - mutable)
                     OR NEW.gross_weight < OLD.gross_weight OR NEW.fine_weight < OLD.fine_weight OR NEW.cost_received < OLD.cost_received THEN
                    RAISE EXCEPTION 'record_immutable: Lot % changes only its open weights, status and location (received weights may only grow).', OLD.lot_no;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER stock_lots_guard BEFORE UPDATE OR DELETE ON inventory.stock_lots
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_stock_lot();

                CREATE FUNCTION inventory.guard_stock_movement() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  RAISE EXCEPTION 'record_immutable: Stock movements are never changed or removed.';
                END $$;

                CREATE TRIGGER stock_movements_guard BEFORE UPDATE OR DELETE ON inventory.stock_movements
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_stock_movement();

                CREATE FUNCTION inventory.guard_stock_reservation() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['released_at','release_reason'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Reservations are never removed.';
                  END IF;
                  IF OLD.released_at IS NOT NULL OR NEW.released_at IS NULL OR (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Reservation % can only be released once.', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER stock_reservations_guard BEFORE UPDATE OR DELETE ON inventory.stock_reservations
                  FOR EACH ROW EXECUTE FUNCTION inventory.guard_stock_reservation();
                """);
            migrationBuilder.Sql(
                """
                GRANT SELECT, INSERT, UPDATE ON inventory.stock_documents, inventory.stock_document_lines, inventory.stock_pieces, inventory.stock_lots,
                  inventory.metal_cost_pools, inventory.stock_movements, inventory.stock_reservations, inventory.stock_document_sequences,
                  inventory.stock_code_sequences, inventory.stock_accounting_events TO nexora_inventory_app;
                GRANT DELETE ON inventory.stock_document_lines TO nexora_inventory_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_stock_reservation() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_stock_movement() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_stock_lot() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_stock_piece() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_stock_document_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS inventory.guard_stock_document() CASCADE;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ix_stock_pieces_search;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_stock_lots_no_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS inventory.ux_stock_pieces_tag_ci;");

            migrationBuilder.DropForeignKey(
                name: "fk_stock_lots_stock_documents_source_document_id",
                schema: "inventory",
                table: "stock_lots");

            migrationBuilder.DropTable(
                name: "metal_cost_pools",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_accounting_events",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_code_sequences",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_document_lines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_document_sequences",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_movements",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_reservations",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_pieces",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_documents",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_lots",
                schema: "inventory");
        }
    }
}
