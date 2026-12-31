using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OldGoldReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences");

            migrationBuilder.AddColumn<Guid>(
                name: "old_gold_receipt_id",
                schema: "sales",
                table: "sales_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "customer_metal_balances",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    carried_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_metal_balances", x => x.id);
                    table.CheckConstraint("ck_customer_metal_balances_amounts", "fine_weight >= 0 AND carried_value >= 0");
                    table.ForeignKey(
                        name: "fk_customer_metal_balances_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_metal_balances_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "old_gold_receipts",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    is_walk_in = table.Column<bool>(type: "boolean", nullable: false),
                    walk_in_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    walk_in_mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    receipt_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    settlement = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    order_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    bank_account_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    payment_reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    credited_fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    total_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    submitted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    stock_status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "None"),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stock_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    stock_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    accounting_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_old_gold_receipts", x => x.id);
                    table.CheckConstraint("ck_old_gold_receipts_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_old_gold_receipts_figures", "fine_weight > 0 AND credited_fine_weight > 0 AND credited_fine_weight <= fine_weight AND total_value > 0");
                    table.CheckConstraint("ck_old_gold_receipts_number", "status <> 'Posted' OR number IS NOT NULL");
                    table.CheckConstraint("ck_old_gold_receipts_order", "order_id IS NULL OR settlement = 'MetalCredit'");
                    table.CheckConstraint("ck_old_gold_receipts_payment", "(settlement = 'PayOut') = (payment_mode IS NOT NULL AND bank_account_id IS NOT NULL) AND (payment_mode IS NULL OR (payment_mode IN ('Cash','Card','Upi','BankTransfer','Cheque') AND (payment_mode = 'Cash') = (bank_account_kind = 'Cash')))");
                    table.CheckConstraint("ck_old_gold_receipts_settlement", "settlement IN ('PayOut','MetalCredit')");
                    table.CheckConstraint("ck_old_gold_receipts_status", "status IN ('Draft','Submitted','Posted','Cancelled')");
                    table.CheckConstraint("ck_old_gold_receipts_stock_status", "stock_status IN ('None','Pending','Received','Failed')");
                    table.CheckConstraint("ck_old_gold_receipts_walk_in", "NOT is_walk_in OR (settlement = 'PayOut' AND walk_in_name IS NOT NULL AND walk_in_mobile IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_old_gold_receipts_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "sales",
                        principalTable: "sales_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_old_gold_receipts_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_old_gold_receipts_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_metal_ledger",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    balance_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    carried_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    balance_fine_after = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    source_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_metal_ledger", x => x.id);
                    table.CheckConstraint("ck_customer_metal_ledger_amounts", "fine_weight <> 0 AND balance_fine_after >= 0");
                    table.CheckConstraint("ck_customer_metal_ledger_source", "source_type IN ('OldGoldReceipt','SalesInvoice','OldGoldReturn')");
                    table.ForeignKey(
                        name: "fk_customer_metal_ledger_customer_metal_balances_balance_id",
                        column: x => x.balance_id,
                        principalSchema: "sales",
                        principalTable: "customer_metal_balances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_metal_ledger_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "old_gold_receipt_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    pieces = table.Column<int>(type: "integer", nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    less_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    tested_purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    deduction_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    credited_fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_rate = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    is_posted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_old_gold_receipt_lines", x => x.id);
                    table.CheckConstraint("ck_old_gold_receipt_lines_deduction", "deduction_percent >= 0 AND deduction_percent <= 30");
                    table.CheckConstraint("ck_old_gold_receipt_lines_no", "line_no > 0 AND pieces > 0");
                    table.CheckConstraint("ck_old_gold_receipt_lines_purity", "tested_purity_percent > 0 AND tested_purity_percent <= 100");
                    table.CheckConstraint("ck_old_gold_receipt_lines_value", "fine_rate > 0 AND value > 0");
                    table.CheckConstraint("ck_old_gold_receipt_lines_weights", "gross_weight > 0 AND less_weight >= 0 AND less_weight < gross_weight AND net_weight = gross_weight - less_weight AND fine_weight > 0 AND credited_fine_weight > 0 AND credited_fine_weight <= fine_weight");
                    table.ForeignKey(
                        name: "fk_old_gold_receipt_lines_old_gold_receipts_receipt_id",
                        column: x => x.receipt_id,
                        principalSchema: "sales",
                        principalTable: "old_gold_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_old_gold_receipt_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "old_gold_receipt_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events",
                sql: "num_nonnulls(advance_id, order_id, invoice_id, receipt_id, refund_id, return_id, old_gold_receipt_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder','SalesAdvance','SalesInvoice','CustomerReceipt','CustomerRefund','SalesReturn','OldGoldReceipt')");

            migrationBuilder.CreateIndex(
                name: "ix_customer_metal_balances_unit_id",
                schema: "sales",
                table: "customer_metal_balances",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_customer_metal_balances_key",
                schema: "sales",
                table: "customer_metal_balances",
                columns: new[] { "organization_id", "unit_id", "customer_id", "metal_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_metal_ledger_balance",
                schema: "sales",
                table: "customer_metal_ledger",
                columns: new[] { "balance_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_metal_ledger_organization_id",
                schema: "sales",
                table: "customer_metal_ledger",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_metal_ledger_source",
                schema: "sales",
                table: "customer_metal_ledger",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_metal_ledger_unit_id",
                schema: "sales",
                table: "customer_metal_ledger",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_receipt_lines_receipt",
                schema: "sales",
                table: "old_gold_receipt_lines",
                column: "receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_receipts_approval_submission_id",
                schema: "sales",
                table: "old_gold_receipts",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_receipts_customer",
                schema: "sales",
                table: "old_gold_receipts",
                columns: new[] { "organization_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_receipts_order",
                schema: "sales",
                table: "old_gold_receipts",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_receipts_org_date",
                schema: "sales",
                table: "old_gold_receipts",
                columns: new[] { "organization_id", "receipt_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_receipts_unit_id",
                schema: "sales",
                table: "old_gold_receipts",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_old_gold_receipts_number",
                schema: "sales",
                table: "old_gold_receipts",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_sales_accounting_events_old_gold_receipts_old_gold_receipt_",
                schema: "sales",
                table: "sales_accounting_events",
                column: "old_gold_receipt_id",
                principalSchema: "sales",
                principalTable: "old_gold_receipts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // OldGoldExchange.md OG-R9 (C14a): an old-gold receipt is never removed; once posted or cancelled only its stock and accounting
            // answers change. Lines are rewritten only while the receipt is a draft, freeze at posting (is_posted set once) and get their lot set
            // once by Inventory's answer. Customer metal balances are never removed; the ledger is append-only (no UPDATE / DELETE, no grant).
            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.guard_old_gold_receipt() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE answer_keep text[] := ARRAY['stock_status','stock_document_id','stock_document_number','stock_message',
                  'accounting_status','journal_id','journal_number','accounting_message','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Old-gold receipts are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Cancelled') AND (to_jsonb(NEW) - answer_keep) <> (to_jsonb(OLD) - answer_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Old-gold receipt % is %; only its stock and accounting answers change.', COALESCE(OLD.number, OLD.draft_ref), lower(OLD.status);
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER old_gold_receipts_guard BEFORE UPDATE OR DELETE ON sales.old_gold_receipts
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_old_gold_receipt();

                CREATE FUNCTION sales.guard_old_gold_receipt_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE lot_only text[] := ARRAY['lot_id','lot_number'];
                DECLARE flag text[] := ARRAY['is_posted'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.old_gold_receipts WHERE id = COALESCE(NEW.receipt_id, OLD.receipt_id);
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IS DISTINCT FROM 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Lines are added to draft old-gold receipts only (the receipt is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    IF TG_OP = 'UPDATE' AND OLD.lot_id IS NULL AND (to_jsonb(NEW) - lot_only) = (to_jsonb(OLD) - lot_only) THEN
                      RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a posted old-gold receipt cannot change; only their lot is set, once.';
                  END IF;
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND NEW.is_posted AND (to_jsonb(NEW) - flag) = (to_jsonb(OLD) - flag) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % old-gold receipt cannot change.', lower(parent_status);
                END $$;

                CREATE TRIGGER old_gold_receipt_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.old_gold_receipt_lines
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_old_gold_receipt_line();

                CREATE FUNCTION sales.guard_customer_metal_balance() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Customer metal balances are never removed.';
                  END IF;
                  IF NEW.organization_id <> OLD.organization_id OR NEW.unit_id <> OLD.unit_id OR NEW.customer_id <> OLD.customer_id OR NEW.metal_id <> OLD.metal_id THEN
                    RAISE EXCEPTION 'record_immutable: The key of a customer metal balance cannot change.';
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER customer_metal_balances_guard BEFORE UPDATE OR DELETE ON sales.customer_metal_balances
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_customer_metal_balance();

                CREATE FUNCTION sales.guard_customer_metal_ledger() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  RAISE EXCEPTION 'record_immutable: Customer metal ledger rows are append-only.';
                END $$;

                CREATE TRIGGER customer_metal_ledger_guard BEFORE UPDATE OR DELETE ON sales.customer_metal_ledger
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_customer_metal_ledger();

                GRANT SELECT, INSERT, UPDATE ON sales.old_gold_receipts, sales.old_gold_receipt_lines, sales.customer_metal_balances TO nexora_sales_app;
                GRANT DELETE ON sales.old_gold_receipt_lines TO nexora_sales_app;
                GRANT SELECT, INSERT ON sales.customer_metal_ledger TO nexora_sales_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP FUNCTION IF EXISTS sales.guard_customer_metal_ledger() CASCADE;
                DROP FUNCTION IF EXISTS sales.guard_customer_metal_balance() CASCADE;
                DROP FUNCTION IF EXISTS sales.guard_old_gold_receipt_line() CASCADE;
                DROP FUNCTION IF EXISTS sales.guard_old_gold_receipt() CASCADE;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_sales_accounting_events_old_gold_receipts_old_gold_receipt_",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropTable(
                name: "customer_metal_ledger",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "old_gold_receipt_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "customer_metal_balances",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "old_gold_receipts",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sales_accounting_events_old_gold_receipt_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences");

            migrationBuilder.DropColumn(
                name: "old_gold_receipt_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events",
                sql: "num_nonnulls(advance_id, order_id, invoice_id, receipt_id, refund_id, return_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder','SalesAdvance','SalesInvoice','CustomerReceipt','CustomerRefund','SalesReturn')");
        }
    }
}
