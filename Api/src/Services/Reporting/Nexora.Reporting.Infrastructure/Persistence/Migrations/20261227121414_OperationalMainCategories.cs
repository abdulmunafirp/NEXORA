using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationalMainCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                schema: "reporting",
                table: "sales_order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "main_category_code",
                schema: "reporting",
                table: "inventory_categories",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "main_category_id",
                schema: "reporting",
                table: "inventory_categories",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "main_category_name",
                schema: "reporting",
                table: "inventory_categories",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "main_category_sort_order",
                schema: "reporting",
                table: "inventory_categories",
                type: "integer",
                nullable: true);

            // Companies already loaded read their item categories (main category) and orders (category of a line) again, once.
            migrationBuilder.Sql("""
                UPDATE reporting.reporting_companies
                SET operational_resync_requested = (
                        SELECT string_agg(DISTINCT k, ',') FROM unnest(string_to_array(COALESCE(operational_resync_requested, ''), ',') || ARRAY['InventoryReference', 'SalesOrders']) AS k
                        WHERE k <> ''),
                    operational_resync_requested_at = now()
                WHERE operational_status IN ('Live', 'Rebuilding');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "category_id",
                schema: "reporting",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "main_category_code",
                schema: "reporting",
                table: "inventory_categories");

            migrationBuilder.DropColumn(
                name: "main_category_id",
                schema: "reporting",
                table: "inventory_categories");

            migrationBuilder.DropColumn(
                name: "main_category_name",
                schema: "reporting",
                table: "inventory_categories");

            migrationBuilder.DropColumn(
                name: "main_category_sort_order",
                schema: "reporting",
                table: "inventory_categories");
        }
    }
}
