using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PartyProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "snapshot_version",
                schema: "engine",
                table: "parties",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "supplier_type",
                schema: "engine",
                table: "parties",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "party_master_modes",
                schema: "engine",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    switched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_master_modes", x => x.organization_id);
                    table.CheckConstraint("ck_party_master_modes_mode", "mode IN ('Engine','PartyService')");
                    table.CheckConstraint("ck_party_master_modes_switched", "(mode = 'PartyService') = (switched_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_party_master_modes_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_parties_supplier_type",
                schema: "engine",
                table: "parties",
                sql: "supplier_type IS NULL OR (party_type <> 'Customer' AND supplier_type IN ('Trade','BullionDealer','JobWorker','Service'))");

            // Phase4_Database_Design.md §4.2–§4.3: PartyService is final (no UPDATE back to Engine, no DELETE); the only exception
            // is the Development-only engine-mode hook of the runtime tests, which sets nexora.party_mode_reset = 'harness' in
            // its own transaction (the hook answers 404 outside Development with Harness:Enabled).
            migrationBuilder.Sql(
                """
                CREATE FUNCTION engine.guard_party_master_modes() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'party master modes cannot be deleted'; END IF;
                  IF OLD.mode = 'PartyService' AND NEW.mode <> 'PartyService'
                     AND coalesce(current_setting('nexora.party_mode_reset', true), '') <> 'harness' THEN
                    RAISE EXCEPTION 'company % already moved its party master to the Party service', OLD.organization_id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER party_master_modes_guard BEFORE UPDATE OR DELETE ON engine.party_master_modes
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_party_master_modes();
                CREATE TRIGGER party_master_modes_no_truncate BEFORE TRUNCATE ON engine.party_master_modes
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();

                GRANT SELECT, INSERT, UPDATE ON engine.party_master_modes TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_party_master_modes() CASCADE;");
            migrationBuilder.DropTable(
                name: "party_master_modes",
                schema: "engine");

            migrationBuilder.DropCheckConstraint(
                name: "ck_parties_supplier_type",
                schema: "engine",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "snapshot_version",
                schema: "engine",
                table: "parties");

            migrationBuilder.DropColumn(
                name: "supplier_type",
                schema: "engine",
                table: "parties");
        }
    }
}
