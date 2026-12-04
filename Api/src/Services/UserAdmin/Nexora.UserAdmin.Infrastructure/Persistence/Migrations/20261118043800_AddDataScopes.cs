using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.UserAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDataScopes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_data_scopes",
                schema: "useradmin",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    include_descendants = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_data_scopes", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_data_scopes_organization_units_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "useradmin",
                        principalTable: "organization_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_user_data_scopes_organization_units_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "useradmin",
                        principalTable: "organization_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_user_data_scopes_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "useradmin",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_user_data_scopes_organization_id_scope_type",
                schema: "useradmin",
                table: "user_data_scopes",
                columns: new[] { "organization_id", "scope_type" });

            migrationBuilder.CreateIndex(
                name: "ix_user_data_scopes_unit_id",
                schema: "useradmin",
                table: "user_data_scopes",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_user_data_scopes_user_id_organization_id_scope_type_unit_id",
                schema: "useradmin",
                table: "user_data_scopes",
                columns: new[] { "user_id", "organization_id", "scope_type", "unit_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_data_scopes",
                schema: "useradmin");
        }
    }
}
