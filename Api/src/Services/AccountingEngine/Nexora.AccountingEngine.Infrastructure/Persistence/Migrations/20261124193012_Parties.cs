using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Parties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_type",
                schema: "engine",
                table: "journals");

            migrationBuilder.AddColumn<DateOnly>(
                name: "document_date",
                schema: "engine",
                table: "journal_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "document_ref",
                schema: "engine",
                table: "journal_lines",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "due_date",
                schema: "engine",
                table: "journal_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_generated",
                schema: "engine",
                table: "journal_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "party_id",
                schema: "engine",
                table: "journal_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "address_types",
                schema: "engine",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    applies_to = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_address_types", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "addresses",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    region = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    country_code = table.Column<string>(type: "char(2)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_addresses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "parties",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    category = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    tax_id = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    credit_days = table.Column<int>(type: "integer", nullable: false),
                    receivable_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payable_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_parties", x => x.id);
                    table.CheckConstraint("ck_parties_accounts", "(party_type = 'Supplier' OR receivable_account_id IS NOT NULL) AND (party_type = 'Customer' OR payable_account_id IS NOT NULL)");
                    table.CheckConstraint("ck_parties_credit_days", "credit_days BETWEEN 0 AND 3650");
                    table.CheckConstraint("ck_parties_type", "party_type IN ('Customer','Supplier','Both')");
                    table.ForeignKey(
                        name: "fk_parties_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "open_items",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    side = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    document_ref = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    original_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    open_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_open_items", x => x.id);
                    table.CheckConstraint("ck_open_items_amounts", "original_amount > 0 AND open_amount >= 0 AND open_amount <= original_amount");
                    table.CheckConstraint("ck_open_items_kind", "kind IN ('Invoice','CreditNote','Advance','Opening')");
                    table.CheckConstraint("ck_open_items_side", "side IN ('Dr','Cr')");
                    table.CheckConstraint("ck_open_items_status", "status IN ('Open','PartlyAllocated','Settled','Reversed')");
                    table.CheckConstraint("ck_open_items_status_amount", "status <> 'Settled' OR open_amount = 0");
                    table.ForeignKey(
                        name: "fk_open_items_journal_lines_journal_line_id",
                        column: x => x.journal_line_id,
                        principalSchema: "engine",
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_open_items_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_open_items_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_open_items_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "engine",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_addresses",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    address_type_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    address_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_addresses", x => x.id);
                    table.ForeignKey(
                        name: "fk_party_addresses_address_types_address_type_code",
                        column: x => x.address_type_code,
                        principalSchema: "engine",
                        principalTable: "address_types",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_party_addresses_addresses_address_id",
                        column: x => x.address_id,
                        principalSchema: "engine",
                        principalTable: "addresses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_party_addresses_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "engine",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "engine",
                table: "address_types",
                columns: new[] { "code", "active", "applies_to", "name", "sort_order" },
                values: new object[,]
                {
                    { "BILLING", true, "Organization,Party,Customer", "Billing", 20 },
                    { "CORRESPONDENCE", true, "Organization,Party,Customer", "Correspondence", 40 },
                    { "REGISTERED", true, "Organization,Party,Customer", "Registered", 10 },
                    { "SHIPPING", true, "Organization,Party,Customer", "Shipping", 30 }
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_type",
                schema: "engine",
                table: "journals",
                sql: "journal_type IN ('General','Reversal','Receipt','Payment','Contra','Opening','Closing','Auto')");

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_party_id",
                schema: "engine",
                table: "journal_lines",
                column: "party_id",
                filter: "party_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journal_lines_due_date",
                schema: "engine",
                table: "journal_lines",
                sql: "due_date IS NULL OR document_date IS NULL OR due_date >= document_date");

            migrationBuilder.CreateIndex(
                name: "ix_open_items_journal_id",
                schema: "engine",
                table: "open_items",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_open_items_organization_unit_id",
                schema: "engine",
                table: "open_items",
                column: "organization_unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_open_items_party",
                schema: "engine",
                table: "open_items",
                columns: new[] { "organization_id", "party_id", "ledger_account_id", "status", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_open_items_party_id",
                schema: "engine",
                table: "open_items",
                column: "party_id");

            migrationBuilder.CreateIndex(
                name: "ux_open_items_journal_line_id",
                schema: "engine",
                table: "open_items",
                column: "journal_line_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_parties_organization_id_active",
                schema: "engine",
                table: "parties",
                columns: new[] { "organization_id", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_parties_organization_id_party_type",
                schema: "engine",
                table: "parties",
                columns: new[] { "organization_id", "party_type" });

            migrationBuilder.CreateIndex(
                name: "ix_party_addresses_address_id",
                schema: "engine",
                table: "party_addresses",
                column: "address_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_party_addresses_address_type_code",
                schema: "engine",
                table: "party_addresses",
                column: "address_type_code");

            migrationBuilder.CreateIndex(
                name: "ix_party_addresses_party_id_address_type_code",
                schema: "engine",
                table: "party_addresses",
                columns: new[] { "party_id", "address_type_code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_journal_lines_parties_party_id",
                schema: "engine",
                table: "journal_lines",
                column: "party_id",
                principalSchema: "engine",
                principalTable: "parties",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Phase2B_Database_Design.md §3.4–§3.5: case-insensitive party codes; open items change only through
            // allocations and reversals (open_amount, status), never deleted; runtime grants without DELETE.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_parties_code_ci ON engine.parties (organization_id, lower(code));");
            migrationBuilder.Sql(
                """
                CREATE FUNCTION engine.guard_open_items() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['open_amount','status','xmin'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'open items cannot be deleted'; END IF;
                  IF (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'open item % may change only its open amount and status', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER open_items_guard BEFORE UPDATE OR DELETE ON engine.open_items
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_open_items();
                CREATE TRIGGER open_items_no_truncate BEFORE TRUNCATE ON engine.open_items
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER parties_no_truncate BEFORE TRUNCATE ON engine.parties
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();

                GRANT SELECT, INSERT, UPDATE ON engine.parties, engine.open_items TO nexora_engine_app;
                GRANT SELECT, INSERT, UPDATE, DELETE ON engine.party_addresses, engine.addresses TO nexora_engine_app;
                GRANT SELECT ON engine.address_types TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_open_items() CASCADE;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS engine.ux_parties_code_ci;");
            migrationBuilder.DropForeignKey(
                name: "fk_journal_lines_parties_party_id",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.DropTable(
                name: "open_items",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "party_addresses",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "address_types",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "addresses",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "parties",
                schema: "engine");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_type",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropIndex(
                name: "ix_journal_lines_party_id",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journal_lines_due_date",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "document_date",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "document_ref",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "due_date",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "is_generated",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "party_id",
                schema: "engine",
                table: "journal_lines");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_type",
                schema: "engine",
                table: "journals",
                sql: "journal_type IN ('General','Reversal','Opening','Closing')");
        }
    }
}
