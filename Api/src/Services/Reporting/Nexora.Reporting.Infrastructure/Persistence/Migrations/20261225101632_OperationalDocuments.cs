using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationalDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.DropIndex(
                name: "ux_rebuild_runs_running",
                schema: "reporting",
                table: "rebuild_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "operational_last_event_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "operational_loaded_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operational_resync_requested",
                schema: "reporting",
                table: "reporting_companies",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "operational_resync_requested_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "operational_status",
                schema: "reporting",
                table: "reporting_companies",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "NotLoaded");

            migrationBuilder.CreateTable(
                name: "purchase_documents",
                schema: "reporting",
                columns: table => new
                {
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    supplier_bill_no = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    b2b = table.Column<bool>(type: "boolean", nullable: false),
                    inter_state = table.Column<bool>(type: "boolean", nullable: false),
                    registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    state_code = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    tax_treatment = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    original_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    original_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    utgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cess = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    round_off = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_documents", x => x.document_id);
                    table.CheckConstraint("ck_purchase_documents_type", "document_type IN ('Bill','Return')");
                });

            migrationBuilder.CreateTable(
                name: "sales_documents",
                schema: "reporting",
                columns: table => new
                {
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_walk_in = table.Column<bool>(type: "boolean", nullable: false),
                    b2b = table.Column<bool>(type: "boolean", nullable: false),
                    inter_state = table.Column<bool>(type: "boolean", nullable: false),
                    registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    state_code = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    order_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    original_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    original_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    metal_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    value_addition = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    stones = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    hallmarking = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    service_charges = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    utgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cess = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    round_off = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    pieces = table.Column<int>(type: "integer", nullable: false),
                    tender_summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_documents", x => x.document_id);
                    table.CheckConstraint("ck_sales_documents_type", "document_type IN ('Invoice','Return')");
                });

            migrationBuilder.CreateTable(
                name: "sales_orders",
                schema: "reporting",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    snapshot_version = table.Column<long>(type: "bigint", nullable: false),
                    order_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    order_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    booking_date = table.Column<DateOnly>(type: "date", nullable: false),
                    promised_date = table.Column<DateOnly>(type: "date", nullable: false),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    karigar_id = table.Column<Guid>(type: "uuid", nullable: true),
                    karigar_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    job_order_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    job_order_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    rate_option = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    locked_net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    invoiced_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    est_net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    est_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    advance_held = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    seen_run_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_orders", x => x.order_id);
                });

            migrationBuilder.CreateTable(
                name: "tax_regions",
                schema: "reporting",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state_code = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_regions", x => new { x.organization_id, x.state_code });
                });

            migrationBuilder.CreateTable(
                name: "purchase_document_lines",
                schema: "reporting",
                columns: table => new
                {
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    line_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    tax_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    tax_rate_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    gross_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    stone_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    fine_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    utgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cess = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_document_lines", x => new { x.document_id, x.line_no });
                    table.ForeignKey(
                        name: "fk_purchase_document_lines_purchase_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "reporting",
                        principalTable: "purchase_documents",
                        principalColumn: "document_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_document_lines",
                schema: "reporting",
                columns: table => new
                {
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    line_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tag_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    tax_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    tax_rate_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    pieces = table.Column<int>(type: "integer", nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    stone_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    rate_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    metal_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    value_addition = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    stones = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    hallmarking = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    service_charge = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    sgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    utgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    igst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cess = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    line_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_document_lines", x => new { x.document_id, x.line_no });
                    table.ForeignKey(
                        name: "fk_sales_document_lines_sales_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "reporting",
                        principalTable: "sales_documents",
                        principalColumn: "document_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_document_tenders",
                schema: "reporting",
                columns: table => new
                {
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    advance_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_document_tenders", x => new { x.document_id, x.seq });
                    table.ForeignKey(
                        name: "fk_sales_document_tenders_sales_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "reporting",
                        principalTable: "sales_documents",
                        principalColumn: "document_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_order_lines",
                schema: "reporting",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    purity_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    est_net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    invoiced = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_order_lines", x => new { x.order_id, x.line_no });
                    table.ForeignKey(
                        name: "fk_sales_order_lines_sales_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "reporting",
                        principalTable: "sales_orders",
                        principalColumn: "order_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_order_rate_locks",
                schema: "reporting",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    rate_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    locked_net_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    invoiced_weight = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    tolerance_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_order_rate_locks", x => new { x.order_id, x.purity_code });
                    table.ForeignKey(
                        name: "fk_sales_order_rate_locks_sales_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "reporting",
                        principalTable: "sales_orders",
                        principalColumn: "order_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_reporting_companies_operational_status",
                schema: "reporting",
                table: "reporting_companies",
                sql: "operational_status IN ('NotLoaded','Loading','Live','Rebuilding','Faulted')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem','Reference','Allocation','OperationalDocument','OperationalOrder')");

            migrationBuilder.CreateIndex(
                name: "ux_rebuild_runs_operational_running",
                schema: "reporting",
                table: "rebuild_runs",
                column: "organization_id",
                unique: true,
                filter: "status = 'Running' AND kind IN ('OperationalLoad','OperationalRebuild')");

            migrationBuilder.CreateIndex(
                name: "ux_rebuild_runs_running",
                schema: "reporting",
                table: "rebuild_runs",
                column: "organization_id",
                unique: true,
                filter: "status = 'Running' AND kind IN ('InitialLoad','Manual','Upgrade')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs",
                sql: "kind IN ('InitialLoad','Manual','Upgrade','OperationalLoad','OperationalRebuild')");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_document_lines_hsn",
                schema: "reporting",
                table: "purchase_document_lines",
                columns: new[] { "hsn_code", "tax_rate_percent" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_documents_org_date",
                schema: "reporting",
                table: "purchase_documents",
                columns: new[] { "organization_id", "document_date", "document_number" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_documents_unit_date",
                schema: "reporting",
                table: "purchase_documents",
                columns: new[] { "unit_id", "document_date" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_document_lines_hsn",
                schema: "reporting",
                table: "sales_document_lines",
                columns: new[] { "hsn_code", "tax_rate_percent" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_documents_org_date",
                schema: "reporting",
                table: "sales_documents",
                columns: new[] { "organization_id", "document_date", "document_number" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_documents_unit_date",
                schema: "reporting",
                table: "sales_documents",
                columns: new[] { "unit_id", "document_date" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_orders_org_status_promised",
                schema: "reporting",
                table: "sales_orders",
                columns: new[] { "organization_id", "status", "promised_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "purchase_document_lines",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "sales_document_lines",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "sales_document_tenders",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "sales_order_lines",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "sales_order_rate_locks",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "tax_regions",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "purchase_documents",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "sales_documents",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "sales_orders",
                schema: "reporting");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reporting_companies_operational_status",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.DropIndex(
                name: "ux_rebuild_runs_operational_running",
                schema: "reporting",
                table: "rebuild_runs");

            migrationBuilder.DropIndex(
                name: "ux_rebuild_runs_running",
                schema: "reporting",
                table: "rebuild_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs");

            migrationBuilder.DropColumn(
                name: "operational_last_event_at",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "operational_loaded_at",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "operational_resync_requested",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "operational_resync_requested_at",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "operational_status",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem','Reference','Allocation')");

            migrationBuilder.CreateIndex(
                name: "ux_rebuild_runs_running",
                schema: "reporting",
                table: "rebuild_runs",
                column: "organization_id",
                unique: true,
                filter: "status = 'Running'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs",
                sql: "kind IN ('InitialLoad','Manual','Upgrade')");
        }
    }
}
