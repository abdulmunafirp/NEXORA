using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Vouchers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "bank_account_id",
                schema: "engine",
                table: "journals",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "counter_bank_account_id",
                schema: "engine",
                table: "journals",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "instrument_date",
                schema: "engine",
                table: "journals",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "instrument_no",
                schema: "engine",
                table: "journals",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "party_id",
                schema: "engine",
                table: "journals",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payee",
                schema: "engine",
                table: "journals",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "voucher_mode",
                schema: "engine",
                table: "journals",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bank_accounts",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    bank_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    branch_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    account_number = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    routing_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    currency_code = table.Column<string>(type: "char(3)", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_accounts", x => x.id);
                    table.CheckConstraint("ck_bank_accounts_kind", "kind IN ('Bank','Cash')");
                    table.ForeignKey(
                        name: "fk_bank_accounts_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_journals_bank_account_id",
                schema: "engine",
                table: "journals",
                column: "bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_journals_counter_bank_account_id",
                schema: "engine",
                table: "journals",
                column: "counter_bank_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_journals_organization_id_journal_type_journal_date",
                schema: "engine",
                table: "journals",
                columns: new[] { "organization_id", "journal_type", "journal_date" });

            migrationBuilder.CreateIndex(
                name: "ix_journals_party_id",
                schema: "engine",
                table: "journals",
                column: "party_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_contra_accounts",
                schema: "engine",
                table: "journals",
                sql: "counter_bank_account_id IS NULL OR counter_bank_account_id <> bank_account_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_contra_counter",
                schema: "engine",
                table: "journals",
                sql: "(journal_type = 'Contra') = (counter_bank_account_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_journals_voucher_bank",
                schema: "engine",
                table: "journals",
                sql: "journal_type NOT IN ('Receipt','Payment','Contra') OR bank_account_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_bank_accounts_ledger_account",
                schema: "engine",
                table: "bank_accounts",
                columns: new[] { "organization_id", "ledger_account_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_journals_bank_accounts_bank_account_id",
                schema: "engine",
                table: "journals",
                column: "bank_account_id",
                principalSchema: "engine",
                principalTable: "bank_accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_journals_bank_accounts_counter_bank_account_id",
                schema: "engine",
                table: "journals",
                column: "counter_bank_account_id",
                principalSchema: "engine",
                principalTable: "bank_accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_journals_parties_party_id",
                schema: "engine",
                table: "journals",
                column: "party_id",
                principalSchema: "engine",
                principalTable: "parties",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Phase2B_Database_Design.md §3.8: bank account names unique per company ignoring case; no deletes (deactivate).
            migrationBuilder.Sql(
                """
                CREATE UNIQUE INDEX ux_bank_accounts_name_ci ON engine.bank_accounts (organization_id, lower(name));
                CREATE TRIGGER bank_accounts_no_truncate BEFORE TRUNCATE ON engine.bank_accounts
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                GRANT SELECT, INSERT, UPDATE ON engine.bank_accounts TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS engine.ux_bank_accounts_name_ci;");
            migrationBuilder.DropForeignKey(
                name: "fk_journals_bank_accounts_bank_account_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropForeignKey(
                name: "fk_journals_bank_accounts_counter_bank_account_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropForeignKey(
                name: "fk_journals_parties_party_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropTable(
                name: "bank_accounts",
                schema: "engine");

            migrationBuilder.DropIndex(
                name: "ix_journals_bank_account_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropIndex(
                name: "ix_journals_counter_bank_account_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropIndex(
                name: "ix_journals_organization_id_journal_type_journal_date",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropIndex(
                name: "ix_journals_party_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_contra_accounts",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_contra_counter",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_journals_voucher_bank",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "bank_account_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "counter_bank_account_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "instrument_date",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "instrument_no",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "party_id",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "payee",
                schema: "engine",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "voucher_mode",
                schema: "engine",
                table: "journals");
        }
    }
}
