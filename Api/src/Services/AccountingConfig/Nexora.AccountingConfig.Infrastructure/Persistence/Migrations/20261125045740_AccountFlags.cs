using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_opening_difference",
                schema: "acctcfg",
                table: "ledger_accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_retained_earnings",
                schema: "acctcfg",
                table: "ledger_accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ux_ledger_accounts_opening_difference",
                schema: "acctcfg",
                table: "ledger_accounts",
                column: "organization_id",
                unique: true,
                filter: "is_opening_difference");

            migrationBuilder.CreateIndex(
                name: "ux_ledger_accounts_retained_earnings",
                schema: "acctcfg",
                table: "ledger_accounts",
                column: "organization_id",
                unique: true,
                filter: "is_retained_earnings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_ledger_accounts_opening_difference",
                schema: "acctcfg",
                table: "ledger_accounts");

            migrationBuilder.DropIndex(
                name: "ux_ledger_accounts_retained_earnings",
                schema: "acctcfg",
                table: "ledger_accounts");

            migrationBuilder.DropColumn(
                name: "is_opening_difference",
                schema: "acctcfg",
                table: "ledger_accounts");

            migrationBuilder.DropColumn(
                name: "is_retained_earnings",
                schema: "acctcfg",
                table: "ledger_accounts");
        }
    }
}
