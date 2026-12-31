using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerMetalIssueDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_movements_type",
                schema: "inventory",
                table: "stock_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_movements_type",
                schema: "inventory",
                table: "stock_movements",
                sql: "movement_type IN ('Receipt','TagIssue','TagReceipt','TransferOut','TransferIn','Move','AdjustmentIn','AdjustmentOut','MeltIssue','MeltReceipt','PurchaseReceipt','PurchaseReturn','SaleIssue','SaleReturn','JobWorkIssue','JobWorkReceipt','SettlementIssue','JobWorkReturn','JobWorkConsume','OldGoldReceipt','CustomerMetalIssue')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents",
                sql: "document_type IN ('Receipt','Tagging','Transfer','Adjustment','Melt','Count','PurchaseReturn','KarigarIssue','KarigarReturn','KarigarReceipt','MetalSettlement','Sale','SaleReturn','OldGoldReceipt','CustomerMetalIssue')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_movements_type",
                schema: "inventory",
                table: "stock_movements");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_movements_type",
                schema: "inventory",
                table: "stock_movements",
                sql: "movement_type IN ('Receipt','TagIssue','TagReceipt','TransferOut','TransferIn','Move','AdjustmentIn','AdjustmentOut','MeltIssue','MeltReceipt','PurchaseReceipt','PurchaseReturn','SaleIssue','SaleReturn','JobWorkIssue','JobWorkReceipt','SettlementIssue','JobWorkReturn','JobWorkConsume','OldGoldReceipt')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_type",
                schema: "inventory",
                table: "stock_documents",
                sql: "document_type IN ('Receipt','Tagging','Transfer','Adjustment','Melt','Count','PurchaseReturn','KarigarIssue','KarigarReturn','KarigarReceipt','MetalSettlement','Sale','SaleReturn','OldGoldReceipt')");
        }
    }
}
