using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "reporting");

            migrationBuilder.CreateTable(
                name: "account_groups",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    path = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    depth = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_groups", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "financial_periods",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_periods", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "financial_years",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_years", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_financial_entity = table.Column<bool>(type: "boolean", nullable: false),
                    base_currency_code = table.Column<string>(type: "char(3)", nullable: true),
                    path = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organizations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "parties",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_parties", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "processed_integration_events",
                schema: "reporting",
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
                name: "reporting_companies",
                schema: "reporting",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    load_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    loaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_reconciled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reconciliation_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    fault_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    chart_sync_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    calendar_sync_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    party_sync_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reporting_companies", x => x.organization_id);
                    table.CheckConstraint("ck_reporting_companies_reconciliation_status", "reconciliation_status IN ('NotRun','Matched','Drift')");
                    table.CheckConstraint("ck_reporting_companies_status", "status IN ('NotLoaded','Loading','Live','Rebuilding','Faulted')");
                });

            migrationBuilder.CreateTable(
                name: "statement_classifications",
                schema: "reporting",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    statement = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_statement_classifications", x => x.code);
                    table.CheckConstraint("ck_statement_classifications_statement", "statement IN ('BS','PL')");
                });

            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    account_type_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    normal_balance = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    statement_classification_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    cash_flow_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    control_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    is_contra = table.Column<bool>(type: "boolean", nullable: false),
                    is_posting_allowed = table.Column<bool>(type: "boolean", nullable: false),
                    is_opening_difference = table.Column<bool>(type: "boolean", nullable: false),
                    is_retained_earnings = table.Column<bool>(type: "boolean", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.id);
                    table.CheckConstraint("ck_accounts_cash_flow_category", "cash_flow_category IN ('Operating','Investing','Financing','Cash','None')");
                    table.ForeignKey(
                        name: "fk_accounts_statement_classifications_statement_classification",
                        column: x => x.statement_classification_code,
                        principalSchema: "reporting",
                        principalTable: "statement_classifications",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                schema: "reporting",
                table: "statement_classifications",
                columns: new[] { "code", "account_type_code", "name", "sort_order", "statement" },
                values: new object[,]
                {
                    { "COST_OF_SALES", "EXPENSE", "Cost of sales", 8, "PL" },
                    { "CURRENT_ASSET", "ASSET", "Current assets", 1, "BS" },
                    { "CURRENT_LIABILITY", "LIABILITY", "Current liabilities", 3, "BS" },
                    { "EQUITY", "EQUITY", "Equity", 5, "BS" },
                    { "FINANCE_COST", "EXPENSE", "Finance costs", 10, "PL" },
                    { "NON_CURRENT_ASSET", "ASSET", "Non-current assets", 2, "BS" },
                    { "NON_CURRENT_LIABILITY", "LIABILITY", "Non-current liabilities", 4, "BS" },
                    { "OPERATING_EXPENSE", "EXPENSE", "Operating expenses", 9, "PL" },
                    { "OTHER_INCOME", "INCOME", "Other income", 7, "PL" },
                    { "REVENUE", "INCOME", "Revenue", 6, "PL" },
                    { "TAX_EXPENSE", "EXPENSE", "Income tax expense", 11, "PL" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_account_groups_organization_id",
                schema: "reporting",
                table: "account_groups",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_organization_id",
                schema: "reporting",
                table: "accounts",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_organization_id_statement_classification_code",
                schema: "reporting",
                table: "accounts",
                columns: new[] { "organization_id", "statement_classification_code" });

            migrationBuilder.CreateIndex(
                name: "ix_accounts_statement_classification_code",
                schema: "reporting",
                table: "accounts",
                column: "statement_classification_code");

            migrationBuilder.CreateIndex(
                name: "ix_financial_periods_organization_id_end_date",
                schema: "reporting",
                table: "financial_periods",
                columns: new[] { "organization_id", "end_date" });

            migrationBuilder.CreateIndex(
                name: "ix_financial_periods_year_id_number",
                schema: "reporting",
                table: "financial_periods",
                columns: new[] { "year_id", "number" });

            migrationBuilder.CreateIndex(
                name: "ix_financial_years_organization_id_start_date",
                schema: "reporting",
                table: "financial_years",
                columns: new[] { "organization_id", "start_date" });

            migrationBuilder.CreateIndex(
                name: "ix_organizations_path",
                schema: "reporting",
                table: "organizations",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_parties_organization_id",
                schema: "reporting",
                table: "parties",
                column: "organization_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_groups",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "financial_periods",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "financial_years",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "organizations",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "parties",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "reporting_companies",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "statement_classifications",
                schema: "reporting");
        }
    }
}
