using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinancialCalendar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "financial_years",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_years", x => x.id);
                    table.CheckConstraint("ck_financial_years_dates", "end_date > start_date");
                    table.CheckConstraint("ck_financial_years_start_first_day", "extract(day FROM start_date) = 1");
                    table.CheckConstraint("ck_financial_years_status", "status IN ('Open','Closed')");
                    table.ForeignKey(
                        name: "fk_financial_years_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "financial_periods",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<short>(type: "smallint", nullable: false),
                    name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status_changed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_periods", x => x.id);
                    table.CheckConstraint("ck_financial_periods_dates", "end_date >= start_date");
                    table.CheckConstraint("ck_financial_periods_number", "number BETWEEN 1 AND 12");
                    table.CheckConstraint("ck_financial_periods_status", "status IN ('Future','Open','SoftClosed','Closed')");
                    table.ForeignKey(
                        name: "fk_financial_periods_financial_years_year_id",
                        column: x => x.year_id,
                        principalSchema: "acctcfg",
                        principalTable: "financial_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_financial_periods_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "financial_period_status_history",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    to_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_financial_period_status_history", x => x.id);
                    table.CheckConstraint("ck_financial_period_status_history_reopen_reason", "to_status <> 'Open' OR from_status <> 'Closed' OR reason IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_financial_period_status_history_financial_periods_period_id",
                        column: x => x.period_id,
                        principalSchema: "acctcfg",
                        principalTable: "financial_periods",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_financial_period_status_history_period_id_changed_at",
                schema: "acctcfg",
                table: "financial_period_status_history",
                columns: new[] { "period_id", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_financial_periods_organization_id_start_date_end_date",
                schema: "acctcfg",
                table: "financial_periods",
                columns: new[] { "organization_id", "start_date", "end_date" });

            migrationBuilder.CreateIndex(
                name: "ix_financial_periods_organization_id_status",
                schema: "acctcfg",
                table: "financial_periods",
                columns: new[] { "organization_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_financial_periods_year_id_number",
                schema: "acctcfg",
                table: "financial_periods",
                columns: new[] { "year_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_financial_years_organization_id_start_date",
                schema: "acctcfg",
                table: "financial_years",
                columns: new[] { "organization_id", "start_date" },
                unique: true);
            // Year codes unique per company ignoring case; years never overlap (btree_gist is a trusted extension: the database owner may create it).
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_financial_years_code_ci ON acctcfg.financial_years (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql("ALTER TABLE acctcfg.financial_years ADD CONSTRAINT ex_financial_years_no_overlap EXCLUDE USING gist (organization_id WITH =, daterange(start_date, end_date, '[]') WITH &&);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE acctcfg.financial_years DROP CONSTRAINT IF EXISTS ex_financial_years_no_overlap;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS acctcfg.ux_financial_years_code_ci;");
            migrationBuilder.DropTable(
                name: "financial_period_status_history",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "financial_periods",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "financial_years",
                schema: "acctcfg");
        }
    }
}
