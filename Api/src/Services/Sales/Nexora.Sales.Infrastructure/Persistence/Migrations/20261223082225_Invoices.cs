using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Invoices : Migration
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
                name: "invoice_id",
                schema: "sales",
                table: "sales_accounting_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "sales_invoices",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    is_walk_in = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    walk_in_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    walk_in_mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    customer_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    customer_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    customer_registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    invoice_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    inter_state = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    metal_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    value_addition = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    stones = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    hallmarking = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    service_charges = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    sgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    utgst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    igst = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    cess = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    round_off = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    rate_version_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                    approval_reasons = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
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
                    table.PrimaryKey("pk_sales_invoices", x => x.id);
                    table.CheckConstraint("ck_sales_invoices_accounting_status", "accounting_status IN ('NotRequired','Pending','Posted','Failed')");
                    table.CheckConstraint("ck_sales_invoices_amounts", "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0 AND service_charges >= 0 AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND utgst >= 0 AND igst >= 0 AND cess >= 0 AND total >= 0");
                    table.CheckConstraint("ck_sales_invoices_number", "status NOT IN ('Posted') OR number IS NOT NULL");
                    table.CheckConstraint("ck_sales_invoices_status", "status IN ('Draft','PendingApproval','Posted','Cancelled')");
                    table.CheckConstraint("ck_sales_invoices_stock_status", "stock_status IN ('None','Pending','Issued','Failed')");
                    table.CheckConstraint("ck_sales_invoices_total", "total = taxable + cgst + sgst + utgst + igst + cess + round_off AND discount <= making");
                    table.CheckConstraint("ck_sales_invoices_walk_in", "NOT is_walk_in OR walk_in_name IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_sales_invoices_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_invoices_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sales_invoice_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tag_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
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
                    rate_source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "Board"),
                    board_rate = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    rate = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    wastage_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    making_basis = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    making_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    metal_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    value_addition = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    discount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    stones = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    hallmarking = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    service_charge = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    tax = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    line_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    tax_code_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tax_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    tax_rate_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false, defaultValue: 0m),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    cost = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    is_posted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_invoice_lines", x => x.id);
                    table.CheckConstraint("ck_sales_invoice_lines_amounts", "metal_value >= 0 AND value_addition >= 0 AND making >= 0 AND discount >= 0 AND stones >= 0 AND hallmarking >= 0 AND service_charge >= 0 AND taxable >= 0 AND tax >= 0 AND line_value >= 0 AND (cost IS NULL OR cost >= 0) AND (rate IS NULL OR rate > 0) AND (board_rate IS NULL OR board_rate > 0)");
                    table.CheckConstraint("ck_sales_invoice_lines_discount", "discount <= making");
                    table.CheckConstraint("ck_sales_invoice_lines_kind", "kind IN ('Piece')");
                    table.CheckConstraint("ck_sales_invoice_lines_making", "making_basis IN ('PerGram','Fixed','PercentOfMetal') AND making_value >= 0 AND wastage_percent >= 0 AND wastage_percent <= 30");
                    table.CheckConstraint("ck_sales_invoice_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_sales_invoice_lines_piece", "kind <> 'Piece' OR (piece_id IS NOT NULL AND tag_no IS NOT NULL)");
                    table.CheckConstraint("ck_sales_invoice_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
                    table.CheckConstraint("ck_sales_invoice_lines_rate_source", "rate_source IN ('Board','Override')");
                    table.CheckConstraint("ck_sales_invoice_lines_weights", "gross_weight >= 0 AND stone_weight >= 0 AND net_weight >= 0 AND fine_weight >= 0 AND net_weight <= gross_weight");
                    table.ForeignKey(
                        name: "fk_sales_invoice_lines_sales_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "sales",
                        principalTable: "sales_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_invoice_tenders",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_sales_invoice_tenders", x => x.id);
                    table.CheckConstraint("ck_sales_invoice_tenders_account", "bank_account_id IS NOT NULL AND bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))");
                    table.CheckConstraint("ck_sales_invoice_tenders_amount", "amount > 0");
                    table.CheckConstraint("ck_sales_invoice_tenders_mode", "mode IN ('Cash','Card','Upi','BankTransfer','Cheque')");
                    table.CheckConstraint("ck_sales_invoice_tenders_no", "line_no > 0");
                    table.ForeignKey(
                        name: "fk_sales_invoice_tenders_sales_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "sales",
                        principalTable: "sales_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sales_accounting_events_invoice_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "invoice_id");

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

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoice_lines_invoice",
                schema: "sales",
                table: "sales_invoice_lines",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ux_sales_invoice_lines_piece",
                schema: "sales",
                table: "sales_invoice_lines",
                column: "piece_id",
                unique: true,
                filter: "piece_id IS NOT NULL AND is_posted");

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoice_tenders_invoice",
                schema: "sales",
                table: "sales_invoice_tenders",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_approval_submission_id",
                schema: "sales",
                table: "sales_invoices",
                column: "approval_submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_customer",
                schema: "sales",
                table: "sales_invoices",
                columns: new[] { "organization_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_org_date",
                schema: "sales",
                table: "sales_invoices",
                columns: new[] { "organization_id", "invoice_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_unit_id",
                schema: "sales",
                table: "sales_invoices",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_sales_invoices_number",
                schema: "sales",
                table: "sales_invoices",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_sales_accounting_events_invoices_invoice_id",
                schema: "sales",
                table: "sales_accounting_events",
                column: "invoice_id",
                principalSchema: "sales",
                principalTable: "sales_invoices",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Phase4_Database_Design.md §20: a draft save renumbers the lines it keeps, so the line number is unique at commit.
            migrationBuilder.Sql(
                """
                ALTER TABLE sales.sales_invoice_lines ADD CONSTRAINT ux_sales_invoice_lines_no UNIQUE (invoice_id, line_no) DEFERRABLE INITIALLY DEFERRED;
                """);

            // Phase4_Database_Design.md §20–§21 (C9a): posted invoices, their lines and tenders are frozen; only Inventory's and the Engine's
            // answers change a posted invoice and the cost (COGS) is set once on its lines; runtime-role grants.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.guard_sales_invoice() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE posted_keep text[] := ARRAY['stock_status','stock_document_number','stock_message',
                  'accounting_status','journal_id','journal_number','accounting_message','modified_at','modified_by'];
                DECLARE cancelled_keep text[] := ARRAY['modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'record_immutable: Sales invoices are never removed.';
                  END IF;
                  IF OLD.status = 'Cancelled' AND (to_jsonb(NEW) - cancelled_keep) <> (to_jsonb(OLD) - cancelled_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Sales invoice % is cancelled and cannot change.', OLD.id;
                  END IF;
                  IF OLD.status = 'Posted' AND (to_jsonb(NEW) - posted_keep) <> (to_jsonb(OLD) - posted_keep) THEN
                    RAISE EXCEPTION 'record_immutable: Sales invoice % is posted; only its stock and accounting answers change.', OLD.number;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER sales_invoices_guard BEFORE UPDATE OR DELETE ON sales.sales_invoices
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_invoice();

                CREATE FUNCTION sales.guard_sales_invoice_line() RETURNS trigger LANGUAGE plpgsql AS $$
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

                CREATE TRIGGER sales_invoice_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.sales_invoice_lines
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_invoice_line();

                CREATE FUNCTION sales.guard_sales_invoice_tender() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                BEGIN
                  SELECT status INTO parent_status FROM sales.sales_invoices WHERE id = COALESCE(NEW.invoice_id, OLD.invoice_id);
                  IF TG_OP = 'INSERT' THEN
                    IF parent_status IN ('Posted','Cancelled') THEN
                      RAISE EXCEPTION 'record_immutable: Tenders cannot be added to a % sales invoice.', parent_status;
                    END IF;
                    RETURN NEW;
                  END IF;
                  IF OLD.is_posted THEN
                    RAISE EXCEPTION 'record_immutable: Tenders of a posted sales invoice cannot change.';
                  END IF;
                  IF parent_status = 'Cancelled' THEN
                    RAISE EXCEPTION 'record_immutable: Tenders of a cancelled sales invoice cannot change.';
                  END IF;
                  RETURN COALESCE(NEW, OLD);
                END $$;

                CREATE TRIGGER sales_invoice_tenders_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.sales_invoice_tenders
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_invoice_tender();

                GRANT SELECT, INSERT, UPDATE ON sales.sales_invoices, sales.sales_invoice_lines, sales.sales_invoice_tenders TO nexora_sales_app;
                GRANT DELETE ON sales.sales_invoice_lines, sales.sales_invoice_tenders TO nexora_sales_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sales.guard_sales_invoice_tender() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sales.guard_sales_invoice_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sales.guard_sales_invoice() CASCADE;");
            migrationBuilder.DropForeignKey(
                name: "fk_sales_accounting_events_invoices_invoice_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.DropTable(
                name: "sales_invoice_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_invoice_tenders",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_invoices",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sales_accounting_events_invoice_id",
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
                name: "invoice_id",
                schema: "sales",
                table: "sales_accounting_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_accounting_events_owner",
                schema: "sales",
                table: "sales_accounting_events",
                sql: "num_nonnulls(advance_id, order_id) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_sequences_type",
                schema: "sales",
                table: "document_sequences",
                sql: "document_type IN ('SalesOrder','SalesAdvance')");
        }
    }
}
