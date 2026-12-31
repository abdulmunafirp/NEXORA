using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Sales.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceOldGold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.AddColumn<decimal>(
                name: "old_gold_carried",
                schema: "sales",
                table: "sales_invoice_tenders",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "old_gold_fine",
                schema: "sales",
                table: "sales_invoice_tenders",
                type: "numeric(12,3)",
                precision: 12,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "old_gold_metal_code",
                schema: "sales",
                table: "sales_invoice_tenders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "old_gold_metal_id",
                schema: "sales",
                table: "sales_invoice_tenders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "old_gold_covered_net",
                schema: "sales",
                table: "sales_invoice_lines",
                type: "numeric(12,3)",
                precision: 12,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "(mode IN ('Advance','Credit','OldGold')) = (bank_account_id IS NULL) AND (bank_account_id IS NULL OR (bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Advance','Credit','OldGold')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_old_gold",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "(mode = 'OldGold') = (old_gold_metal_id IS NOT NULL AND old_gold_fine IS NOT NULL) AND (old_gold_fine IS NULL OR old_gold_fine > 0) AND (old_gold_carried IS NULL OR (mode = 'OldGold' AND old_gold_carried >= 0))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_lines_old_gold",
                schema: "sales",
                table: "sales_invoice_lines",
                sql: "old_gold_covered_net >= 0 AND old_gold_covered_net <= net_weight");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_tenders_old_gold",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_invoice_lines_old_gold",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.DropColumn(
                name: "old_gold_carried",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropColumn(
                name: "old_gold_fine",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropColumn(
                name: "old_gold_metal_code",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropColumn(
                name: "old_gold_metal_id",
                schema: "sales",
                table: "sales_invoice_tenders");

            migrationBuilder.DropColumn(
                name: "old_gold_covered_net",
                schema: "sales",
                table: "sales_invoice_lines");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_account",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "(mode IN ('Advance','Credit')) = (bank_account_id IS NULL) AND (bank_account_id IS NULL OR (bank_account_kind IS NOT NULL AND ((mode = 'Cash') = (bank_account_kind = 'Cash'))))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_invoice_tenders_mode",
                schema: "sales",
                table: "sales_invoice_tenders",
                sql: "mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Advance','Credit')");
        }
    }
}
