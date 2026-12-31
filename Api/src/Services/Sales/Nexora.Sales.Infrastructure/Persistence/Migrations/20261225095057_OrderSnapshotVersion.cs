using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderSnapshotVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "snapshot_version",
                schema: "sales",
                table: "sales_orders",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            // Phase4_Database_Design.md §27 (C12a, R9): the order guard lets the snapshot counter change on confirmed and cancelled orders
            // (a cancelled order's job-order answer still changes the order book).
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION sales.guard_sales_order() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE open_keep text[] := ARRAY['status','promised_date','note','confirmed_at','confirmed_by','ready_at','ready_by',
                  'cancelled_at','cancelled_by','cancel_reason','modified_at','modified_by',
                  'advance_held','job_order_status','job_order_id','job_order_number','job_order_message','refund_amount','forfeit_amount',
                  'refund_mode','refund_bank_account_id','refund_bank_account_name','previous_status','approval_submission_id','rejection_reason',
                  'accounting_status','journal_id','journal_number','accounting_message',
                  'snapshot_version'];
                DECLARE cancelled_keep text[] := ARRAY['modified_at','modified_by','accounting_status','journal_id','journal_number','accounting_message',
                  'job_order_status','job_order_id','job_order_number','job_order_message','snapshot_version'];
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
                """);

            migrationBuilder.DropColumn(
                name: "snapshot_version",
                schema: "sales",
                table: "sales_orders");
        }
    }
}
