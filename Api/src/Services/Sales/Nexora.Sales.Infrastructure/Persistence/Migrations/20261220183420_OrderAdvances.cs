using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderAdvances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences");

            migrationBuilder.AddColumn<string>(
                name: "accounting_message",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "accounting_status",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(15)",
                maxLength: 15,
                nullable: false,
                defaultValue: "NotRequired");

            migrationBuilder.AddColumn<decimal>(
                name: "advance_held",
                schema: "sales",
                table: "sales_orders",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "approval_submission_id",
                schema: "sales",
                table: "sales_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "forfeit_amount",
                schema: "sales",
                table: "sales_orders",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "job_order_id",
                schema: "sales",
                table: "sales_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "job_order_message",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "job_order_number",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "job_order_status",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(15)",
                maxLength: 15,
                nullable: false,
                defaultValue: "NotRequired");

            migrationBuilder.AddColumn<Guid>(
                name: "journal_id",
                schema: "sales",
                table: "sales_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "journal_number",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "previous_status",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "refund_amount",
                schema: "sales",
                table: "sales_orders",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "refund_bank_account_id",
                schema: "sales",
                table: "sales_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "refund_bank_account_name",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "refund_mode",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rejection_reason",
                schema: "sales",
                table: "sales_orders",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "sales_order_advances",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    advance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mode = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    bank_account_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reference = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Pending"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    accounting_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_order_advances", x => x.id);
                    table.CheckConstraint("ck_sales_order_advances_accounting_status", "accounting_status IN ('Pending','Posted','Failed')");
                    table.CheckConstraint("ck_sales_order_advances_amount", "amount > 0");
                    table.CheckConstraint("ck_sales_order_advances_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque')");
                    table.ForeignKey(
                        name: "fk_sales_order_advances_sales_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "sales",
                        principalTable: "sales_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sales_accounting_events",
                schema: "sales",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advance_id = table.Column<Guid>(type: "uuid", nullable: true),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("pk_sales_accounting_events", x => x.event_id);
                    table.CheckConstraint("ck_sales_accounting_events_owner", "num_nonnulls(advance_id, order_id) = 1");
                    table.CheckConstraint("ck_sales_accounting_events_status", "status IN ('Pending','Posted','Failed')");
                    table.ForeignKey(
                        name: "fk_sales_accounting_events_advances_advance_id",
                        column: x => x.advance_id,
                        principalSchema: "sales",
                        principalTable: "sales_order_advances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_accounting_events_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "sales",
                        principalTable: "sales_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_accounting_events_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_orders_approval_submission_id",
                schema: "sales",
                table: "sales_orders",
                column: "approval_submission_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_orders_accounting_status",
                schema: "sales",
                table: "sales_orders",
                sql: "accounting_status IN ('NotRequired','Pending','Posted','Failed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_orders_cancel_split",
                schema: "sales",
                table: "sales_orders",
                sql: "refund_amount >= 0 AND forfeit_amount >= 0 AND advance_held >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_orders_job_order_status",
                schema: "sales",
                table: "sales_orders",
                sql: "job_order_status IN ('NotRequired','Pending','Created','Open','Completed','Cancelled','Failed')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder','SalesAdvance')");

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_advance_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "advance_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_order_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_organization_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_order_advances_order",
                schema: "sales",
                table: "sales_order_advances",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ux_sales_order_advances_number",
                schema: "sales",
                table: "sales_order_advances",
                columns: new[] { "organization_id", "number" },
                unique: true);
            // Phase4_Database_Design.md §18.3, §18.6, §18.8 (C8b): the order guard learns the advance, job order, cancellation and accounting
            // columns; posted advances only take the Engine's answer; runtime-role grants on the new tables.
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION sales.guard_sales_order() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE open_keep text[] := ARRAY['status','promised_date','note','confirmed_at','confirmed_by','ready_at','ready_by',
                  'cancelled_at','cancelled_by','cancel_reason','modified_at','modified_by',
                  'advance_held','job_order_status','job_order_id','job_order_number','job_order_message','refund_amount','forfeit_amount',
                  'refund_mode','refund_bank_account_id','refund_bank_account_name','previous_status','approval_submission_id','rejection_reason',
                  'accounting_status','journal_id','journal_number','accounting_message'];
                DECLARE cancelled_keep text[] := ARRAY['modified_at','modified_by','accounting_status','journal_id','journal_number','accounting_message',
                  'job_order_status','job_order_id','job_order_number','job_order_message'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Sales orders are never removed.';
                  END IF;
                  IF OLD.status = 'Cancelled' AND (to_jsonb(NEW) - cancelled_keep) <> (to_jsonb(OLD) - cancelled_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Sales order % is cancelled and cannot change.', OLD.id;
                  END IF;
                  IF OLD.status <> 'Draft' AND (to_jsonb(NEW) - open_keep) <> (to_jsonb(OLD) - open_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Sales order % is %; only its status, promised delivery and notes change.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE FUNCTION sales.guard_sales_order_advance() RETURNS trigger LANGUAGE plpgsql AS $$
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

                CREATE TRIGGER sales_order_advances_guard BEFORE UPDATE OR DELETE ON sales.sales_order_advances
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_order_advance();

                GRANT SELECT, INSERT, UPDATE ON sales.sales_order_advances, sales.sales_accounting_events TO nexora_sales_app;
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sales.guard_sales_order_advance() CASCADE;");
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION sales.guard_sales_order() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE open_keep text[] := ARRAY['status','promised_date','note','confirmed_at','confirmed_by','ready_at','ready_by',
                  'cancelled_at','cancelled_by','cancel_reason','modified_at','modified_by'];
                DECLARE cancelled_keep text[] := ARRAY['modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Sales orders are never removed.';
                  END IF;
                  IF OLD.status = 'Cancelled' AND (to_jsonb(NEW) - cancelled_keep) <> (to_jsonb(OLD) - cancelled_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Sales order % is cancelled and cannot change.', OLD.id;
                  END IF;
                  IF OLD.status <> 'Draft' AND (to_jsonb(NEW) - open_keep) <> (to_jsonb(OLD) - open_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Sales order % is %; only its status, promised delivery and notes change.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "sales_accounting_events",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_order_advances",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sales_orders_approval_submission_id",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_orders_accounting_status",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_orders_cancel_split",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_orders_job_order_status",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences");

            migrationBuilder.DropColumn(
                name: "accounting_message",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "accounting_status",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "advance_held",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "approval_submission_id",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "forfeit_amount",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "job_order_id",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "job_order_message",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "job_order_number",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "job_order_status",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "journal_id",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "journal_number",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "previous_status",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "refund_amount",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "refund_bank_account_id",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "refund_bank_account_name",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "refund_mode",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "rejection_reason",
                schema: "sales",
                table: "sales_orders");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder')");
        }
    }
}
