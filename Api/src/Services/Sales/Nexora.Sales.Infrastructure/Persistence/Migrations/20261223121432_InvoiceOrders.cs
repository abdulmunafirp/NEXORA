using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_orders_status",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_kind",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_rate_source",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.AddColumn<decimal>(
                name: "invoiced_weight",
                schema: "sales",
                table: "sales_order_rate_locks",
                type: "numeric(12,3)",
                precision: 12,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "invoiced_at",
                schema: "sales",
                table: "sales_order_lines",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "invoiced_invoice_id",
                schema: "sales",
                table: "sales_order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "adjusted_amount",
                schema: "sales",
                table: "sales_order_advances",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "order_id",
                schema: "sales",
                table: "sales_invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "order_number",
                schema: "sales",
                table: "sales_invoices",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "advance_id",
                schema: "sales",
                table: "sales_invoice_tenders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "advance_number",
                schema: "sales",
                table: "sales_invoice_tenders",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "due_date",
                schema: "sales",
                table: "sales_invoice_tenders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "locked_rate",
                schema: "sales",
                table: "sales_invoice_lines",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "locked_weight",
                schema: "sales",
                table: "sales_invoice_lines",
                type: "numeric(12,3)",
                precision: 12,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "order_line_id",
                schema: "sales",
                table: "sales_invoice_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_orders_status",
                schema: "sales",
                table: "sales_orders",
                sql: "status IN ('Draft','Confirmed','InProduction','Ready','PartlyInvoiced','Invoiced','CancelPending','Cancelled')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_order_rate_locks_invoiced",
                schema: "sales",
                table: "sales_order_rate_locks",
                sql: "invoiced_weight >= 0 AND invoiced_weight <= locked_net_weight");

            migrationBuilder.CreateIndex(
                name: "ix_sales_order_lines_invoiced",
                schema: "sales",
                table: "sales_order_lines",
                column: "invoiced_invoice_id",
                filter: "invoiced_invoice_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_order_advances_adjusted",
                schema: "sales",
                table: "sales_order_advances",
                sql: "adjusted_amount >= 0 AND adjusted_amount <= amount");

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_order",
                schema: "sales",
                table: "sales_invoices",
                column: "order_id",
                filter: "order_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoices_order",
                schema: "sales",
                table: "sales_invoices",
                sql: "(order_id IS NULL) = (order_number IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "(mode IN ('Advance','Credit')) = (bank_account_id IS NULL) AND (bank_account_id IS NULL OR (bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_advance",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "(mode = 'Advance') = (advance_number IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_credit",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "(mode = 'Credit') = (due_date IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Advance','Credit')");

            migrationBuilder.CreateIndex(
                name: "ux_sales_invoice_lines_order_line",
                schema: "sales",
                table: "sales_invoice_lines",
                column: "order_line_id",
                unique: true,
                filter: "order_line_id IS NOT NULL AND is_posted");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_kind",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "kind IN ('Piece','OrderPiece','Service')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_locked",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "(rate_source = 'Locked') = (locked_rate IS NOT NULL) AND (locked_rate IS NULL OR locked_rate > 0) AND locked_weight >= 0 AND locked_weight <= net_weight");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_order",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "(kind = 'Piece') = (order_line_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "kind = 'Service' OR (piece_id IS NOT NULL AND tag_no IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_rate_source",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "rate_source IN ('Board','Override','Locked')");
            // Phase4_Database_Design.md §18.4–§18.6, §20 (C9b): an order line is invoiced once; a rate lock's invoiced weight and an advance's
            // adjusted amount only grow; runtime role may update the invoiced weight of a rate lock and nothing else on it.
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION sales.guard_sales_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE photos text[] := ARRAY['photo_count'];
                DECLARE invoiced text[] := ARRAY['photo_count','invoiced_invoice_id','invoiced_at'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.sales_orders WHERE id = COALESCE(NEW.order_id, OLD.order_id);
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND (to_jsonb(NEW) - photos) = (to_jsonb(OLD) - photos) THEN
                    RETURN NEW;
                  END IF;
                  IF TG_OP = 'UPDATE' AND OLD.invoiced_invoice_id IS NULL AND NEW.invoiced_invoice_id IS NOT NULL AND NEW.invoiced_at IS NOT NULL
                     AND (to_jsonb(NEW) - invoiced) = (to_jsonb(OLD) - invoiced) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % sales order cannot change; only their design photos do, and each is invoiced once.', parent_status;
                END $$;

                CREATE FUNCTION sales.guard_sales_order_rate_lock() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE invoiced text[] := ARRAY['invoiced_weight'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Rate locks are never removed.';
                  END IF;
                  IF (to_jsonb(NEW) - invoiced) <> (to_jsonb(OLD) - invoiced) OR NEW.invoiced_weight < OLD.invoiced_weight THEN
                    RAISE EXCEPTION 'record_immutable: Rate lock % only takes the weight invoiced at it.', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER sales_order_rate_locks_guard BEFORE UPDATE OR DELETE ON sales.sales_order_rate_locks
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_order_rate_lock();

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

                GRANT UPDATE (invoiced_weight) ON sales.sales_order_rate_locks TO nexora_sales_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE UPDATE (invoiced_weight) ON sales.sales_order_rate_locks FROM nexora_sales_app;
                DROP FUNCTION IF EXISTS sales.guard_sales_order_rate_lock() CASCADE;

                CREATE OR REPLACE FUNCTION sales.guard_sales_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE photos text[] := ARRAY['photo_count'];
                BEGIN
                  SELECT status INTO parent_status FROM sales.sales_orders WHERE id = COALESCE(NEW.order_id, OLD.order_id);
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND (to_jsonb(NEW) - photos) = (to_jsonb(OLD) - photos) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % sales order cannot change; only their design photos do.', parent_status;
                END $$;

                CREATE OR REPLACE FUNCTION sales.guard_sales_order_advance() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE answer text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Advance receipts are never removed.';
                  END IF;
                  IF (to_jsonb(NEW) - answer) <> (to_jsonb(OLD) - answer) THEN
                    RAISE EXCEPTION 'record_immutable: Advance receipt % is posted; only its accounting answer changes.', OLD.number;
                  END IF;
                  RETURN NEW;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_orders_status",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_order_rate_locks_invoiced",
                schema: "sales",
                table: "sales_order_rate_locks");

            migrationBuilder.DropIndex(
                name: "ix_sales_order_lines_invoiced",
                schema: "sales",
                table: "sales_order_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_order_advances_adjusted",
                schema: "sales",
                table: "sales_order_advances");

            migrationBuilder.DropIndex(
                name: "ix_sales_invoices_order",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoices_order",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_advance",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_credit",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropIndex(
                name: "ux_sales_invoice_lines_order_line",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_kind",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_locked",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_order",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_rate_source",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropColumn(
                name: "invoiced_weight",
                schema: "sales",
                table: "sales_order_rate_locks");

            migrationBuilder.DropColumn(
                name: "invoiced_at",
                schema: "sales",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "invoiced_invoice_id",
                schema: "sales",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "adjusted_amount",
                schema: "sales",
                table: "sales_order_advances");

            migrationBuilder.DropColumn(
                name: "order_id",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "order_number",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "advance_id",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropColumn(
                name: "advance_number",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropColumn(
                name: "due_date",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropColumn(
                name: "locked_rate",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropColumn(
                name: "locked_weight",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropColumn(
                name: "order_line_id",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_orders_status",
                schema: "sales",
                table: "sales_orders",
                sql: "status IN ('Draft','Confirmed','InProduction','Ready','CancelPending','Cancelled')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "bank_account_id IS NOT NULL AND bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "mode IN ('Cash','Card','Upi','BankTransfer','Cheque')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_kind",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "kind IN ('Piece')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "kind <> 'Piece' OR (piece_id IS NOT NULL AND tag_no IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_rate_source",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "rate_source IN ('Board','Override')");
        }
    }
}
