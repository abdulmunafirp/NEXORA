using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class YearClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_years_status",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "close_requested_at",
                schema: "acctcfg",
                table: "financial_years",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "close_requested_by",
                schema: "acctcfg",
                table: "financial_years",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "closed_at",
                schema: "acctcfg",
                table: "financial_years",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "closed_by",
                schema: "acctcfg",
                table: "financial_years",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "closing_journal_id",
                schema: "acctcfg",
                table: "financial_years",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "closing_journal_number",
                schema: "acctcfg",
                table: "financial_years",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pending_request_id",
                schema: "acctcfg",
                table: "financial_years",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pending_request_kind",
                schema: "acctcfg",
                table: "financial_years",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reopen_reason",
                schema: "acctcfg",
                table: "financial_years",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_years_closed",
                schema: "acctcfg",
                table: "financial_years",
                sql: "(status = 'Closed') = (closed_at IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_years_pending",
                schema: "acctcfg",
                table: "financial_years",
                sql: "(status = 'Closing') = (pending_request_id IS NOT NULL) AND (pending_request_id IS NULL) = (pending_request_kind IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_years_status",
                schema: "acctcfg",
                table: "financial_years",
                sql: "status IN ('Open','Closing','Closed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_years_closed",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_years_pending",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropCheckConstraint(
                name: "ck_financial_years_status",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "close_requested_at",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "close_requested_by",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "closed_at",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "closed_by",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "closing_journal_id",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "closing_journal_number",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "pending_request_id",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "pending_request_kind",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.DropColumn(
                name: "reopen_reason",
                schema: "acctcfg",
                table: "financial_years");

            migrationBuilder.AddCheckConstraint(
                name: "ck_financial_years_status",
                schema: "acctcfg",
                table: "financial_years",
                sql: "status IN ('Open','Closed')");
        }
    }
}
