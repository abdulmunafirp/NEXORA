using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvoicePlaceOfSupply : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "place_of_supply",
                schema: "sales",
                table: "sales_invoices",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            // C12a (R22): no back-fill – posted invoices are immutable (trigger record_immutable). An invoice posted before this column
            // keeps null; the Reporting snapshot falls back to its customer's state (a walk-in invoice then has no state).
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "place_of_supply",
                schema: "sales",
                table: "sales_invoices");
        }
    }
}
