using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Nexora.UserAdmin.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Reusable addresses (next_step.md 2026-11-21, NS2-2/NS2-4): <c>address_types</c> (standard types seeded),
    /// <c>addresses</c> and the link table <c>organization_unit_addresses</c>. Every non-blank free-text
    /// <c>organization_units.address</c> becomes a REGISTERED address (first 200 characters in line 1, the rest in
    /// line 2) before the old column is dropped; a text longer than 400 characters stops the migration instead of
    /// being cut off.
    /// </summary>
    public partial class AddReusableAddresses : Migration
    {
        private const string MoveFreeTextAddresses = """
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM useradmin.organization_units WHERE length(btrim(address)) > 400) THEN
                    RAISE EXCEPTION 'An organisation address is longer than 400 characters; shorten it before migrating.';
                END IF;
            END $$;
            CREATE TEMP TABLE address_moves ON COMMIT DROP AS
                SELECT gen_random_uuid() AS address_id, u.id AS unit_id, btrim(u.address) AS text,
                       coalesce(u.modified_at, u.created_at) AS stamped_at, coalesce(u.modified_by, u.created_by) AS stamped_by
                FROM useradmin.organization_units u
                WHERE u.address IS NOT NULL AND btrim(u.address) <> '';
            INSERT INTO useradmin.addresses (id, line1, line2, created_at, created_by)
                SELECT address_id, left(text, 200), nullif(btrim(substr(text, 201)), ''), stamped_at, stamped_by FROM address_moves;
            INSERT INTO useradmin.organization_unit_addresses (id, organization_unit_id, address_type_code, address_id)
                SELECT gen_random_uuid(), unit_id, 'REGISTERED', address_id FROM address_moves;
            """;

        private const string RestoreFreeTextAddresses = """
            UPDATE useradmin.organization_units u
            SET address = left(concat_ws(', ', a.line1, a.line2, a.city, a.region, a.postal_code, a.country_code), 500)
            FROM useradmin.organization_unit_addresses l
            JOIN useradmin.addresses a ON a.id = l.address_id
            WHERE l.organization_unit_id = u.id AND l.address_type_code = 'REGISTERED';
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "address_types",
                schema: "useradmin",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    applies_to = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_address_types", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "addresses",
                schema: "useradmin",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    region = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    country_code = table.Column<string>(type: "char(2)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_addresses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "organization_unit_addresses",
                schema: "useradmin",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    address_type_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    address_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organization_unit_addresses", x => x.id);
                    table.ForeignKey(
                        name: "fk_organization_unit_addresses_address_address_id",
                        column: x => x.address_id,
                        principalSchema: "useradmin",
                        principalTable: "addresses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_organization_unit_addresses_address_types_address_type_code",
                        column: x => x.address_type_code,
                        principalSchema: "useradmin",
                        principalTable: "address_types",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_organization_unit_addresses_organization_units_organization",
                        column: x => x.organization_unit_id,
                        principalSchema: "useradmin",
                        principalTable: "organization_units",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "useradmin",
                table: "address_types",
                columns: new[] { "code", "active", "applies_to", "name", "sort_order" },
                values: new object[,]
                {
                    { "BILLING", true, "Organization,Party,Customer", "Billing", 20 },
                    { "CORRESPONDENCE", true, "Organization,Party,Customer", "Correspondence", 40 },
                    { "REGISTERED", true, "Organization,Party,Customer", "Registered", 10 },
                    { "SHIPPING", true, "Organization,Party,Customer", "Shipping", 30 }
                });

            migrationBuilder.CreateIndex(
                name: "ix_organization_unit_addresses_address_id",
                schema: "useradmin",
                table: "organization_unit_addresses",
                column: "address_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_organization_unit_addresses_address_type_code",
                schema: "useradmin",
                table: "organization_unit_addresses",
                column: "address_type_code");

            migrationBuilder.CreateIndex(
                name: "ix_organization_unit_addresses_organization_unit_id_address_ty",
                schema: "useradmin",
                table: "organization_unit_addresses",
                columns: new[] { "organization_unit_id", "address_type_code" },
                unique: true);

            migrationBuilder.Sql(MoveFreeTextAddresses);

            migrationBuilder.DropColumn(
                name: "address",
                schema: "useradmin",
                table: "organization_units");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "address",
                schema: "useradmin",
                table: "organization_units",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.Sql(RestoreFreeTextAddresses);

            migrationBuilder.DropTable(
                name: "organization_unit_addresses",
                schema: "useradmin");

            migrationBuilder.DropTable(
                name: "addresses",
                schema: "useradmin");

            migrationBuilder.DropTable(
                name: "address_types",
                schema: "useradmin");
        }
    }
}
