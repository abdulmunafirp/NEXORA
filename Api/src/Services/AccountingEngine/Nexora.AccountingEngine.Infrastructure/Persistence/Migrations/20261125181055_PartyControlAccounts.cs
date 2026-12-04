using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartyControlAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "party_control_accounts",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    control_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_control_accounts", x => x.id);
                    table.CheckConstraint("ck_party_control_accounts_kind", "control_kind IN ('Receivable','Payable')");
                    table.ForeignKey(
                        name: "fk_party_control_accounts_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "engine",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_party_control_accounts_ledger_account_id",
                schema: "engine",
                table: "party_control_accounts",
                column: "ledger_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_party_control_accounts_party_id_control_kind_ledger_account",
                schema: "engine",
                table: "party_control_accounts",
                columns: new[] { "party_id", "control_kind", "ledger_account_id" },
                unique: true);

            // Existing parties keep their single account as the default and the first entry of the list (next_step.md
            // 2026-11-25: several receivable / payable accounts per party). Rows are replaced on party edits (DELETE granted).
            migrationBuilder.Sql(
                """
                INSERT INTO engine.party_control_accounts (id, party_id, control_kind, ledger_account_id, sort_order)
                SELECT gen_random_uuid(), p.id, 'Receivable', p.receivable_account_id, 0 FROM engine.parties p WHERE p.receivable_account_id IS NOT NULL
                UNION ALL
                SELECT gen_random_uuid(), p.id, 'Payable', p.payable_account_id, 0 FROM engine.parties p WHERE p.payable_account_id IS NOT NULL;

                GRANT SELECT, INSERT, UPDATE, DELETE ON engine.party_control_accounts TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "party_control_accounts",
                schema: "engine");
        }
    }
}
