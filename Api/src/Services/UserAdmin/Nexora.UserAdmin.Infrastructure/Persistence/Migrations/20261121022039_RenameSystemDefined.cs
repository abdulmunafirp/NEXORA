using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.UserAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RenameSystemDefined : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "is_system_bootstrap",
                schema: "useradmin",
                table: "users",
                newName: "system_defined");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "system_defined",
                schema: "useradmin",
                table: "users",
                newName: "is_system_bootstrap");
        }
    }
}
