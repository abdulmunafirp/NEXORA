using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BankReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bank_reconciliations",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    statement_date = table.Column<DateOnly>(type: "date", nullable: false),
                    statement_balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    book_balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    uncleared_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_reconciliations", x => x.id);
                    table.CheckConstraint("ck_bank_reconciliations_completed", "(status = 'Completed') = (completed_at IS NOT NULL)");
                    table.CheckConstraint("ck_bank_reconciliations_status", "status IN ('Draft','Completed')");
                    table.ForeignKey(
                        name: "fk_bank_reconciliations_bank_accounts_bank_account_id",
                        column: x => x.bank_account_id,
                        principalSchema: "engine",
                        principalTable: "bank_accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bank_reconciliations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bank_reconciliation_items",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reconciliation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    gl_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cleared_date = table.Column<DateOnly>(type: "date", nullable: true),
                    statement_date = table.Column<DateOnly>(type: "date", nullable: true),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bank_reconciliation_items", x => x.id);
                    table.CheckConstraint("ck_bank_reconciliation_items_kind", "(item_kind = 'Cleared' AND gl_entry_id IS NOT NULL AND cleared_date IS NOT NULL AND amount IS NULL) OR (item_kind = 'StatementLine' AND gl_entry_id IS NULL AND statement_date IS NOT NULL AND description IS NOT NULL AND amount IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_bank_reconciliation_items_bank_reconciliations_reconciliati",
                        column: x => x.reconciliation_id,
                        principalSchema: "engine",
                        principalTable: "bank_reconciliations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_bank_reconciliation_items_gl_entries_gl_entry_id",
                        column: x => x.gl_entry_id,
                        principalSchema: "engine",
                        principalTable: "gl_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bank_reconciliation_items_reconciliation_id",
                schema: "engine",
                table: "bank_reconciliation_items",
                column: "reconciliation_id");

            migrationBuilder.CreateIndex(
                name: "ux_bank_reconciliation_items_gl_entry",
                schema: "engine",
                table: "bank_reconciliation_items",
                column: "gl_entry_id",
                unique: true,
                filter: "gl_entry_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_bank_reconciliations_bank_account_id_statement_date",
                schema: "engine",
                table: "bank_reconciliations",
                columns: new[] { "bank_account_id", "statement_date" });

            migrationBuilder.CreateIndex(
                name: "ix_bank_reconciliations_organization_id",
                schema: "engine",
                table: "bank_reconciliations",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ux_bank_reconciliations_one_draft",
                schema: "engine",
                table: "bank_reconciliations",
                column: "bank_account_id",
                unique: true,
                filter: "status = 'Draft'");

            // Phase2B_Database_Design.md §3.9: a Completed reconciliation is read-only (only re-open back to Draft) and
            // cannot be deleted; its items cannot change. Items of a parent already gone (cascade of a Draft delete) pass.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION engine.guard_bank_reconciliations() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF OLD.status = 'Completed' AND (TG_OP = 'DELETE' OR NEW.status = 'Completed') THEN
                    RAISE EXCEPTION 'completed bank reconciliation % is read-only (re-open it first)', OLD.id;
                  END IF;
                  IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                  RETURN NEW;
                END $$;

                CREATE FUNCTION engine.guard_bank_reconciliation_items() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE parent_status text;
                BEGIN
                  SELECT status INTO parent_status FROM engine.bank_reconciliations
                   WHERE id = CASE WHEN TG_OP = 'DELETE' THEN OLD.reconciliation_id ELSE NEW.reconciliation_id END;
                  IF parent_status = 'Completed' THEN
                    RAISE EXCEPTION 'items of a completed bank reconciliation cannot change (re-open it first)';
                  END IF;
                  IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER bank_reconciliations_guard BEFORE UPDATE OR DELETE ON engine.bank_reconciliations
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_bank_reconciliations();
                CREATE TRIGGER bank_reconciliation_items_guard BEFORE INSERT OR UPDATE OR DELETE ON engine.bank_reconciliation_items
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_bank_reconciliation_items();
                CREATE TRIGGER bank_reconciliations_no_truncate BEFORE TRUNCATE ON engine.bank_reconciliations
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER bank_reconciliation_items_no_truncate BEFORE TRUNCATE ON engine.bank_reconciliation_items
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();

                GRANT SELECT, INSERT, UPDATE, DELETE ON engine.bank_reconciliations, engine.bank_reconciliation_items TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_bank_reconciliation_items() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_bank_reconciliations() CASCADE;");
            migrationBuilder.DropTable(
                name: "bank_reconciliation_items",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "bank_reconciliations",
                schema: "engine");
        }
    }
}
