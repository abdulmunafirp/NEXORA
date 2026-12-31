using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaxRegions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tax_regions",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    country_code = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: false),
                    code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    intra_state_component = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "SGST"),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_regions", x => x.id);
                    table.CheckConstraint("ck_tax_regions_code_in", "country_code <> 'IN' OR code ~ '^[0-9]{2}$'");
                    table.CheckConstraint("ck_tax_regions_component", "intra_state_component IN ('SGST','UTGST')");
                });

            migrationBuilder.CreateIndex(
                name: "ux_tax_regions_country_code",
                schema: "acctcfg",
                table: "tax_regions",
                columns: new[] { "country_code", "code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tax_regions",
                schema: "acctcfg");
        }
    }
}
