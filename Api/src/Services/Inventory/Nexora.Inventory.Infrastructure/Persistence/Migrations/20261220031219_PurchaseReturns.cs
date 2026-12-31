using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_pieces_status",
                schema: "inventory",
                table: "stock_pieces");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_pieces_status",
                schema: "inventory",
                table: "stock_pieces",
                sql: "status IN ('InStock','Reserved','InTransit','OnApproval','WithKarigar','Sold','Melted','WrittenOff','ReturnedToSupplier')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents",
                sql: "document_type IN ('Receipt','Tagging','Transfer','Adjustment','Melt','Count','PurchaseReturn')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_pieces_status",
                schema: "inventory",
                table: "stock_pieces");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_pieces_status",
                schema: "inventory",
                table: "stock_pieces",
                sql: "status IN ('InStock','Reserved','InTransit','OnApproval','WithKarigar','Sold','Melted','WrittenOff')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents",
                sql: "document_type IN ('Receipt','Tagging','Transfer','Adjustment','Melt','Count')");
        }
    }
}
