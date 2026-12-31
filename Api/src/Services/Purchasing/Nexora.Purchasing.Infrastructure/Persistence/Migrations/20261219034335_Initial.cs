using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "purchasing");

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_financial_entity = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    base_currency_code = table.Column<string>(type: "char(3)", nullable: true),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organizations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "processed_integration_events",
                schema: "purchasing",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consumer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_integration_events", x => new { x.event_id, x.consumer });
                });

            migrationBuilder.CreateTable(
                name: "purchase_bill_sequences",
                schema: "purchasing",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    next_value = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_bill_sequences", x => new { x.organization_id, x.scope_unit_id, x.year_id });
                    table.CheckConstraint("ck_purchase_bill_sequences_next", "next_value > 0");
                    table.ForeignKey(
                        name: "fk_purchase_bill_sequences_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_bills",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    party_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    party_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    party_registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    party_address = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    supplier_bill_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    supplier_bill_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    bill_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    inter_state = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    tax_treatment = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Charged"),
                    taxable_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    round_off = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_overridden = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    rate_version_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                    attachment_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    approval_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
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
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_bills", x => x.id);
                    table.CheckConstraint("ck_purchase_bills_accounting", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_purchase_bills_amounts", "taxable_amount >= 0 AND tax_amount >= 0 AND total_amount >= 0");
                    table.CheckConstraint("ck_purchase_bills_attachments", "attachment_count >= 0");
                    table.CheckConstraint("ck_purchase_bills_due", "due_date >= bill_date");
                    table.CheckConstraint("ck_purchase_bills_status", "status IN ('Draft','Submitted','Posted','Rejected','Cancelled')");
                    table.CheckConstraint("ck_purchase_bills_stock", "stock_status IN ('NotRequired','Pending','Received')");
                    table.CheckConstraint("ck_purchase_bills_tax_treatment", "tax_treatment IN ('Charged','NotCharged')");
                    table.ForeignKey(
                        name: "fk_purchase_bills_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_bills_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_accounting_events",
                schema: "purchasing",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_purchase_accounting_events", x => x.event_id);
                    table.CheckConstraint("ck_purchase_accounting_events_status", "status IN ('Pending','Posted','Failed')");
                    table.ForeignKey(
                        name: "fk_purchase_accounting_events_bills_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "purchasing",
                        principalTable: "purchase_bills",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_purchase_accounting_events_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "purchasing",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_bill_lines",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    line_kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    stone_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    tax_code_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tax_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    default_tax_code_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rate_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tax_rate_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    cgst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    sgst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    utgst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    igst_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cess_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    tax_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    lot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_bill_lines", x => x.id);
                    table.CheckConstraint("ck_purchase_bill_lines_amount", "amount > 0");
                    table.CheckConstraint("ck_purchase_bill_lines_kind", "line_kind IN ('Metal','Jewellery','Stone','Service')");
                    table.CheckConstraint("ck_purchase_bill_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_purchase_bill_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
                    table.CheckConstraint("ck_purchase_bill_lines_stock", "(line_kind IN ('Metal','Jewellery') AND purity_id IS NOT NULL AND purity_percent IS NOT NULL AND gross_weight > 0 AND fine_weight > 0) OR (line_kind IN ('Stone','Service') AND gross_weight IS NULL AND stone_weight IS NULL AND net_weight IS NULL AND fine_weight IS NULL)");
                    table.CheckConstraint("ck_purchase_bill_lines_tax", "cgst_amount >= 0 AND sgst_amount >= 0 AND utgst_amount >= 0 AND igst_amount >= 0 AND cess_amount >= 0 AND tax_amount >= 0");
                    table.CheckConstraint("ck_purchase_bill_lines_weights", "(gross_weight IS NULL OR gross_weight >= 0) AND (stone_weight IS NULL OR stone_weight >= 0) AND (net_weight IS NULL OR net_weight >= 0) AND (fine_weight IS NULL OR fine_weight >= 0)");
                    table.ForeignKey(
                        name: "fk_purchase_bill_lines_purchase_bills_bill_id",
                        column: x => x.bill_id,
                        principalSchema: "purchasing",
                        principalTable: "purchase_bills",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_organizations_path",
                schema: "purchasing",
                table: "organizations",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_accounting_events_bill_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "bill_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_accounting_events_organization_id",
                schema: "purchasing",
                table: "purchase_accounting_events",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_bill_lines_no",
                schema: "purchasing",
                table: "purchase_bill_lines",
                columns: new[] { "bill_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_bills_approval_submission_id",
                schema: "purchasing",
                table: "purchase_bills",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_bills_org_date",
                schema: "purchasing",
                table: "purchase_bills",
                columns: new[] { "organization_id", "bill_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_bills_party_id",
                schema: "purchasing",
                table: "purchase_bills",
                column: "party_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_bills_unit_id",
                schema: "purchasing",
                table: "purchase_bills",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_bills_number",
                schema: "purchasing",
                table: "purchase_bills",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_purchase_bills_supplier_no",
                schema: "purchasing",
                table: "purchase_bills",
                columns: new[] { "organization_id", "party_id", "year_id", "supplier_bill_key" },
                unique: true,
                filter: "status NOT IN ('Cancelled','Rejected')");

            // Phase4_Database_Design.md §12.3–§12.6: guard triggers and runtime-role grants.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION purchasing.guard_purchase_bill() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['accounting_status','journal_id','journal_number','accounting_message','stock_status',
                  'stock_document_id','stock_document_number','attachment_count','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Supplier bills are never removed.';
                  END IF;
                  IF OLD.status IN ('Posted','Rejected','Cancelled') AND (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'record_immutable: Supplier bill % is %; only its accounting, stock and attachment status change.', OLD.id, OLD.status;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER purchase_bills_guard BEFORE UPDATE OR DELETE ON purchasing.purchase_bills
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_purchase_bill();

                CREATE FUNCTION purchasing.guard_purchase_bill_line() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                DECLARE lot text[] := ARRAY['lot_id','lot_number'];
                BEGIN
                  IF TG_OP = 'INSERT' THEN
                    SELECT status INTO parent_status FROM purchasing.purchase_bills WHERE id = NEW.bill_id;
                    IF parent_status <> 'Draft' THEN
                      RAISE EXCEPTION 'record_immutable: Lines are added only to a draft bill (the bill is %).', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  SELECT status INTO parent_status FROM purchasing.purchase_bills WHERE id = OLD.bill_id;
                  IF TG_OP = 'DELETE' THEN
                    IF parent_status = 'Draft' THEN
                      RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'record_immutable: Lines of a % bill are never removed.', parent_status;
                  END IF;
                  IF parent_status IN ('Draft','Submitted') THEN
                    RETURN NEW;
                  END IF;
                  IF OLD.lot_id IS NULL AND OLD.lot_number IS NULL AND (to_jsonb(NEW) - lot) = (to_jsonb(OLD) - lot) THEN
                    RETURN NEW;
                  END IF;
                  RAISE EXCEPTION 'record_immutable: Lines of a % bill cannot be changed; only the received lot is recorded once.', parent_status;
                END $$;

                CREATE TRIGGER purchase_bill_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON purchasing.purchase_bill_lines
                  FOR EACH ROW EXECUTE FUNCTION purchasing.guard_purchase_bill_line();
                """);
            migrationBuilder.Sql(
                """
                REVOKE ALL ON SCHEMA purchasing FROM PUBLIC;
                GRANT USAGE ON SCHEMA purchasing TO nexora_purchasing_app;
                GRANT SELECT, INSERT, UPDATE ON purchasing.organizations, purchasing.purchase_bills, purchasing.purchase_bill_lines,
                  purchasing.purchase_bill_sequences, purchasing.purchase_accounting_events TO nexora_purchasing_app;
                GRANT DELETE ON purchasing.purchase_bill_lines TO nexora_purchasing_app;
                GRANT SELECT, INSERT, DELETE ON purchasing.processed_integration_events TO nexora_purchasing_app;

                CREATE SCHEMA IF NOT EXISTS wolverine;
                REVOKE ALL ON SCHEMA wolverine FROM PUBLIC;
                GRANT USAGE, CREATE ON SCHEMA wolverine TO nexora_purchasing_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_purchase_bill_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS purchasing.guard_purchase_bill() CASCADE;");
            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "purchase_accounting_events",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "purchase_bill_lines",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "purchase_bill_sequences",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "purchase_bills",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "organizations",
                schema: "purchasing");
        }
    }
}
