using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReceiptsAndRefunds : Migration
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

            migrationBuilder.AddColumn<decimal>(
                name: "refunded_amount",
                schema: "sales",
                table: "sales_order_advances",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "credit_warning",
                schema: "sales",
                table: "sales_invoices",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "receipt_id",
                schema: "sales",
                table: "sales_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "refund_id",
                schema: "sales",
                table: "sales_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "customer_receipts",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    allocated = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    on_account = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    receipt_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    mode = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    bank_account_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    cheque_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    cheque_date = table.Column<DateOnly>(type: "date", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    submitted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    accounting_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_receipts", x => x.id);
                    table.CheckConstraint("ck_customer_receipts_account", "(mode = 'Cash') = (bank_account_kind = 'Cash')");
                    table.CheckConstraint("ck_customer_receipts_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_customer_receipts_amount", "amount > 0");
                    table.CheckConstraint("ck_customer_receipts_cheque", "mode <> 'Cheque' OR cheque_number IS NOT NULL");
                    table.CheckConstraint("ck_customer_receipts_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque')");
                    table.CheckConstraint("ck_customer_receipts_number", "status <> 'Posted' OR number IS NOT NULL");
                    table.CheckConstraint("ck_customer_receipts_split", "allocated >= 0 AND discount >= 0 AND on_account >= 0 AND on_account = amount - allocated");
                    table.CheckConstraint("ck_customer_receipts_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
                    table.ForeignKey(
                        name: "fk_customer_receipts_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_receipts_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_refunds",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    refund_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    mode = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    bank_account_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    cheque_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    cheque_date = table.Column<DateOnly>(type: "date", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    submitted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    accounting_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_refunds", x => x.id);
                    table.CheckConstraint("ck_customer_refunds_account", "(mode = 'Cash') = (bank_account_kind = 'Cash')");
                    table.CheckConstraint("ck_customer_refunds_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_customer_refunds_amount", "amount > 0");
                    table.CheckConstraint("ck_customer_refunds_cheque", "mode <> 'Cheque' OR cheque_number IS NOT NULL");
                    table.CheckConstraint("ck_customer_refunds_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque')");
                    table.CheckConstraint("ck_customer_refunds_number", "status <> 'Posted' OR number IS NOT NULL");
                    table.CheckConstraint("ck_customer_refunds_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
                    table.ForeignKey(
                        name: "fk_customer_refunds_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refunds_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_receipt_allocations",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    document_date = table.Column<DateOnly>(type: "date", nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    open_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    is_posted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_receipt_allocations", x => x.id);
                    table.CheckConstraint("ck_customer_receipt_allocations_amounts", "amount >= 0 AND discount >= 0 AND amount + discount > 0 AND amount + discount <= open_amount");
                    table.CheckConstraint("ck_customer_receipt_allocations_no", "line_no > 0");
                    table.ForeignKey(
                        name: "fk_customer_receipt_allocations_customer_receipts_receipt_id",
                        column: x => x.receipt_id,
                        principalSchema: "sales",
                        principalTable: "customer_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "customer_refund_allocations",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    refund_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    kind = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    document_date = table.Column<DateOnly>(type: "date", nullable: true),
                    open_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    advance_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_posted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_refund_allocations", x => x.id);
                    table.CheckConstraint("ck_customer_refund_allocations_amount", "amount > 0 AND amount <= open_amount");
                    table.CheckConstraint("ck_customer_refund_allocations_kind", "kind IN ('Advance','CreditNote')");
                    table.CheckConstraint("ck_customer_refund_allocations_no", "line_no > 0");
                    table.ForeignKey(
                        name: "fk_customer_refund_allocations_advances_advance_id",
                        column: x => x.advance_id,
                        principalSchema: "sales",
                        principalTable: "sales_order_advances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_refund_allocations_customer_refunds_refund_id",
                        column: x => x.refund_id,
                        principalSchema: "sales",
                        principalTable: "customer_refunds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_order_advances_refunded",
                schema: "sales",
                table: "sales_order_advances",
                sql: "refunded_amount >= 0 AND adjusted_amount + refunded_amount <= amount");

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_receipt_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_refund_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "refund_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events",
                sql: "num_nonnulls(advance_id, order_id, invoice_id, receipt_id, refund_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder','SalesAdvance','SalesInvoice','CustomerReceipt','CustomerRefund')");

            migrationBuilder.CreateIndex(
                name: "ux_customer_receipt_allocations_item",
                schema: "sales",
                table: "customer_receipt_allocations",
                columns: new[] { "receipt_id", "open_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_receipts_approval_submission_id",
                schema: "sales",
                table: "customer_receipts",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_receipts_customer",
                schema: "sales",
                table: "customer_receipts",
                columns: new[] { "organization_id", "customer_id", "receipt_date" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_receipts_org_date",
                schema: "sales",
                table: "customer_receipts",
                columns: new[] { "organization_id", "receipt_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_customer_receipts_unit_id",
                schema: "sales",
                table: "customer_receipts",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_customer_receipts_number",
                schema: "sales",
                table: "customer_receipts",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refund_allocations_advance",
                schema: "sales",
                table: "customer_refund_allocations",
                column: "advance_id",
                filter: "advance_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_customer_refund_allocations_item",
                schema: "sales",
                table: "customer_refund_allocations",
                columns: new[] { "refund_id", "open_item_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_approval_submission_id",
                schema: "sales",
                table: "customer_refunds",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_customer",
                schema: "sales",
                table: "customer_refunds",
                columns: new[] { "organization_id", "customer_id", "refund_date" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_org_date",
                schema: "sales",
                table: "customer_refunds",
                columns: new[] { "organization_id", "refund_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_customer_refunds_unit_id",
                schema: "sales",
                table: "customer_refunds",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_customer_refunds_number",
                schema: "sales",
                table: "customer_refunds",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_sales_accounting_events_customer_receipts_receipt_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "receipt_id",
                principalSchema: "sales",
                principalTable: "customer_receipts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_sales_accounting_events_customer_refunds_refund_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "refund_id",
                principalSchema: "sales",
                principalTable: "customer_refunds",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Phase4_Database_Design.md §22 (C10a): posted receipts and refunds are frozen (only the Engine's answer changes them), rejected and
            // cancelled ones never change, none is removed; allocations are rewritten only while the document is a draft and freeze at posting.
            // Order advances: the amount refunded by customer refunds only grows. Runtime-role grants (no DELETE of headers).
            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.guard_customer_money() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE posted_keep text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','modified_at','modified_by'];
                DECLARE closed_keep text[] := ARRAY['modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Customer receipts and refunds are never removed.';
                  END IF;
                  IF OLD.status = 'Posted' AND (to_jsonb(NEW) - posted_keep) <> (to_jsonb(OLD) - posted_keep) THEN
                    RAISE EXCEPTION 'record_immutable: % is posted; only its accounting answer changes.', OLD.number;
                  END IF;
                  IF OLD.status IN ('Rejected','Cancelled') AND (to_jsonb(NEW) - closed_keep) <> (to_jsonb(OLD) - closed_keep) THEN
                    RAISE EXCEPTION 'record_immutable: % is %; it cannot change.', OLD.draft_ref, lower(OLD.status);
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER customer_receipts_guard BEFORE UPDATE OR DELETE ON sales.customer_receipts
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_customer_money();
                CREATE TRIGGER customer_refunds_guard BEFORE UPDATE OR DELETE ON sales.customer_refunds
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_customer_money();

                CREATE FUNCTION sales.guard_customer_money_allocation() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE flag text[] := ARRAY['is_posted'];
                BEGIN
                  IF TG_TABLE_NAME = 'customer_receipt_allocations' THEN
                    SELECT status INTO parent_status FROM sales.customer_receipts WHERE id = COALESCE(NEW.receipt_id, OLD.receipt_id);
                  ELSE
                    SELECT status INTO parent_status FROM sales.customer_refunds WHERE id = COALESCE(NEW.refund_id, OLD.refund_id);
                  END IF;
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IS DISTINCT FROM 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Allocations are added to draft documents only (the document is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    RAISE EXCEPTION 'record_immutable: Allocations of a posted receipt or refund cannot change.';
                  END IF;
                  IF parent_status IS DISTINCT FROM 'Draft' THEN
                    IF TG_OP = 'UPDATE' AND NEW.is_posted AND (to_jsonb(NEW) - flag) = (to_jsonb(OLD) - flag) THEN
                      RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Allocations of a % document cannot change.', lower(parent_status);
                  END IF;
                  RETURN COALESCE(NEW, OLD);
                END $$;

                CREATE TRIGGER customer_receipt_allocations_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.customer_receipt_allocations
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_customer_money_allocation();
                CREATE TRIGGER customer_refund_allocations_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.customer_refund_allocations
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_customer_money_allocation();

                CREATE OR REPLACE FUNCTION sales.guard_sales_order_advance() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE answer text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','adjusted_amount','refunded_amount'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Advance receipts are never removed.';
                  END IF;
                  IF (to_jsonb(NEW) - answer) <> (to_jsonb(OLD) - answer) OR NEW.adjusted_amount < OLD.adjusted_amount OR NEW.refunded_amount < OLD.refunded_amount THEN
                    RAISE EXCEPTION 'record_immutable: Advance receipt % is posted; only its accounting answer and the amounts adjusted on invoices or refunded change.', OLD.number;
                  END IF;
                  RETURN NEW;
                END $$;

                GRANT SELECT, INSERT, UPDATE ON sales.customer_receipts, sales.customer_receipt_allocations, sales.customer_refunds, sales.customer_refund_allocations
                  TO nexora_sales_app;
                GRANT DELETE ON sales.customer_receipt_allocations, sales.customer_refund_allocations TO nexora_sales_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP FUNCTION IF EXISTS sales.guard_customer_money_allocation() CASCADE;
                DROP FUNCTION IF EXISTS sales.guard_customer_money() CASCADE;

                CREATE OR REPLACE FUNCTION sales.guard_sales_order_advance() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE answer text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','adjusted_amount'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Advance receipts are never removed.';
                  END IF;
                  IF (to_jsonb(NEW) - answer) <> (to_jsonb(OLD) - answer) OR NEW.adjusted_amount < OLD.adjusted_amount THEN
                    RAISE EXCEPTION 'record_immutable: Advance receipt % is posted; only its accounting answer and the amount adjusted on invoices change.', OLD.number;
                  END IF;
                  RETURN NEW;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "fk_sales_accounting_events_customer_receipts_receipt_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropForeignKey(
                name: "fk_sales_accounting_events_customer_refunds_refund_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropTable(
                name: "customer_receipt_allocations",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "customer_refund_allocations",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "customer_receipts",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "customer_refunds",
                schema: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_order_advances_refunded",
                schema: "sales",
                table: "sales_order_advances");

            migrationBuilder.DropIndex(
                name: "ix_sales_accounting_events_receipt_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropIndex(
                name: "ix_sales_accounting_events_refund_id",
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
                name: "refunded_amount",
                schema: "sales",
                table: "sales_order_advances");

            migrationBuilder.DropColumn(
                name: "credit_warning",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "receipt_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropColumn(
                name: "refund_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events",
                sql: "num_nonnulls(advance_id, order_id, invoice_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder','SalesAdvance','SalesInvoice')");
        }
    }
}
