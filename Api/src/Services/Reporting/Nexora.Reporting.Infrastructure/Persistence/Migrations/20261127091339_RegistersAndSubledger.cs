using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phase 3 C5 (Phase3_C5_Task_Plan.md §4, E-C5-1..3): journal header details on the ledger lines (and their shadow rows),
    /// the allocation history, the company's registers-ready mark (Z3 – null until its upgrade rebuild ran), run kind Upgrade and
    /// difference kind Allocation; indexes for the registers and the reversed-by lookup. No data change: existing companies are
    /// upgraded by the run worker, one per pass.
    /// </summary>
    public partial class RegistersAndSubledger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The rebuild's shadow rows carry the same line columns (UNLOGGED table created by raw SQL in LedgerProjections).
            migrationBuilder.Sql("""
                ALTER TABLE reporting.ledger_lines_shadow
                  ADD COLUMN narration varchar(1000), ADD COLUMN voucher_mode varchar(10), ADD COLUMN bank_account_id uuid,
                  ADD COLUMN counter_bank_account_id uuid, ADD COLUMN instrument_no varchar(100), ADD COLUMN instrument_date date,
                  ADD COLUMN payee varchar(200), ADD COLUMN header_party_id uuid;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "registers_ready_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "bank_account_id",
                schema: "reporting",
                table: "ledger_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "counter_bank_account_id",
                schema: "reporting",
                table: "ledger_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "header_party_id",
                schema: "reporting",
                table: "ledger_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "instrument_date",
                schema: "reporting",
                table: "ledger_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "instrument_no",
                schema: "reporting",
                table: "ledger_lines",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "narration",
                schema: "reporting",
                table: "ledger_lines",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payee",
                schema: "reporting",
                table: "ledger_lines",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "voucher_mode",
                schema: "reporting",
                table: "ledger_lines",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "allocations",
                schema: "reporting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debit_open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    allocated_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reversed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allocations", x => x.id);
                    table.CheckConstraint("ck_allocations_amount", "amount > 0");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem','Reference','Allocation')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs",
                sql: "kind IN ('InitialLoad','Manual','Upgrade')");

            migrationBuilder.CreateIndex(
                name: "ix_ledger_lines_register",
                schema: "reporting",
                table: "ledger_lines",
                columns: new[] { "organization_id", "posting_date", "journal_number" });

            migrationBuilder.CreateIndex(
                name: "ix_ledger_lines_reversal_of",
                schema: "reporting",
                table: "ledger_lines",
                columns: new[] { "organization_id", "reversal_of_journal_id" },
                filter: "reversal_of_journal_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_credit_open_item_id",
                schema: "reporting",
                table: "allocations",
                column: "credit_open_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_debit_open_item_id",
                schema: "reporting",
                table: "allocations",
                column: "debit_open_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_organization_id_party_id",
                schema: "reporting",
                table: "allocations",
                columns: new[] { "organization_id", "party_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE reporting.ledger_lines_shadow
                  DROP COLUMN narration, DROP COLUMN voucher_mode, DROP COLUMN bank_account_id, DROP COLUMN counter_bank_account_id,
                  DROP COLUMN instrument_no, DROP COLUMN instrument_date, DROP COLUMN payee, DROP COLUMN header_party_id;
                """);
            migrationBuilder.DropTable(
                name: "allocations",
                schema: "reporting");

            migrationBuilder.DropCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs");

            migrationBuilder.DropIndex(
                name: "ix_ledger_lines_register",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropIndex(
                name: "ix_ledger_lines_reversal_of",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "registers_ready_at",
                schema: "reporting",
                table: "reporting_companies");

            migrationBuilder.DropColumn(
                name: "bank_account_id",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "counter_bank_account_id",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "header_party_id",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "instrument_date",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "instrument_no",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "narration",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "payee",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.DropColumn(
                name: "voucher_mode",
                schema: "reporting",
                table: "ledger_lines");

            migrationBuilder.AddCheckConstraint(
                name: "ck_reconciliation_differences_kind",
                schema: "reporting",
                table: "reconciliation_differences",
                sql: "kind IN ('Balance','EntryCount','OpenItem','Reference')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rebuild_runs_kind",
                schema: "reporting",
                table: "rebuild_runs",
                sql: "kind IN ('InitialLoad','Manual')");
        }
    }
}
