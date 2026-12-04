using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StandardizeActiveFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "is_active",
                schema: "identity",
                table: "identity_users",
                newName: "active");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "active",
                schema: "identity",
                table: "identity_users",
                newName: "is_active");
        }
    }
}
