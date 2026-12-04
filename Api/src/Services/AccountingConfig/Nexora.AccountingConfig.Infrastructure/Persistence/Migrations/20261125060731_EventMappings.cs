using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EventMappings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "accounting_event_definitions",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    source_module = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    components = table.Column<string>(type: "jsonb", nullable: false),
                    dimensions = table.Column<string>(type: "jsonb", nullable: false),
                    account_roles = table.Column<string>(type: "jsonb", nullable: false),
                    posting_policy = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    loaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounting_event_definitions", x => x.id);
                    table.CheckConstraint("ck_accounting_event_definitions_policy", "posting_policy IN ('AutoPost','DraftForReview')");
                });

            migrationBuilder.CreateTable(
                name: "accounting_event_mappings",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    component = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    side = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    account_source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    party_category = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    payment_method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    specificity = table.Column<short>(type: "smallint", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounting_event_mappings", x => x.id);
                    table.CheckConstraint("ck_accounting_event_mappings_side", "side IN ('Dr','Cr')");
                    table.CheckConstraint("ck_accounting_event_mappings_source", "(account_source = 'Fixed') = (ledger_account_id IS NOT NULL) AND (account_source = 'Role') = (account_role IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_accounting_event_mappings_ledger_accounts_ledger_account_id",
                        column: x => x.ledger_account_id,
                        principalSchema: "acctcfg",
                        principalTable: "ledger_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_accounting_event_mappings_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ux_accounting_event_definitions_active_code",
                schema: "acctcfg",
                table: "accounting_event_definitions",
                column: "code",
                unique: true,
                filter: "active");

            migrationBuilder.CreateIndex(
                name: "ux_accounting_event_definitions_code_version",
                schema: "acctcfg",
                table: "accounting_event_definitions",
                columns: new[] { "code", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accounting_event_mappings_ledger_account_id",
                schema: "acctcfg",
                table: "accounting_event_mappings",
                column: "ledger_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_accounting_event_mappings_organization_id_event_code",
                schema: "acctcfg",
                table: "accounting_event_mappings",
                columns: new[] { "organization_id", "event_code" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "accounting_event_definitions",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "accounting_event_mappings",
                schema: "acctcfg");
        }
    }
}
