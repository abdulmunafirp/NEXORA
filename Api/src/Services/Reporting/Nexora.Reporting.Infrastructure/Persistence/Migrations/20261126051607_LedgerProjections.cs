using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LedgerProjections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // C2 D7: the company row has no optimistic row version any more. EF scaffolds that as dropping "xmin", which is a
            // PostgreSQL system column (cannot be dropped and needs no change) – the scaffolded drop was removed.

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "engine_checked_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "engine_last_posted_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "engine_line_count",
                schema: "reporting",
                table: "reporting_companies",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_posted_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ledger_line_count",
                schema: "reporting",
                table: "reporting_companies",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "pending_since",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ledger_lines",
                schema: "reporting",
                columns: table => new
                {
                    gl_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    journal_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    journal_class = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    header_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    document_ref = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reversal_of_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_module = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    source_document_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    source_document_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    posted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ledger_lines", x => x.gl_entry_id);
                    table.CheckConstraint("ck_ledger_lines_journal_class", "journal_class IN ('Regular','Opening','Closing')");
                    table.CheckConstraint("ck_ledger_lines_one_side", "debit >= 0 AND credit >= 0 AND (debit = 0) <> (credit = 0)");
                });

            migrationBuilder.CreateTable(
                name: "open_items",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    side = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    document_ref = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    original_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    open_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_open_items", x => x.id);
                    table.CheckConstraint("ck_open_items_amounts", "open_amount >= 0 AND open_amount <= original_amount");
                    table.CheckConstraint("ck_open_items_side", "side IN ('Dr','Cr')");
                });

            migrationBuilder.CreateTable(
                name: "period_balances",
                schema: "reporting",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_class = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debit_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    credit_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_period_balances", x => new { x.organization_id, x.ledger_account_id, x.period_id, x.organization_unit_id, x.journal_class });
                    table.CheckConstraint("ck_period_balances_journal_class", "journal_class IN ('Regular','Opening','Closing')");
                    table.CheckConstraint("ck_period_balances_totals", "debit_total >= 0 AND credit_total >= 0");
                });

            migrationBuilder.CreateTable(
                name: "rebuild_runs",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    claimed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    entries_loaded = table.Column<int>(type: "integer", nullable: false),
                    open_items_loaded = table.Column<int>(type: "integer", nullable: false),
                    live_rows_merged = table.Column<int>(type: "integer", nullable: false),
                    live_checksum = table.Column<string>(type: "jsonb", nullable: true),
                    rebuilt_checksum = table.Column<string>(type: "jsonb", nullable: true),
                    matched = table.Column<bool>(type: "boolean", nullable: true),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rebuild_runs", x => x.id);
                    table.CheckConstraint("ck_rebuild_runs_kind", "kind IN ('InitialLoad','Manual')");
                    table.CheckConstraint("ck_rebuild_runs_status", "status IN ('Running','Completed','Failed')");
                });

            migrationBuilder.CreateTable(
                name: "reconciliation_runs",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    requested_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    claimed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    keys_compared = table.Column<int>(type: "integer", nullable: false),
                    differences = table.Column<int>(type: "integer", nullable: false),
                    engine_entry_count = table.Column<long>(type: "bigint", nullable: false),
                    reporting_entry_count = table.Column<long>(type: "bigint", nullable: false),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reconciliation_runs", x => x.id);
                    table.CheckConstraint("ck_reconciliation_runs_status", "status IN ('Running','Matched','Drift','Failed')");
                    table.CheckConstraint("ck_reconciliation_runs_trigger", "trigger IN ('Scheduled','Manual')");
                });

            migrationBuilder.CreateTable(
                name: "reconciliation_differences",
                schema: "reporting",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    period_id = table.Column<Guid>(type: "uuid", nullable: true),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reporting_debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reporting_credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    engine_debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    engine_credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    detail = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reconciliation_differences", x => new { x.run_id, x.seq });
                    table.CheckConstraint("ck_reconciliation_differences_kind", "kind IN ('Balance','EntryCount','OpenItem')");
                    table.ForeignKey(
                        name: "fk_reconciliation_differences_reconciliation_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "reporting",
                        principalTable: "reconciliation_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_lines_journal_id",
                schema: "reporting",
                table: "ledger_lines",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_lines_ledger",
                schema: "reporting",
                table: "ledger_lines",
                columns: new[] { "organization_id", "ledger_account_id", "posting_date", "journal_number", "line_no" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_lines_organization_id_organization_unit_id",
                schema: "reporting",
                table: "ledger_lines",
                columns: new[] { "organization_id", "organization_unit_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_lines_organization_id_party_id",
                schema: "reporting",
                table: "ledger_lines",
                columns: new[] { "organization_id", "party_id" },
                filter: "party_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_lines_organization_id_period_id",
                schema: "reporting",
                table: "ledger_lines",
                columns: new[] { "organization_id", "period_id" });

            migrationBuilder.CreateIndex(
                name: "ix_open_items_organization_id_due_date",
                schema: "reporting",
                table: "open_items",
                columns: new[] { "organization_id", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_open_items_organization_id_ledger_account_id",
                schema: "reporting",
                table: "open_items",
                columns: new[] { "organization_id", "ledger_account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_open_items_organization_id_party_id_status",
                schema: "reporting",
                table: "open_items",
                columns: new[] { "organization_id", "party_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_period_balances_organization_id_period_id",
                schema: "reporting",
                table: "period_balances",
                columns: new[] { "organization_id", "period_id" });

            migrationBuilder.CreateIndex(
                name: "ix_rebuild_runs_organization_id_requested_at",
                schema: "reporting",
                table: "rebuild_runs",
                columns: new[] { "organization_id", "requested_at" });

            migrationBuilder.CreateIndex(
                name: "ux_rebuild_runs_running",
                schema: "reporting",
                table: "rebuild_runs",
                column: "organization_id",
                unique: true,
                filter: "status = 'Running'");

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_runs_organization_id_started_at",
                schema: "reporting",
                table: "reconciliation_runs",
                columns: new[] { "organization_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ux_reconciliation_runs_running",
                schema: "reporting",
                table: "reconciliation_runs",
                column: "organization_id",
                unique: true,
                filter: "status = 'Running'");

            // Shadow tables of the shadow-and-swap run (Phase3_Database_Design.md §2.3): same columns as the live tables plus
            // run_id, no foreign keys; UNLOGGED because they are refilled from the Engine if lost.
            migrationBuilder.Sql("""
                CREATE UNLOGGED TABLE reporting.ledger_lines_shadow (
                    run_id uuid NOT NULL,
                    LIKE reporting.ledger_lines INCLUDING DEFAULTS,
                    CONSTRAINT pk_ledger_lines_shadow PRIMARY KEY (run_id, gl_entry_id));
                CREATE UNLOGGED TABLE reporting.open_items_shadow (
                    run_id uuid NOT NULL,
                    LIKE reporting.open_items INCLUDING DEFAULTS,
                    CONSTRAINT pk_open_items_shadow PRIMARY KEY (run_id, id));
                """);

            // Companies loaded by C1 have reference data but no ledger yet: load them once (shadow-and-swap initial load).
            migrationBuilder.Sql("UPDATE reporting.reporting_companies SET status = 'NotLoaded', next_attempt_at = NULL WHERE status IN ('Live', 'Loading');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS reporting.ledger_lines_shadow; DROP TABLE IF EXISTS reporting.open_items_shadow;");

            migrationBuilder.DropTable(
                name: "ledger_lines",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "open_items",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "period_balances",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "rebuild_runs",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "reconciliation_differences",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "reconciliation_runs",
                schema: "reporting");

            migrationBuilder.DropColumn(
                name: "engine_checked_at",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "engine_last_posted_at",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "engine_line_count",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "last_posted_at",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "ledger_line_count",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "pending_since",
                schema: "reporting",
                table: "reporting_companies");
        }
    }
}
