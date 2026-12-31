using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MappingSetTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "mapping_set_templates",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    accounting_standard = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    chart_template_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    loaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mapping_set_templates", x => x.id);
                    table.CheckConstraint("ck_mapping_set_templates_version", "version > 0");
                });

            migrationBuilder.CreateTable(
                name: "company_mapping_set_applications",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    template_version = table.Column<int>(type: "integer", nullable: false),
                    accounts_created = table.Column<int>(type: "integer", nullable: false),
                    accounts_used = table.Column<int>(type: "integer", nullable: false),
                    rules_added = table.Column<int>(type: "integer", nullable: false),
                    rules_kept = table.Column<int>(type: "integer", nullable: false),
                    summary = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_company_mapping_set_applications", x => x.id);
                    table.CheckConstraint("ck_company_mapping_set_applications_counts", "accounts_created >= 0 AND accounts_used >= 0 AND rules_added >= 0 AND rules_kept >= 0");
                    table.ForeignKey(
                        name: "fk_company_mapping_set_applications_mapping_set_template_templ",
                        column: x => x.template_id,
                        principalSchema: "acctcfg",
                        principalTable: "mapping_set_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_company_mapping_set_applications_organizations_organization",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "mapping_set_template_accounts",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    group_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    statement_classification_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    is_new = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mapping_set_template_accounts", x => x.id);
                    table.ForeignKey(
                        name: "fk_mapping_set_template_accounts_mapping_set_templates_templat",
                        column: x => x.template_id,
                        principalSchema: "acctcfg",
                        principalTable: "mapping_set_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "mapping_set_template_rules",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    event_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    component = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    side = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    account_source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    account_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    account_role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mapping_set_template_rules", x => x.id);
                    table.CheckConstraint("ck_mapping_set_template_rules_side", "side IN ('Dr','Cr')");
                    table.CheckConstraint("ck_mapping_set_template_rules_source", "(account_source = 'Fixed') = (account_code IS NOT NULL) AND (account_source = 'Role') = (account_role IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_mapping_set_template_rules_mapping_set_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "acctcfg",
                        principalTable: "mapping_set_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_company_mapping_set_applications_org",
                schema: "acctcfg",
                table: "company_mapping_set_applications",
                columns: new[] { "organization_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_company_mapping_set_applications_template_id",
                schema: "acctcfg",
                table: "company_mapping_set_applications",
                column: "template_id");

            migrationBuilder.CreateIndex(
                name: "ux_mapping_set_template_accounts_code",
                schema: "acctcfg",
                table: "mapping_set_template_accounts",
                columns: new[] { "template_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_mapping_set_template_rules_slot",
                schema: "acctcfg",
                table: "mapping_set_template_rules",
                columns: new[] { "template_id", "event_code", "component", "side" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_mapping_set_templates_code_version",
                schema: "acctcfg",
                table: "mapping_set_templates",
                columns: new[] { "code", "version" },
                unique: true);

            // Applications are an append-only history (Phase4_Database_Design.md §24): no update, no delete.
            migrationBuilder.Sql("""
                CREATE FUNCTION acctcfg.guard_mapping_set_application() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'mapping_set.application_immutable: mapping-set application % cannot be changed or removed', OLD.id
                        USING ERRCODE = 'P0001';
                END;
                $$;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER company_mapping_set_applications_guard BEFORE UPDATE OR DELETE ON acctcfg.company_mapping_set_applications
                    FOR EACH ROW EXECUTE FUNCTION acctcfg.guard_mapping_set_application();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS company_mapping_set_applications_guard ON acctcfg.company_mapping_set_applications;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS acctcfg.guard_mapping_set_application();");

            migrationBuilder.DropTable(
                name: "company_mapping_set_applications",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "mapping_set_template_accounts",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "mapping_set_template_rules",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "mapping_set_templates",
                schema: "acctcfg");
        }
    }
}
