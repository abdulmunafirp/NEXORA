using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JobWork : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "purchasing",
                table: "document_sequences");

            migrationBuilder.AddColumn<Guid>(
                name: "job_receipt_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "metal_document_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "job_orders",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    order_date = table.Column<DateOnly>(type: "date", nullable: false),
                    promised_date = table.Column<DateOnly>(type: "date", nullable: true),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_orders", x => x.id);
                    table.CheckConstraint("ck_job_orders_dates", "promised_date IS NULL OR promised_date >= order_date");
                    table.CheckConstraint("ck_job_orders_status", "status IN ('Draft','Open','Completed','Cancelled')");
                    table.ForeignKey(
                        name: "fk_job_orders_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_job_orders_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "karigar_metal_balances",
                schema: "purchasing",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fine_balance = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false, defaultValue: 0m),
                    owed_fine = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false, defaultValue: 0m),
                    owed_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_karigar_metal_balances", x => new { x.organization_id, x.unit_id, x.party_id, x.metal_id });
                    table.CheckConstraint("ck_karigar_metal_balances_owed", "owed_fine = GREATEST(-fine_balance, 0) AND (owed_fine = 0) = (owed_value = 0) AND owed_value >= 0");
                    table.ForeignKey(
                        name: "fk_karigar_metal_balances_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_karigar_metal_balances_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "karigar_metal_ledger",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    document_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    debit_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    credit_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    owed_value_change = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_karigar_metal_ledger", x => x.id);
                    table.CheckConstraint("ck_karigar_metal_ledger_side", "debit_weight >= 0 AND credit_weight >= 0 AND (debit_weight > 0) <> (credit_weight > 0)");
                    table.CheckConstraint("ck_karigar_metal_ledger_type", "document_type IN ('MetalIssue','MetalReturn','JobReceipt','MetalSettlement')");
                    table.ForeignKey(
                        name: "fk_karigar_metal_ledger_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_karigar_metal_ledger_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "job_order_lines",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    design_id = table.Column<Guid>(type: "uuid", nullable: true),
                    design_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    stone_details = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    pieces_ordered = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    pieces_received = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    est_gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    est_net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    wastage_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    making_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_order_lines", x => x.id);
                    table.CheckConstraint("ck_job_order_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_job_order_lines_pieces", "pieces_ordered > 0 AND pieces_received >= 0 AND pieces_received <= pieces_ordered");
                    table.CheckConstraint("ck_job_order_lines_purity", "purity_percent > 0 AND purity_percent <= 100");
                    table.CheckConstraint("ck_job_order_lines_terms", "wastage_percent >= 0 AND wastage_percent <= 30 AND making_per_gram >= 0");
                    table.CheckConstraint("ck_job_order_lines_weights", "(est_gross_weight IS NULL OR est_gross_weight >= 0) AND (est_net_weight IS NULL OR est_net_weight >= 0) AND (est_gross_weight IS NULL OR est_net_weight IS NULL OR est_net_weight <= est_gross_weight)");
                    table.ForeignKey(
                        name: "fk_job_order_lines_job_orders_job_order_id",
                        column: x => x.job_order_id,
                        principalSchema: "purchasing",
                        principalTable: "job_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "job_receipts",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    job_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_order_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    receipt_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    karigar_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    net_fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    allowance_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    consumed_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    from_balance_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    owed_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    board_rate = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    basis_purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    owed_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    making_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    stone_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    hallmark_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    consumed_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    stock_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stock_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    stock_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    accounting_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_receipts", x => x.id);
                    table.CheckConstraint("ck_job_receipts_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_job_receipts_amounts", "owed_value >= 0 AND making_amount >= 0 AND stone_amount >= 0 AND hallmark_amount >= 0");
                    table.CheckConstraint("ck_job_receipts_consumed", "consumed_weight = net_fine_weight + allowance_weight");
                    table.CheckConstraint("ck_job_receipts_owed", "from_balance_weight + owed_weight = consumed_weight AND from_balance_weight >= 0 AND owed_weight >= 0");
                    table.CheckConstraint("ck_job_receipts_rate", "owed_weight = 0 OR (board_rate > 0 AND basis_purity_percent > 0)");
                    table.CheckConstraint("ck_job_receipts_status", "status IN ('Draft','Posted','Cancelled')");
                    table.CheckConstraint("ck_job_receipts_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
                    table.ForeignKey(
                        name: "fk_job_receipts_job_orders_job_order_id",
                        column: x => x.job_order_id,
                        principalSchema: "purchasing",
                        principalTable: "job_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_job_receipts_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_job_receipts_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "karigar_metal_documents",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    job_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    job_order_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    total_fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    stock_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    stock_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stock_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    stock_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    accounting_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_karigar_metal_documents", x => x.id);
                    table.CheckConstraint("ck_karigar_metal_documents_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_karigar_metal_documents_fine", "total_fine_weight >= 0");
                    table.CheckConstraint("ck_karigar_metal_documents_kind", "kind IN ('Issue','Return')");
                    table.CheckConstraint("ck_karigar_metal_documents_status", "status IN ('Draft','Posted','Cancelled')");
                    table.CheckConstraint("ck_karigar_metal_documents_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
                    table.ForeignKey(
                        name: "fk_karigar_metal_documents_job_orders_job_order_id",
                        column: x => x.job_order_id,
                        principalSchema: "purchasing",
                        principalTable: "job_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_karigar_metal_documents_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_karigar_metal_documents_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "job_receipt_pieces",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    job_order_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    design_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    stone_details = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    stone_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    allowance_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    wastage_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    making_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    huid = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                    stone_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    hallmark_charge = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    making_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    owed_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tag_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    cost_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_receipt_pieces", x => x.id);
                    table.CheckConstraint("ck_job_receipt_pieces_amounts", "stone_value >= 0 AND hallmark_charge >= 0 AND making_amount >= 0 AND owed_value >= 0");
                    table.CheckConstraint("ck_job_receipt_pieces_huid", "huid IS NULL OR huid ~ '^[A-Z0-9]{6}$'");
                    table.CheckConstraint("ck_job_receipt_pieces_no", "line_no > 0");
                    table.CheckConstraint("ck_job_receipt_pieces_weights", "gross_weight > 0 AND stone_weight >= 0 AND net_weight = gross_weight - stone_weight AND net_weight > 0 AND fine_weight > 0 AND allowance_weight >= 0");
                    table.ForeignKey(
                        name: "fk_job_receipt_pieces_job_order_lines_job_order_line_id",
                        column: x => x.job_order_line_id,
                        principalSchema: "purchasing",
                        principalTable: "job_order_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_job_receipt_pieces_job_receipts_receipt_id",
                        column: x => x.receipt_id,
                        principalSchema: "purchasing",
                        principalTable: "job_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "karigar_metal_document_lines",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stock_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_karigar_metal_document_lines", x => x.id);
                    table.CheckConstraint("ck_karigar_metal_document_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_karigar_metal_document_lines_purity", "purity_percent > 0 AND purity_percent <= 100");
                    table.CheckConstraint("ck_karigar_metal_document_lines_weights", "gross_weight > 0 AND fine_weight > 0");
                    table.ForeignKey(
                        name: "fk_karigar_metal_document_lines_karigar_metal_documents_docume",
                        column: x => x.document_id,
                        principalSchema: "purchasing",
                        principalTable: "karigar_metal_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_accounting_events_job_receipt_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "job_receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_accounting_events_metal_document_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "metal_document_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events",
                sql: "num_nonnulls(bill_id, payment_id, return_id, metal_document_id, job_receipt_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "purchasing",
                table: "document_sequences",
                sql: "document_type IN ('PurchaseBill','SupplierPayment','PurchaseReturn','JobOrder','MetalIssue','MetalReturn','JobReceipt')");

            migrationBuilder.CreateIndex(
                name: "ux_job_order_lines_no",
                schema: "purchasing",
                table: "job_order_lines",
                columns: new[] { "job_order_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_job_orders_org_date",
                schema: "purchasing",
                table: "job_orders",
                columns: new[] { "organization_id", "order_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_job_orders_party",
                schema: "purchasing",
                table: "job_orders",
                columns: new[] { "organization_id", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_job_orders_unit_id",
                schema: "purchasing",
                table: "job_orders",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_job_orders_number",
                schema: "purchasing",
                table: "job_orders",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_job_receipt_pieces_job_order_line_id",
                schema: "purchasing",
                table: "job_receipt_pieces",
                column: "job_order_line_id");

            migrationBuilder.CreateIndex(
                name: "ux_job_receipt_pieces_huid",
                schema: "purchasing",
                table: "job_receipt_pieces",
                columns: new[] { "receipt_id", "huid" },
                unique: true,
                filter: "huid IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_job_receipt_pieces_no",
                schema: "purchasing",
                table: "job_receipt_pieces",
                columns: new[] { "receipt_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_job_receipts_job_order_id",
                schema: "purchasing",
                table: "job_receipts",
                column: "job_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_job_receipts_org_date",
                schema: "purchasing",
                table: "job_receipts",
                columns: new[] { "organization_id", "receipt_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_job_receipts_unit_id",
                schema: "purchasing",
                table: "job_receipts",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_job_receipts_number",
                schema: "purchasing",
                table: "job_receipts",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_balances_unit_id",
                schema: "purchasing",
                table: "karigar_metal_balances",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_karigar_metal_document_lines_no",
                schema: "purchasing",
                table: "karigar_metal_document_lines",
                columns: new[] { "document_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_documents_job_order_id",
                schema: "purchasing",
                table: "karigar_metal_documents",
                column: "job_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_documents_org_date",
                schema: "purchasing",
                table: "karigar_metal_documents",
                columns: new[] { "organization_id", "document_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_documents_party",
                schema: "purchasing",
                table: "karigar_metal_documents",
                columns: new[] { "organization_id", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_documents_unit_id",
                schema: "purchasing",
                table: "karigar_metal_documents",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_karigar_metal_documents_number",
                schema: "purchasing",
                table: "karigar_metal_documents",
                columns: new[] { "organization_id", "kind", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_ledger_account",
                schema: "purchasing",
                table: "karigar_metal_ledger",
                columns: new[] { "organization_id", "unit_id", "party_id", "metal_id", "entry_date", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_karigar_metal_ledger_unit_id",
                schema: "purchasing",
                table: "karigar_metal_ledger",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_karigar_metal_ledger_document",
                schema: "purchasing",
                table: "karigar_metal_ledger",
                columns: new[] { "document_type", "document_id", "metal_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_accounting_events_job_receipts_job_receipt_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "job_receipt_id",
                principalSchema: "purchasing",
                principalTable: "job_receipts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_accounting_events_karigar_metal_documents_metal_do",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "metal_document_id",
                principalSchema: "purchasing",
                principalTable: "karigar_metal_documents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
            // Guards (§16.6): a confirmed job order changes only its received counts and completion; posted metal documents and receipts change
            // only their stock and accounting answer; their lines change only while a draft, except the values Inventory answers once after posting.
            // The karigar ledger is append-only. Nothing is ever removed except draft lines.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION purchasing.guard_job_order() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['status','completed_at','completed_by','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Job orders are never removed.';
                  END IF;
                  IF OLD.status = 'Open' AND (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Job order % is confirmed; its terms cannot change.', OLD.id;
                  END IF;
                  IF OLD.status IN ('Completed','Cancelled') AND to_jsonb(NEW) <> to_jsonb(OLD) THEN
                    RAISE EXCEPTION 'record_immutable: Job order % is %.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER job_orders_guard BEFORE UPDATE OR DELETE ON purchasing.job_orders
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_job_order();

                CREATE FUNCTION purchasing.guard_job_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                BEGIN
                  IF TG_OP = 'INSERT' THEN
                    SELECT status INTO parent_status FROM purchasing.job_orders WHERE id = NEW.job_order_id;
                    IF parent_status <> 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Lines are added only to a draft job order (the order is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  SELECT status INTO parent_status FROM purchasing.job_orders WHERE id = OLD.job_order_id;
                  IF TG_OP = 'DELETE' THEN
                    IF parent_status = 'Draft' THEN
                      RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a % job order are never removed.', parent_status;
                  END IF;
                  IF parent_status = 'Draft' THEN
                    RETURN NEW;
                  END IF;
                  IF parent_status = 'Open' AND (to_jsonb(NEW) - 'pieces_received') = (to_jsonb(OLD) - 'pieces_received') THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % job order cannot be changed.', parent_status;
                END $$;

                CREATE TRIGGER job_order_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON purchasing.job_order_lines
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_job_order_line();

                CREATE FUNCTION purchasing.guard_job_work_document() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','stock_status','stock_document_id',
                  'stock_document_number','stock_message','stock_value','consumed_value','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: % rows are never removed.', TG_TABLE_NAME;
                  END IF;
                  IF OLD.status IN ('Posted','Cancelled') AND (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Document % is %; only its stock and accounting status change.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER karigar_metal_documents_guard BEFORE UPDATE OR DELETE ON purchasing.karigar_metal_documents
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_job_work_document();
                CREATE TRIGGER job_receipts_guard BEFORE UPDATE OR DELETE ON purchasing.job_receipts
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_job_work_document();

                CREATE FUNCTION purchasing.guard_karigar_metal_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE answer text[] := ARRAY['stock_value','lot_id','lot_number'];
                BEGIN
                  SELECT status INTO parent_status FROM purchasing.karigar_metal_documents WHERE id = COALESCE(NEW.document_id, OLD.document_id);
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND parent_status = 'Posted' AND OLD.stock_value IS NULL AND (to_jsonb(NEW) - answer) = (to_jsonb(OLD) - answer) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % metal document cannot be changed.', parent_status;
                END $$;

                CREATE TRIGGER karigar_metal_document_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON purchasing.karigar_metal_document_lines
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_karigar_metal_line();

                CREATE FUNCTION purchasing.guard_job_receipt_piece() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE answer text[] := ARRAY['cost_value','piece_id','tag_no'];
                BEGIN
                  SELECT status INTO parent_status FROM purchasing.job_receipts WHERE id = COALESCE(NEW.receipt_id, OLD.receipt_id);
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND parent_status = 'Posted' AND OLD.cost_value IS NULL AND (to_jsonb(NEW) - answer) = (to_jsonb(OLD) - answer) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Pieces of a % job receipt cannot be changed.', parent_status;
                END $$;

                CREATE TRIGGER job_receipt_pieces_guard BEFORE INSERT OR UPDATE OR DELETE ON purchasing.job_receipt_pieces
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_job_receipt_piece();

                CREATE FUNCTION purchasing.guard_karigar_metal_ledger() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  RAISE EXCEPTION 'record_immutable: The karigar metal ledger is append-only.';
                END $$;

                CREATE TRIGGER karigar_metal_ledger_guard BEFORE UPDATE OR DELETE ON purchasing.karigar_metal_ledger
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_karigar_metal_ledger();
                """);
            migrationBuilder.Sql(
                """
                GRANT SELECT, INSERT, UPDATE ON purchasing.job_orders, purchasing.job_order_lines, purchasing.karigar_metal_documents,
                  purchasing.karigar_metal_document_lines, purchasing.job_receipts, purchasing.job_receipt_pieces, purchasing.karigar_metal_balances
                  TO nexora_purchasing_app;
                GRANT DELETE ON purchasing.job_order_lines, purchasing.karigar_metal_document_lines, purchasing.job_receipt_pieces TO nexora_purchasing_app;
                GRANT SELECT, INSERT ON purchasing.karigar_metal_ledger TO nexora_purchasing_app;
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_karigar_metal_ledger() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_job_receipt_piece() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_karigar_metal_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_job_work_document() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_job_order_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_job_order() CASCADE;");
            migrationBuilder.Sql("DELETE FROM purchasing.purchase_accounting_events WHERE metal_document_id IS NOT NULL OR job_receipt_id IS NOT NULL;");
            migrationBuilder.Sql("DELETE FROM purchasing.document_sequences WHERE document_type IN ('JobOrder','MetalIssue','MetalReturn','JobReceipt');");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_accounting_events_job_receipts_job_receipt_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_accounting_events_karigar_metal_documents_metal_do",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropTable(
                name: "job_receipt_pieces",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "karigar_metal_balances",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "karigar_metal_document_lines",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "karigar_metal_ledger",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "job_order_lines",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "job_receipts",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "karigar_metal_documents",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "job_orders",
                schema: "purchasing");

            migrationBuilder.DropIndex(
                name: "ix_purchase_accounting_events_job_receipt_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropIndex(
                name: "ix_purchase_accounting_events_metal_document_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "purchasing",
                table: "document_sequences");

            migrationBuilder.DropColumn(
                name: "job_receipt_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropColumn(
                name: "metal_document_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events",
                sql: "num_nonnulls(bill_id, payment_id, return_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "purchasing",
                table: "document_sequences",
                sql: "document_type IN ('PurchaseBill','SupplierPayment','PurchaseReturn')");
        }
    }
}
