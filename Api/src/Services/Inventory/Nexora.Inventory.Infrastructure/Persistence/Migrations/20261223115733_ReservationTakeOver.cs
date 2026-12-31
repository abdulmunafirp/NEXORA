using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReservationTakeOver : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_reservations_reason",
                schema: "inventory",
                table: "stock_reservations");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_reservations_reason",
                schema: "inventory",
                table: "stock_reservations",
                sql: "release_reason IS NULL OR release_reason IN ('Owner','Expired','Issued','TakenOver')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_reservations_reason",
                schema: "inventory",
                table: "stock_reservations");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_reservations_reason",
                schema: "inventory",
                table: "stock_reservations",
                sql: "release_reason IS NULL OR release_reason IN ('Owner','Expired','Issued')");
        }
    }
}
