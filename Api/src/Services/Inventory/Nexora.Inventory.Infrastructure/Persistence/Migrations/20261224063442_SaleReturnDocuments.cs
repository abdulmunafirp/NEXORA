using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SaleReturnDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents",
                sql: "document_type IN ('Receipt','Tagging','Transfer','Adjustment','Melt','Count','PurchaseReturn','KarigarIssue','KarigarReturn','KarigarReceipt','MetalSettlement','Sale','SaleReturn')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents",
                sql: "document_type IN ('Receipt','Tagging','Transfer','Adjustment','Melt','Count','PurchaseReturn','KarigarIssue','KarigarReturn','KarigarReceipt','MetalSettlement','Sale')");
        }
    }
}
