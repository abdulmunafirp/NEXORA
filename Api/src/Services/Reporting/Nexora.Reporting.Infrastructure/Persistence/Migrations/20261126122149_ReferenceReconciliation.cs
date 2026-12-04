using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// X13 Plan 1: reconciliation differences may be of kind <c>Reference</c> (chart, calendar or party rows that differ from the
    /// owning service). Additive: the old code never writes the new kind. Down removes such rows before narrowing the check.
    /// </summary>
    public partial class ReferenceReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem','Reference')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM reporting.reconciliation_differences WHERE kind = 'Reference';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem')");
        }
    }
}
