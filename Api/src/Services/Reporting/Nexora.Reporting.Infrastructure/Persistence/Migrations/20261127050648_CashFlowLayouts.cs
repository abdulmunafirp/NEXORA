using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// C4 (Phase3_C4_Task_Plan.md §4, Y1): the optional <c>contra</c> selector of layout lines and the cash-flow section values.
    /// No data change – the standard CF layouts are seeded after G2-C4.
    /// </summary>
    public partial class CashFlowLayouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "contra_filter",
                schema: "reporting",
                table: "statement_layout_lines",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_statement_layout_lines_cash_flow_section",
                schema: "reporting",
                table: "statement_layout_lines",
                sql: "cash_flow_section IS NULL OR cash_flow_section IN ('Operating','Investing','Financing')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_statement_layout_lines_cash_flow_section",
                schema: "reporting",
                table: "statement_layout_lines");

            migrationBuilder.DropColumn(
                name: "contra_filter",
                schema: "reporting",
                table: "statement_layout_lines");
        }
    }
}
