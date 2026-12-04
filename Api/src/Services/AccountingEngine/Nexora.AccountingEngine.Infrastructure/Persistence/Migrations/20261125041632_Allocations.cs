using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Allocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "allocations",
                schema: "engine",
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
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reversed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reverse_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allocations", x => x.id);
                    table.CheckConstraint("ck_allocations_amount", "amount > 0");
                    table.CheckConstraint("ck_allocations_items", "debit_open_item_id <> credit_open_item_id");
                    table.CheckConstraint("ck_allocations_reversed", "(reversed_at IS NULL) = (reverse_reason IS NULL)");
                    table.CheckConstraint("ck_allocations_source", "source IN ('Manual','Voucher') AND (source = 'Voucher') = (journal_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_allocations_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocations_open_items_credit_open_item_id",
                        column: x => x.credit_open_item_id,
                        principalSchema: "engine",
                        principalTable: "open_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocations_open_items_debit_open_item_id",
                        column: x => x.debit_open_item_id,
                        principalSchema: "engine",
                        principalTable: "open_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocations_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "engine",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "voucher_allocations",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_voucher_allocations", x => x.id);
                    table.CheckConstraint("ck_voucher_allocations_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_voucher_allocations_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_voucher_allocations_open_items_open_item_id",
                        column: x => x.open_item_id,
                        principalSchema: "engine",
                        principalTable: "open_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_allocations_credit_open_item_id",
                schema: "engine",
                table: "allocations",
                column: "credit_open_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_debit_open_item_id",
                schema: "engine",
                table: "allocations",
                column: "debit_open_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_journal_id",
                schema: "engine",
                table: "allocations",
                column: "journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_allocations_organization_id_party_id",
                schema: "engine",
                table: "allocations",
                columns: new[] { "organization_id", "party_id" });

            migrationBuilder.CreateIndex(
                name: "ix_allocations_party_id",
                schema: "engine",
                table: "allocations",
                column: "party_id");

            migrationBuilder.CreateIndex(
                name: "ix_voucher_allocations_open_item_id",
                schema: "engine",
                table: "voucher_allocations",
                column: "open_item_id");

            migrationBuilder.CreateIndex(
                name: "ux_voucher_allocations_journal_item",
                schema: "engine",
                table: "voucher_allocations",
                columns: new[] { "journal_id", "open_item_id" },
                unique: true);
        
            // ReceivablesPayables.md §1.4: allocations are never deleted; the only change is the one-time reversal
            // (reversed_at / reversed_by / reverse_reason, with the audit columns). Proposals of drafts are replaced freely.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION engine.guard_allocations() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['reversed_at','reversed_by','reverse_reason','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'allocations cannot be deleted (reverse them instead)'; END IF;
                  IF OLD.reversed_at IS NOT NULL OR (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'allocation % may only be reversed once; other columns never change', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER allocations_guard BEFORE UPDATE OR DELETE ON engine.allocations
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_allocations();
                CREATE TRIGGER allocations_no_truncate BEFORE TRUNCATE ON engine.allocations
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER voucher_allocations_no_truncate BEFORE TRUNCATE ON engine.voucher_allocations
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();

                GRANT SELECT, INSERT, UPDATE ON engine.allocations TO nexora_engine_app;
                GRANT SELECT, INSERT, UPDATE, DELETE ON engine.voucher_allocations TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_allocations() CASCADE;");
            migrationBuilder.DropTable(
                name: "allocations",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "voucher_allocations",
                schema: "engine");
        }
    }
}
