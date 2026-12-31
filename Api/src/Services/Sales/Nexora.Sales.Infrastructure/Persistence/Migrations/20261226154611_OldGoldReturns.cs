using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OldGoldReturns : Migration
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
                name: "old_gold_return_id",
                schema: "sales",
                table: "sales_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "old_gold_returns",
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
                    return_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    mode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    bank_account_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    payment_reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_rate = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    carried_released = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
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
                    table.PrimaryKey("pk_old_gold_returns", x => x.id);
                    table.CheckConstraint("ck_old_gold_returns_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_old_gold_returns_figures", "fine_weight > 0 AND fine_rate >= 0 AND amount >= 0 AND ((mode = 'Gold') = (fine_rate = 0 AND amount = 0)) AND (carried_released IS NULL OR carried_released >= 0) AND (cost IS NULL OR cost >= 0)");
                    table.CheckConstraint("ck_old_gold_returns_mode", "mode IN ('Cash','Bank','Gold')");
                    table.CheckConstraint("ck_old_gold_returns_number", "status <> 'Posted' OR (number IS NOT NULL AND carried_released IS NOT NULL)");
                    table.CheckConstraint("ck_old_gold_returns_payment", "(mode = 'Gold') = (payment_mode IS NULL AND bank_account_id IS NULL) AND (payment_mode IS NULL OR (payment_mode IN ('Cash','Card','Upi','BankTransfer','Cheque') AND (payment_mode = 'Cash') = (mode = 'Cash') AND (payment_mode = 'Cash') = (bank_account_kind = 'Cash')))");
                    table.CheckConstraint("ck_old_gold_returns_status", "status IN ('Draft','Submitted','Posted','Cancelled')");
                    table.CheckConstraint("ck_old_gold_returns_stock_status", "stock_status IN ('None','Pending','Issued','Failed') AND (mode = 'Gold' OR stock_status = 'None')");
                    table.ForeignKey(
                        name: "fk_old_gold_returns_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_old_gold_returns_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "old_gold_return_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lot_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    is_posted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_old_gold_return_lines", x => x.id);
                    table.CheckConstraint("ck_old_gold_return_lines_cost", "cost IS NULL OR cost >= 0");
                    table.CheckConstraint("ck_old_gold_return_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_old_gold_return_lines_weights", "gross_weight > 0 AND fine_weight > 0 AND purity_percent > 0 AND purity_percent <= 100");
                    table.ForeignKey(
                        name: "fk_old_gold_return_lines_old_gold_returns_return_id",
                        column: x => x.return_id,
                        principalSchema: "sales",
                        principalTable: "old_gold_returns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_old_gold_return_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "old_gold_return_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events",
                sql: "num_nonnulls(advance_id, order_id, invoice_id, receipt_id, refund_id, return_id, old_gold_receipt_id, old_gold_return_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder','SalesAdvance','SalesInvoice','CustomerReceipt','CustomerRefund','SalesReturn','OldGoldReceipt','OldGoldReturn')");

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_return_lines_return",
                schema: "sales",
                table: "old_gold_return_lines",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ux_old_gold_return_lines_lot",
                schema: "sales",
                table: "old_gold_return_lines",
                columns: new[] { "return_id", "lot_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_returns_approval_submission_id",
                schema: "sales",
                table: "old_gold_returns",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_returns_customer",
                schema: "sales",
                table: "old_gold_returns",
                columns: new[] { "organization_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_returns_org_date",
                schema: "sales",
                table: "old_gold_returns",
                columns: new[] { "organization_id", "return_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_old_gold_returns_unit_id",
                schema: "sales",
                table: "old_gold_returns",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_old_gold_returns_number",
                schema: "sales",
                table: "old_gold_returns",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_sales_accounting_events_old_gold_returns_old_gold_return_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "old_gold_return_id",
                principalSchema: "sales",
                principalTable: "old_gold_returns",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // OldGoldExchange.md OGR-R4 (C14b): a balance return is never removed; once posted or cancelled only its stock and accounting answers
            // change (Gold: the cost Inventory answered). Lines are rewritten only while the return is a draft, freeze at posting (is_posted set
            // once) and get their cost set once by Inventory's answer.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.guard_old_gold_return() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE answer_keep text[] := ARRAY['stock_status','stock_document_id','stock_document_number','stock_message','cost',
                  'accounting_status','journal_id','journal_number','accounting_message','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Old-gold balance returns are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Cancelled') AND (to_jsonb(NEW) - answer_keep) <> (to_jsonb(OLD) - answer_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Old-gold balance return % is %; only its stock and accounting answers change.', COALESCE(OLD.number, OLD.draft_ref), lower(OLD.status);
                  END IF;
                  IF OLD.cost IS NOT NULL AND NEW.cost IS DISTINCT FROM OLD.cost THEN
                    RAISE EXCEPTION 'record_immutable: The cost of old-gold balance return % is set once.', COALESCE(OLD.number, OLD.draft_ref);
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER old_gold_returns_guard BEFORE UPDATE OR DELETE ON sales.old_gold_returns
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_old_gold_return();

                CREATE FUNCTION sales.guard_old_gold_return_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE cost_only text[] := ARRAY['cost'];
                DECLARE flag text[] := ARRAY['is_posted'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.old_gold_returns WHERE id = COALESCE(NEW.return_id, OLD.return_id);
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IS DISTINCT FROM 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Lines are added to draft old-gold balance returns only (the return is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    IF TG_OP = 'UPDATE' AND OLD.cost IS NULL AND (to_jsonb(NEW) - cost_only) = (to_jsonb(OLD) - cost_only) THEN
                      RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a posted old-gold balance return cannot change; only their cost is set, once.';
                  END IF;
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND NEW.is_posted AND (to_jsonb(NEW) - flag) = (to_jsonb(OLD) - flag) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % old-gold balance return cannot change.', lower(parent_status);
                END $$;

                CREATE TRIGGER old_gold_return_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.old_gold_return_lines
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_old_gold_return_line();

                GRANT SELECT, INSERT, UPDATE ON sales.old_gold_returns, sales.old_gold_return_lines TO nexora_sales_app;
                GRANT DELETE ON sales.old_gold_return_lines TO nexora_sales_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP FUNCTION IF EXISTS sales.guard_old_gold_return_line() CASCADE;
                DROP FUNCTION IF EXISTS sales.guard_old_gold_return() CASCADE;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_sales_accounting_events_old_gold_returns_old_gold_return_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropTable(
                name: "old_gold_return_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "old_gold_returns",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sales_accounting_events_old_gold_return_id",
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
                name: "old_gold_return_id",
                schema: "sales",
                table: "sales_accounting_events");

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
        }
    }
}
