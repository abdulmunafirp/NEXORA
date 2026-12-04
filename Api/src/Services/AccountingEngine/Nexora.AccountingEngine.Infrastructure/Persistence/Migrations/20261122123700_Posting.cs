using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Posting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gl_entries",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    journal_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    journal_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency_code = table.Column<string>(type: "char(3)", nullable: false),
                    exchange_rate = table.Column<decimal>(type: "numeric(19,8)", precision: 19, scale: 8, nullable: false),
                    base_debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    source_module = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    source_document_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    source_document_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gl_entries", x => x.id);
                    table.CheckConstraint("ck_gl_entries_one_side", "base_debit >= 0 AND base_credit >= 0 AND debit >= 0 AND credit >= 0 AND (base_debit = 0) <> (base_credit = 0)");
                    table.ForeignKey(
                        name: "fk_gl_entries_journal_line_journal_line_id",
                        column: x => x.journal_line_id,
                        principalSchema: "engine",
                        principalTable: "journal_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_gl_entries_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_gl_entries_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "posting_requests",
                schema: "engine",
                columns: table => new
                {
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    result = table.Column<string>(type: "jsonb", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_posting_requests", x => new { x.journal_id, x.action });
                    table.CheckConstraint("ck_posting_requests_action", "action IN ('post','reverse')");
                    table.ForeignKey(
                        name: "fk_posting_requests_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_gl_entries_journal_id",
                schema: "engine",
                table: "gl_entries",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_gl_entries_ledger",
                schema: "engine",
                table: "gl_entries",
                columns: new[] { "organization_id", "ledger_account_id", "posting_date", "journal_number", "line_no" });

            migrationBuilder.CreateIndex(
                name: "ix_gl_entries_organization_id_organization_unit_id",
                schema: "engine",
                table: "gl_entries",
                columns: new[] { "organization_id", "organization_unit_id" });

            migrationBuilder.CreateIndex(
                name: "ix_gl_entries_organization_id_period_id",
                schema: "engine",
                table: "gl_entries",
                columns: new[] { "organization_id", "period_id" });

            migrationBuilder.CreateIndex(
                name: "ux_gl_entries_journal_line_id",
                schema: "engine",
                table: "gl_entries",
                column: "journal_line_id",
                unique: true);
            // Derived balances and gapless counters (design §4.3): written only with SQL inside the posting transaction.
            migrationBuilder.Sql(
                """
                CREATE TABLE engine.account_balances (
                  organization_id uuid NOT NULL REFERENCES engine.organizations (id) ON DELETE RESTRICT,
                  ledger_account_id uuid NOT NULL,
                  period_id uuid NOT NULL,
                  organization_unit_id uuid NOT NULL,
                  year_id uuid NOT NULL,
                  period_start_date date NOT NULL,
                  period_end_date date NOT NULL,
                  debit_total numeric(19,4) NOT NULL DEFAULT 0,
                  credit_total numeric(19,4) NOT NULL DEFAULT 0,
                  last_posted_at timestamptz NOT NULL,
                  CONSTRAINT pk_account_balances PRIMARY KEY (organization_id, ledger_account_id, period_id, organization_unit_id),
                  CONSTRAINT ck_account_balances_totals CHECK (debit_total >= 0 AND credit_total >= 0));
                CREATE INDEX ix_account_balances_organization_id_period_id ON engine.account_balances (organization_id, period_id);
                CREATE INDEX ix_account_balances_organization_id_period_end_date ON engine.account_balances (organization_id, period_end_date);

                CREATE TABLE engine.number_sequences (
                  organization_id uuid NOT NULL REFERENCES engine.organizations (id) ON DELETE RESTRICT,
                  journal_type varchar(30) NOT NULL,
                  year_id uuid NOT NULL,
                  next_value bigint NOT NULL DEFAULT 1,
                  format_snapshot varchar(100) NOT NULL,
                  last_number varchar(50),
                  updated_at timestamptz NOT NULL,
                  CONSTRAINT pk_number_sequences PRIMARY KEY (organization_id, journal_type, year_id),
                  CONSTRAINT ck_number_sequences_next_value CHECK (next_value >= 1));
                """);

            // Immutability (design §4.5): append-only for every role, including the owner.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER gl_entries_append_only BEFORE UPDATE OR DELETE ON engine.gl_entries
                  FOR EACH ROW EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER gl_entries_no_truncate BEFORE TRUNCATE ON engine.gl_entries
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER posting_requests_append_only BEFORE UPDATE OR DELETE ON engine.posting_requests
                  FOR EACH ROW EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER posting_requests_no_truncate BEFORE TRUNCATE ON engine.posting_requests
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER account_balances_no_truncate BEFORE TRUNCATE ON engine.account_balances
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                """);

            // Runtime login (design §4.6): no UPDATE / DELETE on GL rows and stored results; balances and counters are updated.
            migrationBuilder.Sql(
                """
                GRANT SELECT, INSERT ON engine.gl_entries, engine.posting_requests TO nexora_engine_app;
                GRANT SELECT, INSERT, UPDATE ON engine.account_balances, engine.number_sequences TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS engine.number_sequences; DROP TABLE IF EXISTS engine.account_balances;");
            migrationBuilder.DropTable(
                name: "gl_entries",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "posting_requests",
                schema: "engine");
        }
    }
}
