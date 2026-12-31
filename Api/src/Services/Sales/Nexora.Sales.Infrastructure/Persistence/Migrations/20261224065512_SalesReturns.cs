using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SalesReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences");

            migrationBuilder.AddColumn<Guid>(
                name: "return_id",
                schema: "sales",
                table: "sales_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "sales_returns",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    invoice_date = table.Column<DateOnly>(type: "date", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    is_walk_in = table.Column<bool>(type: "boolean", nullable: false),
                    walk_in_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    walk_in_mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    customer_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    return_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    metal_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    value_addition = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    stones = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    hallmarking = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    sgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    utgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    igst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cess = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    round_off = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    refunded = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    invoice_open = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    submitted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    stock_status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "None"),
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
                    table.PrimaryKey("pk_sales_returns", x => x.id);
                    table.CheckConstraint("ck_sales_returns_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_sales_returns_amounts", "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0 AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND utgst >= 0 AND igst >= 0 AND cess >= 0 AND total >= 0 AND refunded >= 0 AND credit >= 0 AND invoice_open >= 0");
                    table.CheckConstraint("ck_sales_returns_credit", "NOT is_walk_in OR credit = 0");
                    table.CheckConstraint("ck_sales_returns_number", "status <> 'Posted' OR number IS NOT NULL");
                    table.CheckConstraint("ck_sales_returns_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
                    table.CheckConstraint("ck_sales_returns_stock_status", "stock_status IN ('None','Pending','Returned','Failed')");
                    table.CheckConstraint("ck_sales_returns_total", "total = taxable + cgst + sgst + utgst + igst + cess + round_off AND refunded + credit = total");
                    table.ForeignKey(
                        name: "fk_sales_returns_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_returns_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_returns_sales_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "sales",
                        principalTable: "sales_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sales_return_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    invoice_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_line_no = table.Column<int>(type: "integer", nullable: false),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tag_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    huid = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: true),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    stone_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 0m),
                    metal_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    value_addition = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    stones = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    hallmarking = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    tax = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    is_posted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_return_lines", x => x.id);
                    table.CheckConstraint("ck_sales_return_lines_amounts", "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0 AND taxable >= 0 AND tax >= 0 AND (cost IS NULL OR cost >= 0)");
                    table.CheckConstraint("ck_sales_return_lines_no", "line_no > 0 AND invoice_line_no > 0");
                    table.CheckConstraint("ck_sales_return_lines_posted", "NOT is_posted OR is_active");
                    table.CheckConstraint("ck_sales_return_lines_weights", "gross_weight >= 0 AND stone_weight >= 0 AND net_weight >= 0 AND fine_weight >= 0");
                    table.ForeignKey(
                        name: "fk_sales_return_lines_sales_invoice_lines_invoice_line_id",
                        column: x => x.invoice_line_id,
                        principalSchema: "sales",
                        principalTable: "sales_invoice_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_return_lines_sales_returns_return_id",
                        column: x => x.return_id,
                        principalSchema: "sales",
                        principalTable: "sales_returns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_return_tenders",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    bank_account_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    is_posted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_return_tenders", x => x.id);
                    table.CheckConstraint("ck_sales_return_tenders_account", "(mode = 'Credit') = (bank_account_id IS NULL) AND (bank_account_id IS NULL OR (bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))))");
                    table.CheckConstraint("ck_sales_return_tenders_amount", "amount > 0");
                    table.CheckConstraint("ck_sales_return_tenders_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Credit')");
                    table.CheckConstraint("ck_sales_return_tenders_no", "line_no > 0");
                    table.ForeignKey(
                        name: "fk_sales_return_tenders_sales_returns_return_id",
                        column: x => x.return_id,
                        principalSchema: "sales",
                        principalTable: "sales_returns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines",
                column: "piece_id",
                filter: "piece_id IS NOT NULL AND is_posted");

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_return_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "return_id");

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

            migrationBuilder.CreateIndex(
                name: "ix_sales_return_lines_return",
                schema: "sales",
                table: "sales_return_lines",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ux_sales_return_lines_invoice_line",
                schema: "sales",
                table: "sales_return_lines",
                column: "invoice_line_id",
                unique: true,
                filter: "is_active");

            migrationBuilder.CreateIndex(
                name: "ix_sales_return_tenders_return",
                schema: "sales",
                table: "sales_return_tenders",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_approval_submission_id",
                schema: "sales",
                table: "sales_returns",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_customer",
                schema: "sales",
                table: "sales_returns",
                columns: new[] { "organization_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_invoice",
                schema: "sales",
                table: "sales_returns",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_org_date",
                schema: "sales",
                table: "sales_returns",
                columns: new[] { "organization_id", "return_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_unit_id",
                schema: "sales",
                table: "sales_returns",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_sales_returns_number",
                schema: "sales",
                table: "sales_returns",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_sales_accounting_events_returns_return_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "return_id",
                principalSchema: "sales",
                principalTable: "sales_returns",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Phase4_Database_Design.md §22.5–§22.8 (C10b): a sales return is never removed; once posted, rejected or cancelled only its stock and
            // accounting answers change. Lines and tenders are rewritten only while the return is a draft and freeze at posting (a line's cost is
            // set once by Inventory's answer); a rejected or cancelled return releases its lines (is_active cleared) so they can be returned again.
            // Invoice lines: the unique sold-piece index is replaced by a check in the line guard that ignores lines taken back by a posted return
            // (a returned piece can be sold again, SR-07). Runtime-role grants (no DELETE of headers).
            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.guard_sales_return() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE answer_keep text[] := ARRAY['stock_status','stock_document_number','stock_message',
                  'accounting_status','journal_id','journal_number','accounting_message','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Sales returns are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Rejected','Cancelled') AND (to_jsonb(NEW) - answer_keep) <> (to_jsonb(OLD) - answer_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Sales return % is %; only its stock and accounting answers change.', COALESCE(OLD.number, OLD.draft_ref), lower(OLD.status);
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER sales_returns_guard BEFORE UPDATE OR DELETE ON sales.sales_returns
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_return();

                CREATE FUNCTION sales.guard_sales_return_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE cost_only text[] := ARRAY['cost'];
                DECLARE flags text[] := ARRAY['is_posted','is_active'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.sales_returns WHERE id = COALESCE(NEW.return_id, OLD.return_id);
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IS DISTINCT FROM 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Lines are added to draft sales returns only (the return is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    IF TG_OP = 'UPDATE' AND OLD.cost IS NULL AND (to_jsonb(NEW) - cost_only) = (to_jsonb(OLD) - cost_only) THEN
                      RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a posted sales return cannot change; only their cost is set, once.';
                  END IF;
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND (to_jsonb(NEW) - flags) = (to_jsonb(OLD) - flags)
                     AND ((NEW.is_posted AND NEW.is_active) OR (NOT NEW.is_posted AND NOT NEW.is_active)) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % sales return cannot change.', lower(parent_status);
                END $$;

                CREATE TRIGGER sales_return_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.sales_return_lines
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_return_line();

                CREATE FUNCTION sales.guard_sales_return_tender() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE flag text[] := ARRAY['is_posted'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.sales_returns WHERE id = COALESCE(NEW.return_id, OLD.return_id);
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IS DISTINCT FROM 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Refunds are added to draft sales returns only (the return is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    RAISE EXCEPTION 'record_immutable: Refunds of a posted sales return cannot change.';
                  END IF;
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND NEW.is_posted AND (to_jsonb(NEW) - flag) = (to_jsonb(OLD) - flag) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Refunds of a % sales return cannot change.', lower(parent_status);
                END $$;

                CREATE TRIGGER sales_return_tenders_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.sales_return_tenders
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_return_tender();

                CREATE OR REPLACE FUNCTION sales.guard_sales_invoice_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE cost_only text[] := ARRAY['cost'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.sales_invoices WHERE id = COALESCE(NEW.invoice_id, OLD.invoice_id);
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IN ('Posted','Cancelled') THEN
                      RAISE EXCEPTION 'record_immutable: Lines cannot be added to a % sales invoice.', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    IF TG_OP = 'UPDATE' AND OLD.cost IS NULL AND (to_jsonb(NEW) - cost_only) = (to_jsonb(OLD) - cost_only) THEN
                      RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a posted sales invoice cannot change; only their cost is set, once.';
                  END IF;
                  IF parent_status = 'Cancelled' THEN
                    RAISE EXCEPTION 'record_immutable: Lines of a cancelled sales invoice cannot change.';
                  END IF;
                  IF TG_OP = 'UPDATE' AND NEW.is_posted AND NEW.piece_id IS NOT NULL AND EXISTS (
                      SELECT 1 FROM sales.sales_invoice_lines l
                      WHERE l.piece_id = NEW.piece_id AND l.is_posted AND l.id <> NEW.id
                        AND NOT EXISTS (SELECT 1 FROM sales.sales_return_lines r WHERE r.invoice_line_id = l.id AND r.is_posted AND r.is_active)) THEN
                    RAISE EXCEPTION 'stock.piece_reserved: Piece % is already sold on another invoice.', NEW.tag_no;
                  END IF;
                  RETURN COALESCE(NEW, OLD);
                END $$;

                GRANT SELECT, INSERT, UPDATE ON sales.sales_returns, sales.sales_return_lines, sales.sales_return_tenders TO nexora_sales_app;
                GRANT DELETE ON sales.sales_return_lines, sales.sales_return_tenders TO nexora_sales_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP FUNCTION IF EXISTS sales.guard_sales_return_tender() CASCADE;
                DROP FUNCTION IF EXISTS sales.guard_sales_return_line() CASCADE;
                DROP FUNCTION IF EXISTS sales.guard_sales_return() CASCADE;
                CREATE OR REPLACE FUNCTION sales.guard_sales_invoice_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE cost_only text[] := ARRAY['cost'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.sales_invoices WHERE id = COALESCE(NEW.invoice_id, OLD.invoice_id);
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IN ('Posted','Cancelled') THEN
                      RAISE EXCEPTION 'record_immutable: Lines cannot be added to a % sales invoice.', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    IF TG_OP = 'UPDATE' AND OLD.cost IS NULL AND (to_jsonb(NEW) - cost_only) = (to_jsonb(OLD) - cost_only) THEN
                      RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a posted sales invoice cannot change; only their cost is set, once.';
                  END IF;
                  IF parent_status = 'Cancelled' THEN
                    RAISE EXCEPTION 'record_immutable: Lines of a cancelled sales invoice cannot change.';
                  END IF;
                  RETURN COALESCE(NEW, OLD);
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "fk_sales_accounting_events_returns_return_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropTable(
                name: "sales_return_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_return_tenders",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_returns",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropIndex(
                name: "ix_sales_accounting_events_return_id",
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
                name: "return_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.CreateIndex(
                name: "ux_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines",
                column: "piece_id",
                unique: true,
                filter: "piece_id IS NOT NULL AND is_posted");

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
        }
    }
}
