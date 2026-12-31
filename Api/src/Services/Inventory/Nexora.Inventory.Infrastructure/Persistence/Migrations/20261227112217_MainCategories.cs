using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MainCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "main_category_id",
                schema: "inventory",
                table: "item_categories",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "main_categories",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_main_categories", x => x.id);
                    table.ForeignKey(
                        name: "fk_main_categories_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "inventory",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_item_categories_main_category_id",
                schema: "inventory",
                table: "item_categories",
                column: "main_category_id");

            migrationBuilder.CreateIndex(
                name: "ix_main_categories_organization_id",
                schema: "inventory",
                table: "main_categories",
                column: "organization_id");

            migrationBuilder.AddForeignKey(
                name: "fk_item_categories_main_categories_main_category_id",
                schema: "inventory",
                table: "item_categories",
                column: "main_category_id",
                principalSchema: "inventory",
                principalTable: "main_categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Codes are unique per company, ignoring case.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_main_categories_code_ci ON inventory.main_categories (organization_id, lower(code));");

            // The runtime role never deletes a main category (InventoryMasters.md section 1.10).
            migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE ON inventory.main_categories TO nexora_inventory_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_item_categories_main_categories_main_category_id",
                schema: "inventory",
                table: "item_categories");

            migrationBuilder.DropTable(
                name: "main_categories",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "ix_item_categories_main_category_id",
                schema: "inventory",
                table: "item_categories");

            migrationBuilder.DropColumn(
                name: "main_category_id",
                schema: "inventory",
                table: "item_categories");
        }
    }
}
