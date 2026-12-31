using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationalCustomerMetalCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_check",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            migrationBuilder.AddColumn<decimal>(
                name: "customer_metal_expected",
                schema: "reporting",
                table: "operational_reconciliation_runs",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "customer_metal_gl",
                schema: "reporting",
                table: "operational_reconciliation_runs",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "differences_customer_metal",
                schema: "reporting",
                table: "operational_reconciliation_runs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_check",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "check_code IN ('D','S','M','C','O','K','J')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "kind IN ('EventMissing','JournalMissing','AnswerMissing','StatusMismatch','JournalWithoutDocument','DuplicateJournal','StockValue','StockAccount','StockLocation','MetalPayable','OpenItems','StockPending','StockFailed','JobWorkAccrual','UnbilledJobWork','CustomerMetalPayable')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_check",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            migrationBuilder.DropColumn(
                name: "customer_metal_expected",
                schema: "reporting",
                table: "operational_reconciliation_runs");

            migrationBuilder.DropColumn(
                name: "customer_metal_gl",
                schema: "reporting",
                table: "operational_reconciliation_runs");

            migrationBuilder.DropColumn(
                name: "differences_customer_metal",
                schema: "reporting",
                table: "operational_reconciliation_runs");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_check",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "check_code IN ('D','S','M','O','K','J')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "kind IN ('EventMissing','JournalMissing','AnswerMissing','StatusMismatch','JournalWithoutDocument','DuplicateJournal','StockValue','StockAccount','StockLocation','MetalPayable','OpenItems','StockPending','StockFailed','JobWorkAccrual','UnbilledJobWork')");
        }
    }
}
