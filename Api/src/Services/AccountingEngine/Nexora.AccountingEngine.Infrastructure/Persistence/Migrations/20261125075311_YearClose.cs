using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class YearClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "year_close_requests",
                schema: "engine",
                columns: table => new
                {
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    net_result = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reason_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_year_close_requests", x => x.request_id);
                    table.CheckConstraint("ck_year_close_requests_kind", "kind IN ('Close','Reopen')");
                    table.CheckConstraint("ck_year_close_requests_outcome", "outcome IN ('Posted','Failed')");
                    table.ForeignKey(
                        name: "fk_year_close_requests_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_year_close_requests_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "year_opening_balances",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    closed_year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    as_of_date = table.Column<DateOnly>(type: "date", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_year_opening_balances", x => x.id);
                    table.CheckConstraint("ck_year_opening_balances_one_side", "debit >= 0 AND credit >= 0 AND (debit = 0 OR credit = 0)");
                    table.ForeignKey(
                        name: "fk_year_opening_balances_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_year_close_requests_journal_id",
                schema: "engine",
                table: "year_close_requests",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_year_close_requests_organization_id_year_id",
                schema: "engine",
                table: "year_close_requests",
                columns: new[] { "organization_id", "year_id" });

            migrationBuilder.CreateIndex(
                name: "ix_year_opening_balances_organization_id_closed_year_id",
                schema: "engine",
                table: "year_opening_balances",
                columns: new[] { "organization_id", "closed_year_id" });

            migrationBuilder.CreateIndex(
                name: "ux_year_opening_balances_current",
                schema: "engine",
                table: "year_opening_balances",
                columns: new[] { "organization_id", "year_id", "ledger_account_id", "organization_unit_id" },
                unique: true,
                filter: "superseded_at IS NULL");

            // Year-end saga (Phase2B_Database_Design.md 3.11): requests are append-only; snapshot rows are never deleted and
            // only superseded_at may be set, once.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION engine.guard_year_opening_balances() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'year opening balances cannot be deleted (they are superseded)'; END IF;
                  IF OLD.superseded_at IS NOT NULL OR (to_jsonb(NEW) - 'superseded_at') <> (to_jsonb(OLD) - 'superseded_at') THEN
                    RAISE EXCEPTION 'year opening balance % may only be superseded once; other columns never change', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER year_opening_balances_guard BEFORE UPDATE OR DELETE ON engine.year_opening_balances
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_year_opening_balances();
                CREATE TRIGGER year_opening_balances_no_truncate BEFORE TRUNCATE ON engine.year_opening_balances
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER year_close_requests_append_only BEFORE UPDATE OR DELETE ON engine.year_close_requests
                  FOR EACH ROW EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER year_close_requests_no_truncate BEFORE TRUNCATE ON engine.year_close_requests
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();

                GRANT SELECT, INSERT, UPDATE ON engine.year_opening_balances TO nexora_engine_app;
                GRANT SELECT, INSERT ON engine.year_close_requests TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_year_opening_balances() CASCADE;");
            migrationBuilder.DropTable(
                name: "year_close_requests",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "year_opening_balances",
                schema: "engine");
        }
    }
}
