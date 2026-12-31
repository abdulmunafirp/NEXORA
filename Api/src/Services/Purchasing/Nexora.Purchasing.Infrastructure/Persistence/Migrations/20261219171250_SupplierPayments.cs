using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SupplierPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Phase4_Database_Design.md §14.5: the bill sequence table becomes the shared document sequence table; existing rows keep
            // their values (gapless numbering continues) and become document type PurchaseBill.
            migrationBuilder.Sql(
                """
                ALTER TABLE purchasing.purchase_bill_sequences RENAME TO document_sequences;
                ALTER TABLE purchasing.document_sequences RENAME CONSTRAINT ck_purchase_bill_sequences_next TO ck_document_sequences_next;
                ALTER TABLE purchasing.document_sequences RENAME CONSTRAINT fk_purchase_bill_sequences_organizations_organization_id
                  TO fk_document_sequences_organizations_organization_id;
                ALTER TABLE purchasing.document_sequences ADD COLUMN document_type character varying(20) NOT NULL DEFAULT 'PurchaseBill';
                ALTER TABLE purchasing.document_sequences DROP CONSTRAINT pk_purchase_bill_sequences;
                ALTER TABLE purchasing.document_sequences ADD CONSTRAINT pk_document_sequences
                  PRIMARY KEY (organization_id, document_type, scope_unit_id, year_id);
                ALTER TABLE purchasing.document_sequences ADD CONSTRAINT ck_document_sequences_type
                  CHECK (document_type IN ('PurchaseBill','SupplierPayment','PurchaseReturn'));
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "bill_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "payment_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "supplier_payments",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    mode = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    bank_account_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    instrument_no = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    instrument_date = table.Column<DateOnly>(type: "date", nullable: true),
                    paid_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    allocated_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    advance_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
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
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_payments", x => x.id);
                    table.CheckConstraint("ck_supplier_payments_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_supplier_payments_amounts", "paid_amount >= 0 AND discount_amount >= 0 AND allocated_amount >= 0 AND advance_amount >= 0");
                    table.CheckConstraint("ck_supplier_payments_cheque", "mode <> 'Cheque' OR (instrument_no IS NOT NULL AND instrument_date IS NOT NULL)");
                    table.CheckConstraint("ck_supplier_payments_mode", "mode IN ('BankTransfer','Cheque','Cash','Upi')");
                    table.CheckConstraint("ck_supplier_payments_mode_kind", "bank_account_kind IN ('Bank','Cash') AND (mode = 'Cash') = (bank_account_kind = 'Cash')");
                    table.CheckConstraint("ck_supplier_payments_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
                    table.CheckConstraint("ck_supplier_payments_totals", "allocated_amount = paid_amount - advance_amount + discount_amount AND paid_amount + discount_amount > 0");
                    table.ForeignKey(
                        name: "fk_supplier_payments_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_supplier_payments_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "supplier_payment_allocations",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_ref = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    outstanding_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    discount_overridden = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_payment_allocations", x => x.id);
                    table.CheckConstraint("ck_supplier_payment_allocations_amounts", "amount >= 0 AND discount_amount >= 0 AND outstanding_amount > 0 AND amount + discount_amount > 0 AND amount + discount_amount <= outstanding_amount");
                    table.CheckConstraint("ck_supplier_payment_allocations_no", "line_no > 0");
                    table.ForeignKey(
                        name: "fk_supplier_payment_allocations_supplier_payments_payment_id",
                        column: x => x.payment_id,
                        principalSchema: "purchasing",
                        principalTable: "supplier_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_accounting_events_payment_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "payment_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events",
                sql: "num_nonnulls(bill_id, payment_id) = 1");

            migrationBuilder.CreateIndex(
                name: "ux_supplier_payment_allocations_no",
                schema: "purchasing",
                table: "supplier_payment_allocations",
                columns: new[] { "payment_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_supplier_payment_allocations_ref",
                schema: "purchasing",
                table: "supplier_payment_allocations",
                columns: new[] { "payment_id", "document_ref" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_supplier_payments_approval_submission_id",
                schema: "purchasing",
                table: "supplier_payments",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_supplier_payments_org_date",
                schema: "purchasing",
                table: "supplier_payments",
                columns: new[] { "organization_id", "payment_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_payments_party_date",
                schema: "purchasing",
                table: "supplier_payments",
                columns: new[] { "organization_id", "party_id", "payment_date" });

            migrationBuilder.CreateIndex(
                name: "ix_supplier_payments_unit_id",
                schema: "purchasing",
                table: "supplier_payments",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_supplier_payments_number",
                schema: "purchasing",
                table: "supplier_payments",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_purchase_accounting_events_payments_payment_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "payment_id",
                principalSchema: "purchasing",
                principalTable: "supplier_payments",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Phase4_Database_Design.md §14.2, §14.3, §14.6: guard triggers and runtime-role grants.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION purchasing.guard_supplier_payment() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Supplier payments are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Rejected','Cancelled') AND (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Supplier payment % is %; only its accounting status changes.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER supplier_payments_guard BEFORE UPDATE OR DELETE ON purchasing.supplier_payments
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_supplier_payment();

                CREATE FUNCTION purchasing.guard_supplier_payment_allocation() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE recheck text[] := ARRAY['outstanding_amount'];
                BEGIN
                  IF TG_OP = 'INSERT' THEN
                    SELECT status INTO parent_status FROM purchasing.supplier_payments WHERE id = NEW.payment_id;
                    IF parent_status <> 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Allocations are added only to a draft payment (the payment is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  SELECT status INTO parent_status FROM purchasing.supplier_payments WHERE id = OLD.payment_id;
                  IF TG_OP = 'DELETE' THEN
                    IF parent_status = 'Draft' THEN
                      RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Allocations of a % payment are never removed.', parent_status;
                  END IF;
                  IF parent_status = 'Draft' THEN
                    RETURN NEW;
                  END IF;
                  IF parent_status = 'Submitted' AND (to_jsonb(NEW) - recheck) = (to_jsonb(OLD) - recheck) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Allocations of a % payment cannot be changed.', parent_status;
                END $$;

                CREATE TRIGGER supplier_payment_allocations_guard BEFORE INSERT OR UPDATE OR DELETE ON purchasing.supplier_payment_allocations
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_supplier_payment_allocation();
                """);
            migrationBuilder.Sql(
                """
                GRANT SELECT, INSERT, UPDATE ON purchasing.supplier_payments, purchasing.supplier_payment_allocations TO nexora_purchasing_app;
                GRANT DELETE ON purchasing.supplier_payment_allocations TO nexora_purchasing_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_supplier_payment_allocation() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_supplier_payment() CASCADE;");

            migrationBuilder.DropForeignKey(
                name: "fk_purchase_accounting_events_payments_payment_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropTable(
                name: "supplier_payment_allocations",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "supplier_payments",
                schema: "purchasing");

            migrationBuilder.DropIndex(
                name: "ix_purchase_accounting_events_payment_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_purchase_accounting_events_owner",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.DropColumn(
                name: "payment_id",
                schema: "purchasing",
                table: "purchase_accounting_events");

            migrationBuilder.Sql("DELETE FROM purchasing.purchase_accounting_events WHERE bill_id IS NULL;");

            migrationBuilder.AlterColumn<Guid>(
                name: "bill_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.Sql(
                """
                DELETE FROM purchasing.document_sequences WHERE document_type <> 'PurchaseBill';
                ALTER TABLE purchasing.document_sequences DROP CONSTRAINT ck_document_sequences_type;
                ALTER TABLE purchasing.document_sequences DROP CONSTRAINT pk_document_sequences;
                ALTER TABLE purchasing.document_sequences DROP COLUMN document_type;
                ALTER TABLE purchasing.document_sequences ADD CONSTRAINT pk_purchase_bill_sequences PRIMARY KEY (organization_id, scope_unit_id, year_id);
                ALTER TABLE purchasing.document_sequences RENAME CONSTRAINT ck_document_sequences_next TO ck_purchase_bill_sequences_next;
                ALTER TABLE purchasing.document_sequences RENAME CONSTRAINT fk_document_sequences_organizations_organization_id
                  TO fk_purchase_bill_sequences_organizations_organization_id;
                ALTER TABLE purchasing.document_sequences RENAME TO purchase_bill_sequences;
                """);
        }
    }
}
