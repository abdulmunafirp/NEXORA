using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChartOfAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account_types",
                schema: "acctcfg",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normal_balance = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    statement = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_types", x => x.code);
                    table.CheckConstraint("ck_account_types_normal_balance", "normal_balance IN ('Debit','Credit')");
                    table.CheckConstraint("ck_account_types_statement", "statement IN ('BS','PL')");
                });

            migrationBuilder.CreateTable(
                name: "coa_templates",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    loaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_coa_templates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "account_groups",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    depth = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_groups", x => x.id);
                    table.CheckConstraint("ck_account_groups_depth", "depth >= 1 AND ((parent_id IS NULL) = (depth = 1))");
                    table.ForeignKey(
                        name: "fk_account_groups_account_groups_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "acctcfg",
                        principalTable: "account_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_account_groups_account_types_account_type_code",
                        column: x => x.account_type_code,
                        principalSchema: "acctcfg",
                        principalTable: "account_types",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_account_groups_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "statement_classifications",
                schema: "acctcfg",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_statement_classifications", x => x.code);
                    table.ForeignKey(
                        name: "fk_statement_classifications_account_types_account_type_code",
                        column: x => x.account_type_code,
                        principalSchema: "acctcfg",
                        principalTable: "account_types",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "coa_template_lines",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    parent_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    statement_classification_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    cash_flow_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    control_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    is_contra = table.Column<bool>(type: "boolean", nullable: false),
                    is_posting_allowed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_coa_template_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_coa_template_lines_coa_templates_template_id",
                        column: x => x.template_id,
                        principalSchema: "acctcfg",
                        principalTable: "coa_templates",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ledger_accounts",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    normal_balance = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    is_contra = table.Column<bool>(type: "boolean", nullable: false),
                    statement_classification_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    cash_flow_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    is_posting_allowed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    control_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    currency_code = table.Column<string>(type: "char(3)", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ledger_accounts", x => x.id);
                    table.CheckConstraint("ck_ledger_accounts_cash_control", "control_kind IS NULL OR control_kind NOT IN ('Cash','Bank') OR cash_flow_category = 'Cash'");
                    table.CheckConstraint("ck_ledger_accounts_cash_flow_category", "cash_flow_category IN ('Operating','Investing','Financing','Cash','None')");
                    table.CheckConstraint("ck_ledger_accounts_control_kind", "control_kind IS NULL OR control_kind IN ('Cash','Bank','Receivable','Payable')");
                    table.CheckConstraint("ck_ledger_accounts_normal_balance", "normal_balance IN ('Debit','Credit')");
                    table.ForeignKey(
                        name: "fk_ledger_accounts_account_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "acctcfg",
                        principalTable: "account_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_accounts_account_types_account_type_code",
                        column: x => x.account_type_code,
                        principalSchema: "acctcfg",
                        principalTable: "account_types",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_accounts_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ledger_accounts_statement_classifications_statement_classif",
                        column: x => x.statement_classification_code,
                        principalSchema: "acctcfg",
                        principalTable: "statement_classifications",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "acctcfg",
                table: "account_types",
                columns: new[] { "code", "name", "normal_balance", "sort_order", "statement" },
                values: new object[,]
                {
                    { "ASSET", "Asset", "Debit", 1, "BS" },
                    { "EQUITY", "Equity", "Credit", 3, "BS" },
                    { "EXPENSE", "Expense", "Debit", 5, "PL" },
                    { "INCOME", "Income", "Credit", 4, "PL" },
                    { "LIABILITY", "Liability", "Credit", 2, "BS" }
                });

            migrationBuilder.InsertData(
                schema: "acctcfg",
                table: "statement_classifications",
                columns: new[] { "code", "account_type_code", "name", "sort_order" },
                values: new object[,]
                {
                    { "COST_OF_SALES", "EXPENSE", "Cost of sales", 8 },
                    { "CURRENT_ASSET", "ASSET", "Current assets", 1 },
                    { "CURRENT_LIABILITY", "LIABILITY", "Current liabilities", 3 },
                    { "EQUITY", "EQUITY", "Equity", 5 },
                    { "FINANCE_COST", "EXPENSE", "Finance costs", 10 },
                    { "NON_CURRENT_ASSET", "ASSET", "Non-current assets", 2 },
                    { "NON_CURRENT_LIABILITY", "LIABILITY", "Non-current liabilities", 4 },
                    { "OPERATING_EXPENSE", "EXPENSE", "Operating expenses", 9 },
                    { "OTHER_INCOME", "INCOME", "Other income", 7 },
                    { "REVENUE", "INCOME", "Revenue", 6 },
                    { "TAX_EXPENSE", "EXPENSE", "Income tax expense", 11 }
                });

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_account_type_code",
                schema: "acctcfg",
                table: "account_groups",
                column: "account_type_code");

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_organization_id_parent_id",
                schema: "acctcfg",
                table: "account_groups",
                columns: new[] { "organization_id", "parent_id" });

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_parent_id",
                schema: "acctcfg",
                table: "account_groups",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_path",
                schema: "acctcfg",
                table: "account_groups",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_coa_template_lines_template_id_line_no",
                schema: "acctcfg",
                table: "coa_template_lines",
                columns: new[] { "template_id", "line_no" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_accounts_account_type_code",
                schema: "acctcfg",
                table: "ledger_accounts",
                column: "account_type_code");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_accounts_group_id",
                schema: "acctcfg",
                table: "ledger_accounts",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_accounts_organization_id_active",
                schema: "acctcfg",
                table: "ledger_accounts",
                columns: new[] { "organization_id", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_accounts_organization_id_group_id",
                schema: "acctcfg",
                table: "ledger_accounts",
                columns: new[] { "organization_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_accounts_statement_classification_code",
                schema: "acctcfg",
                table: "ledger_accounts",
                column: "statement_classification_code");

            migrationBuilder.CreateIndex(
                name: "ix_statement_classifications_account_type_code",
                schema: "acctcfg",
                table: "statement_classifications",
                column: "account_type_code");
            // Codes are stored as typed and unique per company ignoring case, across groups and accounts (Phase2A_Overview.md §4.1).
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_account_groups_code_ci ON acctcfg.account_groups (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_ledger_accounts_code_ci ON acctcfg.ledger_accounts (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_coa_templates_code_version_ci ON acctcfg.coa_templates (lower(code), version);");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_coa_template_lines_code_ci ON acctcfg.coa_template_lines (template_id, lower(code));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS acctcfg.ux_coa_template_lines_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS acctcfg.ux_coa_templates_code_version_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS acctcfg.ux_ledger_accounts_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS acctcfg.ux_account_groups_code_ci;");
            migrationBuilder.DropTable(
                name: "coa_template_lines",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "ledger_accounts",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "coa_templates",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "account_groups",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "statement_classifications",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "account_types",
                schema: "acctcfg");
        }
    }
}
