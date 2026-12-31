using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OpenItemDocumentRef : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_open_items_document_ref",
                schema: "engine",
                table: "open_items",
                columns: new[] { "organization_id", "party_id", "ledger_account_id", "document_ref" },
                filter: "status IN ('Open', 'PartlyAllocated')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_open_items_document_ref",
                schema: "engine",
                table: "open_items");
        }
    }
}
