using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationalReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "operational_reconciliation_runs",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    outcome = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "Running"),
                    window_from = table.Column<DateOnly>(type: "date", nullable: false),
                    window_to = table.Column<DateOnly>(type: "date", nullable: false),
                    documents_checked = table.Column<int>(type: "integer", nullable: false),
                    differences_documents = table.Column<int>(type: "integer", nullable: false),
                    differences_stock = table.Column<int>(type: "integer", nullable: false),
                    differences_payable = table.Column<int>(type: "integer", nullable: false),
                    differences_open_items = table.Column<int>(type: "integer", nullable: false),
                    differences_stock_legs = table.Column<int>(type: "integer", nullable: false),
                    stock_expected = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    stock_gl = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    payable_expected = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    payable_gl = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    accrual_unbilled = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    accrual_gl = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    open_exceptions = table.Column<int>(type: "integer", nullable: false),
                    pending_events = table.Column<int>(type: "integer", nullable: false),
                    truncated = table.Column<bool>(type: "boolean", nullable: false),
                    failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    requested_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    claimed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_operational_reconciliation_runs", x => x.id);
                    table.CheckConstraint("ck_operational_reconciliation_runs_outcome", "outcome IN ('Running','Matched','Drift','Failed')");
                    table.CheckConstraint("ck_operational_reconciliation_runs_trigger", "trigger IN ('Scheduled','Manual')");
                });

            migrationBuilder.CreateTable(
                name: "operational_reconciliation_differences",
                schema: "reporting",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    check_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    source_module = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    document_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    document_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    source_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    expected = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    actual = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    difference = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_operational_reconciliation_differences", x => new { x.run_id, x.seq });
                    table.CheckConstraint("ck_operational_reconciliation_differences_check", "check_code IN ('D','S','M','O','K','J')");
                    table.CheckConstraint("ck_operational_reconciliation_differences_kind", "kind IN ('EventMissing','JournalMissing','AnswerMissing','StatusMismatch','JournalWithoutDocument','DuplicateJournal','StockValue','StockAccount','StockLocation','MetalPayable','OpenItems','StockPending','StockFailed','JobWorkAccrual','UnbilledJobWork')");
                    table.ForeignKey(
                        name: "fk_operational_reconciliation_differences_operational_runs_run",
                        column: x => x.run_id,
                        principalSchema: "reporting",
                        principalTable: "operational_reconciliation_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_operational_reconciliation_runs_org_started",
                schema: "reporting",
                table: "operational_reconciliation_runs",
                columns: new[] { "organization_id", "started_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_operational_reconciliation_runs_running",
                schema: "reporting",
                table: "operational_reconciliation_runs",
                column: "organization_id",
                unique: true,
                filter: "outcome = 'Running'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "operational_reconciliation_differences",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "operational_reconciliation_runs",
                schema: "reporting");
        }
    }
}
