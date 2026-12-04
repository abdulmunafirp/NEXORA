using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Configuration.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "config");

            migrationBuilder.CreateTable(
                name: "organization_states",
                schema: "config",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organization_states", x => x.organization_id);
                });

            migrationBuilder.CreateTable(
                name: "processed_integration_events",
                schema: "config",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consumer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_integration_events", x => new { x.event_id, x.consumer });
                });

            migrationBuilder.CreateTable(
                name: "setting_catalog_registrations",
                schema: "config",
                columns: table => new
                {
                    service_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    catalog_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    definition_count = table.Column<int>(type: "integer", nullable: false),
                    registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_setting_catalog_registrations", x => x.service_name);
                });

            migrationBuilder.CreateTable(
                name: "setting_definitions",
                schema: "config",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    module = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    owner_service = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    data_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    validation = table.Column<string>(type: "jsonb", nullable: true),
                    default_value = table.Column<string>(type: "jsonb", nullable: false),
                    allow_global = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    allow_organization = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_setting_definitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "setting_values",
                schema: "config",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: true),
                    value = table.Column<string>(type: "jsonb", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_setting_values", x => x.id);
                    table.CheckConstraint("ck_setting_values_scope", "(scope = 'Global' AND organization_id IS NULL) OR (scope = 'Organization' AND organization_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_setting_values_setting_definitions_definition_id",
                        column: x => x.definition_id,
                        principalSchema: "config",
                        principalTable: "setting_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_setting_definitions_key",
                schema: "config",
                table: "setting_definitions",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_setting_values_definition_id_scope_organization_id",
                schema: "config",
                table: "setting_values",
                columns: new[] { "definition_id", "scope", "organization_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_setting_values_organization_id",
                schema: "config",
                table: "setting_values",
                column: "organization_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "organization_states",
                schema: "config");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "config");

            migrationBuilder.DropTable(
                name: "setting_catalog_registrations",
                schema: "config");

            migrationBuilder.DropTable(
                name: "setting_values",
                schema: "config");

            migrationBuilder.DropTable(
                name: "setting_definitions",
                schema: "config");
        }
    }
}
