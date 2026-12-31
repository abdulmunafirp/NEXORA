using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Purchasing.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SalesOrderLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "customer_name",
                schema: "purchasing",
                table: "job_orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "sales_order_id",
                schema: "purchasing",
                table: "job_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sales_order_number",
                schema: "purchasing",
                table: "job_orders",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "sales_order_line_id",
                schema: "purchasing",
                table: "job_order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_job_orders_sales_order",
                schema: "purchasing",
                table: "job_orders",
                columns: new[] { "organization_id", "sales_order_id" },
                unique: true,
                filter: "sales_order_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_job_orders_sales_order",
                schema: "purchasing",
                table: "job_orders");

            migrationBuilder.DropColumn(
                name: "customer_name",
                schema: "purchasing",
                table: "job_orders");

            migrationBuilder.DropColumn(
                name: "sales_order_id",
                schema: "purchasing",
                table: "job_orders");

            migrationBuilder.DropColumn(
                name: "sales_order_number",
                schema: "purchasing",
                table: "job_orders");

            migrationBuilder.DropColumn(
                name: "sales_order_line_id",
                schema: "purchasing",
                table: "job_order_lines");
        }
    }
}
