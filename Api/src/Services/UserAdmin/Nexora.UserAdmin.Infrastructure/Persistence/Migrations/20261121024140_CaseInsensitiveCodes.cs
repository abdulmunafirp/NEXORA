using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.UserAdmin.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Code fields keep the letter case as typed (next_step.md 2026-11-21, NS2-1): the exact-match unique indexes on
    /// <c>code</c> of roles, organisation units, unit types and menu items become unique expression indexes on
    /// <c>lower(code)</c>, so "ABC" and "abc" are duplicates. Existing codes are kept unchanged.
    /// </summary>
    public partial class CaseInsensitiveCodes : Migration
    {
        private const string Schema = "useradmin";

        private static readonly string[] Tables = ["roles", "organization_units", "organization_unit_types", "menu_items"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.DropIndex(name: $"ix_{table}_code", schema: Schema, table: table);
                migrationBuilder.Sql($"CREATE UNIQUE INDEX ux_{table}_code_ci ON {Schema}.{table} (lower(code));");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.Sql($"DROP INDEX IF EXISTS {Schema}.ux_{table}_code_ci;");
                migrationBuilder.CreateIndex(name: $"ix_{table}_code", schema: Schema, table: table, column: "code", unique: true);
            }
        }
    }
}
