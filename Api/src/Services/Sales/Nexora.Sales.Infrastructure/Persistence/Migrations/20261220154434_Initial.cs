using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sales");

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "sales",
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
                schema: "sales",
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
                name: "document_sequences",
                schema: "sales",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "SalesOrder"),
                    scope_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    next_value = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_sequences", x => new { x.organization_id, x.document_type, x.scope_unit_id, x.year_id });
                    table.CheckConstraint("ck_document_sequences_next", "next_value > 0");
                    table.CheckConstraint("ck_document_sequences_type", "document_type IN ('SalesOrder')");
                    table.ForeignKey(
                        name: "fk_document_sequences_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sales_orders",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    customer_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    customer_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    customer_registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    order_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    booking_date = table.Column<DateOnly>(type: "date", nullable: false),
                    promised_date = table.Column<DateOnly>(type: "date", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    karigar_id = table.Column<Guid>(type: "uuid", nullable: true),
                    karigar_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    karigar_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    rate_option = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    draft_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false, defaultValue: "Draft"),
                    est_taxable = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    est_tax = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    est_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    suggested_advance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    inter_state = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    rate_version_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false, defaultValueSql: "'{}'::uuid[]"),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    confirmed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ready_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_orders", x => x.id);
                    table.CheckConstraint("ck_sales_orders_amounts", "est_taxable >= 0 AND est_tax >= 0 AND est_total >= 0 AND suggested_advance >= 0");
                    table.CheckConstraint("ck_sales_orders_dates", "promised_date >= booking_date");
                    table.CheckConstraint("ck_sales_orders_karigar", "karigar_id IS NULL OR order_type = 'Custom'");
                    table.CheckConstraint("ck_sales_orders_rate_option", "(order_type = 'Repair' AND rate_option = 'NotApplicable') OR (order_type <> 'Repair' AND rate_option IN ('Fixed','Unfixed'))");
                    table.CheckConstraint("ck_sales_orders_status", "status IN ('Draft','Confirmed','InProduction','Ready','CancelPending','Cancelled')");
                    table.CheckConstraint("ck_sales_orders_type", "order_type IN ('Custom','StockReservation','Repair')");
                    table.ForeignKey(
                        name: "fk_sales_orders_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_orders_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "sales",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sales_order_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    category_kind = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purity_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    purity_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    est_gross_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    est_net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    est_fine_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    pieces = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    making_basis = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    making_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    default_making_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    wastage_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    default_wastage_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    hallmark_charge = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    stone_details = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    est_stone_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    service_charge = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    customer_piece = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    design_ref = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    piece_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tag_no = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    hsn_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    tax_code_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tax_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    rate_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    est_metal_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    est_value_addition = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    est_making = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    est_hallmarking = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    est_line_value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    est_tax = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    pricing_overridden = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    photo_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_order_lines", x => x.id);
                    table.CheckConstraint("ck_sales_order_lines_amounts", "hallmark_charge >= 0 AND est_stone_value >= 0 AND est_metal_value >= 0 AND est_value_addition >= 0 AND est_making >= 0 AND est_hallmarking >= 0 AND est_line_value >= 0 AND est_tax >= 0");
                    table.CheckConstraint("ck_sales_order_lines_kind", "category_kind IN ('Jewellery','Metal','Service')");
                    table.CheckConstraint("ck_sales_order_lines_making", "(making_basis IS NULL OR making_basis IN ('PerGram','Fixed','PercentOfMetal')) AND (making_value IS NULL OR making_value >= 0) AND (default_making_value IS NULL OR default_making_value >= 0)");
                    table.CheckConstraint("ck_sales_order_lines_no", "line_no > 0");
                    table.CheckConstraint("ck_sales_order_lines_photos", "photo_count >= 0");
                    table.CheckConstraint("ck_sales_order_lines_pieces", "pieces > 0");
                    table.CheckConstraint("ck_sales_order_lines_purity", "purity_percent IS NULL OR (purity_percent > 0 AND purity_percent <= 100)");
                    table.CheckConstraint("ck_sales_order_lines_service", "service_charge IS NULL OR service_charge > 0");
                    table.CheckConstraint("ck_sales_order_lines_wastage", "(wastage_percent IS NULL OR (wastage_percent >= 0 AND wastage_percent <= 30)) AND (default_wastage_percent IS NULL OR (default_wastage_percent >= 0 AND default_wastage_percent <= 30))");
                    table.CheckConstraint("ck_sales_order_lines_weights", "(est_gross_weight IS NULL OR est_gross_weight >= 0) AND (est_net_weight IS NULL OR est_net_weight >= 0) AND (est_fine_weight IS NULL OR est_fine_weight >= 0) AND (est_gross_weight IS NULL OR est_net_weight IS NULL OR est_net_weight <= est_gross_weight)");
                    table.ForeignKey(
                        name: "fk_sales_order_lines_sales_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "sales",
                        principalTable: "sales_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_order_rate_locks",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    metal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lock_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rate_per_gram = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    locked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    est_net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    locked_net_weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    tolerance_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_order_rate_locks", x => x.id);
                    table.CheckConstraint("ck_sales_order_rate_locks_rate", "rate_per_gram > 0");
                    table.CheckConstraint("ck_sales_order_rate_locks_tolerance", "tolerance_percent >= 0 AND tolerance_percent <= 100");
                    table.CheckConstraint("ck_sales_order_rate_locks_weight", "est_net_weight >= 0 AND locked_net_weight >= est_net_weight");
                    table.ForeignKey(
                        name: "fk_sales_order_rate_locks_sales_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "sales",
                        principalTable: "sales_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_organizations_path",
                schema: "sales",
                table: "organizations",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_order_lines_order_id",
                schema: "sales",
                table: "sales_order_lines",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ux_sales_order_rate_locks_purity",
                schema: "sales",
                table: "sales_order_rate_locks",
                columns: new[] { "order_id", "purity_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sales_orders_customer",
                schema: "sales",
                table: "sales_orders",
                columns: new[] { "organization_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_orders_org_date",
                schema: "sales",
                table: "sales_orders",
                columns: new[] { "organization_id", "booking_date" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_sales_orders_unit_id",
                schema: "sales",
                table: "sales_orders",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_sales_orders_number",
                schema: "sales",
                table: "sales_orders",
                columns: new[] { "organization_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            // Phase4_Database_Design.md §18.4: a draft save renumbers the lines it keeps, so the line number is unique at commit.
            migrationBuilder.Sql(
                """
                ALTER TABLE sales.sales_order_lines ADD CONSTRAINT ux_sales_order_lines_no UNIQUE (order_id, line_no) DEFERRABLE INITIALLY DEFERRED;
                """);

            // Phase4_Database_Design.md §18.3–§18.5, §18.8: guard triggers and runtime-role grants.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION sales.guard_sales_order() RETURNS trigger LANGUAGE plpgsql AS $$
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

                CREATE TRIGGER sales_orders_guard BEFORE UPDATE OR DELETE ON sales.sales_orders
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_order();

                CREATE FUNCTION sales.guard_sales_order_line() RETURNS trigger LANGUAGE plpgsql AS $$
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

                CREATE TRIGGER sales_order_lines_guard BEFORE INSERT OR UPDATE OR DELETE ON sales.sales_order_lines
                  FOR EACH ROW EXECUTE FUNCTION sales.guard_sales_order_line();
                """);
            migrationBuilder.Sql(
                """
                REVOKE ALL ON SCHEMA sales FROM PUBLIC;
                GRANT USAGE ON SCHEMA sales TO nexora_sales_app;
                GRANT SELECT, INSERT, UPDATE ON sales.organizations, sales.sales_orders, sales.sales_order_lines, sales.document_sequences
                  TO nexora_sales_app;
                GRANT SELECT, INSERT ON sales.sales_order_rate_locks TO nexora_sales_app;
                GRANT DELETE ON sales.sales_order_lines TO nexora_sales_app;
                GRANT SELECT, INSERT, DELETE ON sales.processed_integration_events TO nexora_sales_app;

                CREATE SCHEMA IF NOT EXISTS wolverine;
                REVOKE ALL ON SCHEMA wolverine FROM PUBLIC;
                GRANT USAGE, CREATE ON SCHEMA wolverine TO nexora_sales_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sales.guard_sales_order_line() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS sales.guard_sales_order() CASCADE;");
            migrationBuilder.DropTable(
                name: "document_sequences",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_order_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_order_rate_locks",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_orders",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "organizations",
                schema: "sales");
        }
    }
}
