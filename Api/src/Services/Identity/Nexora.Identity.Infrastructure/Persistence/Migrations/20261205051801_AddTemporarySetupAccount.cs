using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Identity.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Temporary first-time setup account (TemporarySetupAccount.md): <c>identity_users.temporary_setup</c>, false for
    /// every existing user. Adds only; no existing data changes.
    /// </summary>
    public partial class AddTemporarySetupAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "temporary_setup",
                schema: "identity",
                table: "identity_users",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "temporary_setup",
                schema: "identity",
                table: "identity_users");
        }
    }
}
