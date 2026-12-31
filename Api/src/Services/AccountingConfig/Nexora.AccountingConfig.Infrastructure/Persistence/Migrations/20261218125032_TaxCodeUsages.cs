using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaxCodeUsages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tax_code_usages",
                schema: "acctcfg",
                columns: table => new
                {
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hsn_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    tax_code_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_code_usages", x => x.category_id);
                    table.ForeignKey(
                        name: "fk_tax_code_usages_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tax_code_usages_org_code",
                schema: "acctcfg",
                table: "tax_code_usages",
                columns: new[] { "organization_id", "tax_code_id" },
                filter: "active");

            migrationBuilder.CreateIndex(
                name: "ix_tax_code_usages_org_hsn",
                schema: "acctcfg",
                table: "tax_code_usages",
                columns: new[] { "organization_id", "hsn_code" },
                filter: "active");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tax_code_usages",
                schema: "acctcfg");
        }
    }
}
