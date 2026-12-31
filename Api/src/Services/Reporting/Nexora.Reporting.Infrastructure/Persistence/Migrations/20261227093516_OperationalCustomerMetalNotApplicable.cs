using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Check C "not applicable" (old gold not used by the company): difference kind <c>CustomerMetalNotApplicable</c> and the run flag
    /// <c>customer_metal_applicable</c> (true for every existing run). Author: admin@nexroa.com · © 2026 NEXORA.
    /// </summary>
    public partial class OperationalCustomerMetalNotApplicable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            // Existing runs keep their recorded results: check C was applicable (Matched / Drift) in every run before this change.
            migrationBuilder.AddColumn<bool>(
                name: "customer_metal_applicable",
                schema: "reporting",
                table: "operational_reconciliation_runs",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "kind IN ('EventMissing','JournalMissing','AnswerMissing','StatusMismatch','JournalWithoutDocument','DuplicateJournal','StockValue','StockAccount','StockLocation','MetalPayable','OpenItems','StockPending','StockFailed','JobWorkAccrual','UnbilledJobWork','CustomerMetalPayable','CustomerMetalMapping','CustomerMetalNotApplicable')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            migrationBuilder.DropColumn(
                name: "customer_metal_applicable",
                schema: "reporting",
                table: "operational_reconciliation_runs");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "kind IN ('EventMissing','JournalMissing','AnswerMissing','StatusMismatch','JournalWithoutDocument','DuplicateJournal','StockValue','StockAccount','StockLocation','MetalPayable','OpenItems','StockPending','StockFailed','JobWorkAccrual','UnbilledJobWork','CustomerMetalPayable','CustomerMetalMapping')");
        }
    }
}
