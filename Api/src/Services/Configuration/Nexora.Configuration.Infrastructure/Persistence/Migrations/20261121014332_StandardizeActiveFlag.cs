using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Configuration.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StandardizeActiveFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "is_active",
                schema: "config",
                table: "setting_definitions",
                newName: "active");

            migrationBuilder.RenameColumn(
                name: "is_active",
                schema: "config",
                table: "organization_states",
                newName: "active");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "active",
                schema: "config",
                table: "setting_definitions",
                newName: "is_active");

            migrationBuilder.RenameColumn(
                name: "active",
                schema: "config",
                table: "organization_states",
                newName: "is_active");
        }
    }
}
