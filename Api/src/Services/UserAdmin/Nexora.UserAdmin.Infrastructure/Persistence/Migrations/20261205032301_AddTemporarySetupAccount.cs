using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.UserAdmin.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Temporary first-time setup account (TemporarySetupAccount.md): <c>users.temporary_setup</c> (false for every
    /// existing user) and the single-row marker table <c>setup_state</c>. Adds only; no existing data changes.
    /// </summary>
    public partial class AddTemporarySetupAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "temporary_setup",
                schema: "useradmin",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "setup_state",
                schema: "useradmin",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    setup_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    setup_account_created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_setup_state", x => x.id);
                    table.CheckConstraint("ck_setup_state_singleton", "id = 1");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "setup_state",
                schema: "useradmin");

            migrationBuilder.DropColumn(
                name: "temporary_setup",
                schema: "useradmin",
                table: "users");
        }
    }
}
