using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChartProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "accounting_standard",
                schema: "acctcfg",
                table: "coa_templates",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "IFRS");

            migrationBuilder.CreateTable(
                name: "company_chart_profiles",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    accounting_standard = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    template_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    template_version = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_company_chart_profiles", x => x.id);
                    table.CheckConstraint("ck_company_chart_profiles_source", "source IN ('Template','Manual','Declared')");
                    table.CheckConstraint("ck_company_chart_profiles_standard", "accounting_standard IN ('IFRS','IND_AS')");
                    table.CheckConstraint("ck_company_chart_profiles_template", "(source = 'Template') = (template_code IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_company_chart_profiles_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_company_chart_profiles_organization_id",
                schema: "acctcfg",
                table: "company_chart_profiles",
                column: "organization_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "company_chart_profiles",
                schema: "acctcfg");

            migrationBuilder.DropColumn(
                name: "accounting_standard",
                schema: "acctcfg",
                table: "coa_templates");
        }
    }
}
