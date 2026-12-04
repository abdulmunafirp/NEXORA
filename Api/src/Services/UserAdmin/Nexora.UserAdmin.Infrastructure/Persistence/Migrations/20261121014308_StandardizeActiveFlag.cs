using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.UserAdmin.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Standardises the activation field (next_step.md 2026-11-21): the text <c>status</c> (Active / Inactive) of users,
    /// roles, organisation units and unit types becomes a boolean <c>active</c> (data converted, not reset), and
    /// <c>is_active</c> of permissions, menu items and currencies is renamed to <c>active</c>.
    /// </summary>
    public partial class StandardizeActiveFlag : Migration
    {
        private const string Schema = "useradmin";

        private static readonly string[] StatusTables = ["users", "roles", "organization_units", "organization_unit_types"];

        private static readonly string[] FlagTables = ["permissions", "menu_items", "currencies"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in StatusTables)
            {
                migrationBuilder.AddColumn<bool>(name: "active", schema: Schema, table: table, type: "boolean", nullable: false, defaultValue: true);
                migrationBuilder.Sql($"UPDATE {Schema}.{table} SET active = (status = 'Active');");
                migrationBuilder.DropColumn(name: "status", schema: Schema, table: table);
            }

            foreach (var table in FlagTables)
            {
                migrationBuilder.RenameColumn(name: "is_active", schema: Schema, table: table, newName: "active");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in StatusTables)
            {
                migrationBuilder.AddColumn<string>(name: "status", schema: Schema, table: table, type: "character varying(30)", maxLength: 30, nullable: false, defaultValue: "Active");
                migrationBuilder.Sql($"UPDATE {Schema}.{table} SET status = CASE WHEN active THEN 'Active' ELSE 'Inactive' END;");
                migrationBuilder.DropColumn(name: "active", schema: Schema, table: table);
            }

            foreach (var table in FlagTables)
            {
                migrationBuilder.RenameColumn(name: "active", schema: Schema, table: table, newName: "is_active");
            }
        }
    }
}
