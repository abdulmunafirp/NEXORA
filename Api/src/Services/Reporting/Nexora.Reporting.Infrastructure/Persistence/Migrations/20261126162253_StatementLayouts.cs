using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <summary>C3: statement layouts and their lines (FinancialReports.md §1.1.7). Tables only – standard layouts are seeded after G2.</summary>
    public partial class StatementLayouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "statement_layouts",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: true),
                    statement_kind = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    standard_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    source_layout_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_statement_layouts", x => x.id);
                    table.CheckConstraint("ck_statement_layouts_kind", "statement_kind IN ('BS','PL','CF')");
                    table.CheckConstraint("ck_statement_layouts_standard", "standard_code IN ('IFRS','IND_AS')");
                    table.ForeignKey(
                        name: "fk_statement_layouts_statement_layouts_source_layout_id",
                        column: x => x.source_layout_id,
                        principalSchema: "reporting",
                        principalTable: "statement_layouts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "statement_layout_lines",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    layout_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    line_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    classification_codes = table.Column<string[]>(type: "varchar(50)[]", nullable: true),
                    account_group_ids = table.Column<Guid[]>(type: "uuid[]", nullable: true),
                    account_ids = table.Column<Guid[]>(type: "uuid[]", nullable: true),
                    exclude_account_ids = table.Column<Guid[]>(type: "uuid[]", nullable: true),
                    cash_flow_categories = table.Column<string[]>(type: "varchar(20)[]", nullable: true),
                    sign = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "AsIs"),
                    formula = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    cash_flow_section = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    non_cash = table.Column<bool>(type: "boolean", nullable: false),
                    show_when_zero = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_statement_layout_lines", x => x.id);
                    table.UniqueConstraint("ux_statement_layout_lines_layout_id_id", x => new { x.layout_id, x.id });
                    table.CheckConstraint("ck_statement_layout_lines_kind", "line_kind IN ('Heading','Accounts','Total','CurrentProfit','Check','NetProfit','CashMovement')");
                    table.CheckConstraint("ck_statement_layout_lines_not_own_parent", "parent_line_id IS NULL OR parent_line_id <> id");
                    table.CheckConstraint("ck_statement_layout_lines_sign", "sign IN ('AsIs','Reverse')");
                    table.ForeignKey(
                        name: "fk_statement_layout_lines_parent",
                        columns: x => new { x.layout_id, x.parent_line_id },
                        principalSchema: "reporting",
                        principalTable: "statement_layout_lines",
                        principalColumns: new[] { "layout_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_statement_layout_lines_statement_layouts_layout_id",
                        column: x => x.layout_id,
                        principalSchema: "reporting",
                        principalTable: "statement_layouts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_statement_layout_lines_layout_id_parent_line_id",
                schema: "reporting",
                table: "statement_layout_lines",
                columns: new[] { "layout_id", "parent_line_id" });

            migrationBuilder.CreateIndex(
                name: "ux_statement_layout_lines_layout_code",
                schema: "reporting",
                table: "statement_layout_lines",
                columns: new[] { "layout_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_statement_layouts_source_layout_id",
                schema: "reporting",
                table: "statement_layouts",
                column: "source_layout_id");

            migrationBuilder.CreateIndex(
                name: "ux_statement_layouts_company_kind",
                schema: "reporting",
                table: "statement_layouts",
                columns: new[] { "organization_id", "statement_kind" },
                unique: true,
                filter: "organization_id IS NOT NULL AND active");

            migrationBuilder.CreateIndex(
                name: "ux_statement_layouts_standard",
                schema: "reporting",
                table: "statement_layouts",
                columns: new[] { "standard_code", "statement_kind", "version" },
                unique: true,
                filter: "organization_id IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "statement_layout_lines",
                schema: "reporting");

            migrationBuilder.DropTable(
                name: "statement_layouts",
                schema: "reporting");
        }
    }
}
