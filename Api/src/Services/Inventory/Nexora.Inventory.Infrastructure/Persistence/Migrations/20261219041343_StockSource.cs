using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StockSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "source_document_id",
                schema: "inventory",
                table: "stock_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_document_number",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_module",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_line_id",
                schema: "inventory",
                table: "stock_document_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_stock_documents_source",
                schema: "inventory",
                table: "stock_documents",
                columns: new[] { "source_module", "source_document_id" },
                unique: true,
                filter: "source_document_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_lines_source_line_id",
                schema: "inventory",
                table: "stock_document_lines",
                column: "source_line_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_stock_documents_source",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropIndex(
                name: "ix_stock_document_lines_source_line_id",
                schema: "inventory",
                table: "stock_document_lines");

            migrationBuilder.DropColumn(
                name: "source_document_id",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "source_document_number",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "source_module",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "source_line_id",
                schema: "inventory",
                table: "stock_document_lines");
        }
    }
}
