using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationalOldGoldMapping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "kind IN ('EventMissing','JournalMissing','AnswerMissing','StatusMismatch','JournalWithoutDocument','DuplicateJournal','StockValue','StockAccount','StockLocation','MetalPayable','OpenItems','StockPending','StockFailed','JobWorkAccrual','UnbilledJobWork','CustomerMetalPayable','CustomerMetalMapping')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences");

            migrationBuilder.AddCheckConstraint(
                name: "ck_operational_reconciliation_differences_kind",
                schema: "reporting",
                table: "operational_reconciliation_differences",
                sql: "kind IN ('EventMissing','JournalMissing','AnswerMissing','StatusMismatch','JournalWithoutDocument','DuplicateJournal','StockValue','StockAccount','StockLocation','MetalPayable','OpenItems','StockPending','StockFailed','JobWorkAccrual','UnbilledJobWork','CustomerMetalPayable')");
        }
    }
}
