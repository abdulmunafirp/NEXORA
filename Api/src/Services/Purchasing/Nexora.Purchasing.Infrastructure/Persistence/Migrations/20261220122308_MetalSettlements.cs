using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MetalSettlements : Migration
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
                name: "settlement_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "metal_settlements",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    settlement_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    total_fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    payable_relieved = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    inventory_cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    gain_loss = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("pk_metal_settlements", x => x.id);
                    table.CheckConstraint("ck_metal_settlements_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_metal_settlements_fine", "total_fine_weight > 0");
                    table.CheckConstraint("ck_metal_settlements_posted", "status <> 'Posted' OR (number IS NOT NULL AND payable_relieved IS NOT NULL)");
                    table.CheckConstraint("ck_metal_settlements_relieved", "payable_relieved IS NULL OR payable_relieved > 0");
                    table.CheckConstraint("ck_metal_settlements_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
                    table.CheckConstraint("ck_metal_settlements_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
                    table.ForeignKey(
                        name: "fk_metal_settlements_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_metal_settlements_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "metal_settlement_lines",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    settlement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lot_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    stock_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_metal_settlement_lines", x => x.id);
                    table.CheckConstraint("ck_metal_settlement_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_metal_settlement_lines_purity", "purity_percent > 0 AND purity_percent <= 100");
                    table.CheckConstraint("ck_metal_settlement_lines_weights", "gross_weight > 0 AND fine_weight > 0");
                    table.ForeignKey(
                        name: "fk_metal_settlement_lines_metal_settlements_settlement_id",
                        column: x => x.settlement_id,
                        principalSchema: "purchasing",
                        principalTable: "metal_settlements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_accounting_events_settlement_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "settlement_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events",
                sql: "num_nonnulls(bill_id, payment_id, return_id, metal_document_id, job_receipt_id, settlement_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "purchasing",
                table: "document_sequences",
                sql: "document_type IN ('PurchaseBill','SupplierPayment','PurchaseReturn','JobOrder','MetalIssue','MetalReturn','JobReceipt','MetalSettlement')");

            migrationBuilder.CreateIndex(
                name: "ux_metal_settlement_lines_no",
                schema: "purchasing",
                table: "metal_settlement_lines",
                columns: new[] { "settlement_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_metal_settlements_approval_submission_id",
                schema: "purchasing",
                table: "metal_settlements",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_metal_settlements_org_date",
                schema: "purchasing",
                table: "metal_settlements",
                columns: new[] { "organization_id", "settlement_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_metal_settlements_party",
                schema: "purchasing",
                table: "metal_settlements",
                columns: new[] { "organization_id", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_metal_settlements_unit_id",
                schema: "purchasing",
                table: "metal_settlements",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_metal_settlements_number",
                schema: "purchasing",
                table: "metal_settlements",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_accounting_events_metal_settlements_settlement_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "settlement_id",
                principalSchema: "purchasing",
                principalTable: "metal_settlements",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Guards (Phase4_Database_Design.md §16.6, as bills): a posted, rejected or cancelled settlement keeps everything but its stock and
            // accounting answers; its lines change only in Draft (a posted line takes Inventory's value once); nothing is removed.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION purchasing.guard_metal_settlement() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','stock_status','stock_document_id',
                  'stock_document_number','stock_message','inventory_cost','gain_loss','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Settlements are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Rejected','Cancelled') AND (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Settlement % is %; only its stock and accounting status change.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER metal_settlements_guard BEFORE UPDATE OR DELETE ON purchasing.metal_settlements
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_metal_settlement();

                CREATE FUNCTION purchasing.guard_metal_settlement_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                BEGIN
                  SELECT status INTO parent_status FROM purchasing.metal_settlements WHERE id = COALESCE(NEW.settlement_id, OLD.settlement_id);
                  IF parent_status = 'Draft' THEN
                    RETURN COALESCE(NEW, OLD);
                  END IF;
                  IF TG_OP = 'UPDATE' AND parent_status = 'Posted' AND OLD.stock_value IS NULL AND (to_jsonb(NEW) - 'stock_value') = (to_jsonb(OLD) - 'stock_value') THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % settlement cannot be changed.', parent_status;
                END $$;

                CREATE TRIGGER metal_settlement_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON purchasing.metal_settlement_lines
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_metal_settlement_line();

                GRANT SELECT, INSERT, UPDATE ON purchasing.metal_settlements, purchasing.metal_settlement_lines TO nexora_purchasing_app;
                GRANT DELETE ON purchasing.metal_settlement_lines TO nexora_purchasing_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_metal_settlement_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_metal_settlement() CASCADE;");
            migrationBuilder.Sql("DELETE FROM purchasing.purchase_accounting_events WHERE settlement_id IS NOT NULL;");
            migrationBuilder.Sql("DELETE FROM purchasing.document_sequences WHERE document_type = 'MetalSettlement';");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_accounting_events_metal_settlements_settlement_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropTable(
                name: "metal_settlement_lines",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "metal_settlements",
                schema: "purchasing");

            migrationBuilder.DropIndex(
                name: "ix_purchase_accounting_events_settlement_id",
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
                name: "settlement_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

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
        }
    }
}
