using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Document.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocumentThumbnails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "thumbnail_key",
                schema: "document",
                table: "documents",
                type: "character varying(210)",
                maxLength: 210,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "thumbnail_key",
                schema: "document",
                table: "documents");
        }
    }
}
