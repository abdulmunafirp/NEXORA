using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationalStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.CreateTable(
                name: "board_rates",
                schema: "reporting",
                columns: table => new
                {
                    rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    rate_date = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    rate_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    approved_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_board_rates", x => x.rate_id);
                });

            migrationBuilder.CreateTable(
                name: "inventory_categories",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_categories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "inventory_locations",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    location_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_locations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "inventory_metals",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_metals", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "inventory_purities",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    is_basis = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inventory_purities", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "karigar_metal_entries",
                schema: "reporting",
                columns: table => new
                {
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    document_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    debit_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    credit_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    owed_value_change = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_karigar_metal_entries", x => x.entry_id);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                schema: "reporting",
                columns: table => new
                {
                    movement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    movement_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tag_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pieces = table.Column<short>(type: "smallint", nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    cost_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    valuation_method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movements", x => x.movement_id);
                    table.CheckConstraint("ck_stock_movements_valuation", "valuation_method IN ('Specific','Average')");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem','Reference','Allocation','OperationalDocument','OperationalOrder','OperationalStock','KarigarMetal','BoardRate')");

            migrationBuilder.CreateIndex(
                name: "ix_board_rates_org_metal_date",
                schema: "reporting",
                table: "board_rates",
                columns: new[] { "organization_id", "metal_id", "rate_date", "effective_at" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_categories_org",
                schema: "reporting",
                table: "inventory_categories",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_inventory_locations_org_unit",
                schema: "reporting",
                table: "inventory_locations",
                columns: new[] { "organization_id", "unit_id" });

            migrationBuilder.CreateIndex(
                name: "ix_inventory_metals_org",
                schema: "reporting",
                table: "inventory_metals",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_inventory_purities_org_metal",
                schema: "reporting",
                table: "inventory_purities",
                columns: new[] { "organization_id", "metal_id" });

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_entries_document",
                schema: "reporting",
                table: "karigar_metal_entries",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_entries_party",
                schema: "reporting",
                table: "karigar_metal_entries",
                columns: new[] { "organization_id", "party_id", "metal_id", "entry_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_document",
                schema: "reporting",
                table: "stock_movements",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_from_location",
                schema: "reporting",
                table: "stock_movements",
                columns: new[] { "organization_id", "from_location_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_lot",
                schema: "reporting",
                table: "stock_movements",
                column: "lot_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_org_date",
                schema: "reporting",
                table: "stock_movements",
                columns: new[] { "organization_id", "business_date", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_piece",
                schema: "reporting",
                table: "stock_movements",
                column: "piece_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_pool",
                schema: "reporting",
                table: "stock_movements",
                columns: new[] { "organization_id", "metal_id", "valuation_method", "business_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_to_location",
                schema: "reporting",
                table: "stock_movements",
                columns: new[] { "organization_id", "to_location_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "board_rates",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "inventory_categories",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "inventory_locations",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "inventory_metals",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "inventory_purities",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "karigar_metal_entries",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "stock_movements",
                schema: "reporting");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem','Reference','Allocation','OperationalDocument','OperationalOrder')");
        }
    }
}
