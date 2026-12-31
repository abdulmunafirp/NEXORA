using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.AddColumn<Guid>(
                name: "return_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "purchase_returns",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    party_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    party_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    party_registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    party_address = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    return_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    inter_state = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    tax_treatment = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Charged"),
                    taxable_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    round_off = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    stock_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    approval_submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    accounting_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    accounting_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    stock_status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "NotRequired"),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stock_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    stock_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_returns", x => x.id);
                    table.CheckConstraint("ck_purchase_returns_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_purchase_returns_amounts", "taxable_amount >= 0 AND tax_amount >= 0 AND total_amount >= 0");
                    table.CheckConstraint("ck_purchase_returns_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
                    table.CheckConstraint("ck_purchase_returns_stock", "stock_status IN ('NotRequired','Pending','Issued','Failed')");
                    table.CheckConstraint("ck_purchase_returns_tax_treatment", "tax_treatment IN ('Charged','NotCharged')");
                    table.ForeignKey(
                        name: "fk_purchase_returns_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_returns_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_returns_purchase_bills_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "purchasing",
                        principalTable: "purchase_bills",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_return_lines",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    line_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    piece_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                    tag_numbers = table.Column<string[]>(type: "varchar(40)[]", nullable: false, defaultValueSql: "'{}'::varchar(40)[]"),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    cgst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    sgst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    utgst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    igst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cess_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    tax_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    stock_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_return_lines", x => x.id);
                    table.CheckConstraint("ck_purchase_return_lines_amount", "amount > 0");
                    table.CheckConstraint("ck_purchase_return_lines_kind", "line_kind IN ('Metal','Jewellery','Stone','Service')");
                    table.CheckConstraint("ck_purchase_return_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_purchase_return_lines_stock", "((line_kind IN ('Metal','Jewellery') AND gross_weight > 0 AND net_weight > 0 AND net_weight <= gross_weight AND fine_weight > 0) OR (line_kind IN ('Stone','Service') AND gross_weight IS NULL AND net_weight IS NULL AND fine_weight IS NULL AND lot_id IS NULL AND cardinality(piece_ids) = 0)) AND (lot_id IS NULL OR cardinality(piece_ids) = 0)");
                    table.CheckConstraint("ck_purchase_return_lines_tax", "cgst_amount >= 0 AND sgst_amount >= 0 AND utgst_amount >= 0 AND igst_amount >= 0 AND cess_amount >= 0 AND tax_amount >= 0");
                    table.ForeignKey(
                        name: "fk_purchase_return_lines_purchase_bill_lines_bill_line_id",
                        column: x => x.bill_line_id,
                        principalSchema: "purchasing",
                        principalTable: "purchase_bill_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_return_lines_purchase_returns_return_id",
                        column: x => x.return_id,
                        principalSchema: "purchasing",
                        principalTable: "purchase_returns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_accounting_events_return_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "return_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events",
                sql: "num_nonnulls(bill_id, payment_id, return_id) = 1");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_return_lines_bill_line_id",
                schema: "purchasing",
                table: "purchase_return_lines",
                column: "bill_line_id");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_return_lines_no",
                schema: "purchasing",
                table: "purchase_return_lines",
                columns: new[] { "return_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_approval_submission_id",
                schema: "purchasing",
                table: "purchase_returns",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_bill_id",
                schema: "purchasing",
                table: "purchase_returns",
                column: "bill_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_org_date",
                schema: "purchasing",
                table: "purchase_returns",
                columns: new[] { "organization_id", "return_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_unit_id",
                schema: "purchasing",
                table: "purchase_returns",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_returns_number",
                schema: "purchasing",
                table: "purchase_returns",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_accounting_events_returns_return_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "return_id",
                principalSchema: "purchasing",
                principalTable: "purchase_returns",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Guards (§14.4): a posted return changes only its accounting and stock answer; lines change only while the return is a draft,
            // except the stock value Inventory answers once after posting. Returns are never removed.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION purchasing.guard_purchase_return() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','stock_status','stock_document_id',
                  'stock_document_number','stock_message','stock_value','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Purchase returns are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Rejected','Cancelled') AND (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Purchase return % is %; only its stock and accounting status change.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER purchase_returns_guard BEFORE UPDATE OR DELETE ON purchasing.purchase_returns
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_purchase_return();

                CREATE FUNCTION purchasing.guard_purchase_return_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                BEGIN
                  IF TG_OP = 'INSERT' THEN
                    SELECT status INTO parent_status FROM purchasing.purchase_returns WHERE id = NEW.return_id;
                    IF parent_status <> 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Lines are added only to a draft return (the return is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  SELECT status INTO parent_status FROM purchasing.purchase_returns WHERE id = OLD.return_id;
                  IF TG_OP = 'DELETE' THEN
                    IF parent_status = 'Draft' THEN
                      RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a % return are never removed.', parent_status;
                  END IF;
                  IF parent_status = 'Draft' THEN
                    RETURN NEW;
                  END IF;
                  IF parent_status = 'Posted' AND OLD.stock_value IS NULL AND (to_jsonb(NEW) - 'stock_value') = (to_jsonb(OLD) - 'stock_value') THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % return cannot be changed.', parent_status;
                END $$;

                CREATE TRIGGER purchase_return_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON purchasing.purchase_return_lines
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_purchase_return_line();
                """);
            migrationBuilder.Sql(
                """
                GRANT SELECT, INSERT, UPDATE ON purchasing.purchase_returns, purchasing.purchase_return_lines TO nexora_purchasing_app;
                GRANT DELETE ON purchasing.purchase_return_lines TO nexora_purchasing_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_purchase_return_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_purchase_return() CASCADE;");
            migrationBuilder.Sql("DELETE FROM purchasing.purchase_accounting_events WHERE return_id IS NOT NULL;");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_accounting_events_returns_return_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropTable(
                name: "purchase_return_lines",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "purchase_returns",
                schema: "purchasing");

            migrationBuilder.DropIndex(
                name: "ix_purchase_accounting_events_return_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropColumn(
                name: "return_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events",
                sql: "num_nonnulls(bill_id, payment_id) = 1");
        }
    }
}
