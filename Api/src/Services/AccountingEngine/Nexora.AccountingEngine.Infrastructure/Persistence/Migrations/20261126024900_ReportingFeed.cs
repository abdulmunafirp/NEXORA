using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReportingFeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "change_version",
                schema: "engine",
                table: "open_items",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddCheckConstraint(
                name: "ck_open_items_change_version",
                schema: "engine",
                table: "open_items",
                sql: "change_version >= 1");

            // Phase3_Database_Design.md §3.1: change_version joins open_amount / status as the only changeable columns, and it
            // may only grow (it orders OpenItemChangedV1 for the Reporting service). Deletes stay refused.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION engine.guard_open_items() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['open_amount','status','change_version','xmin'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'open items cannot be deleted'; END IF;
                  IF (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'open item % may change only its open amount and status', OLD.id;
                  END IF;
                  IF NEW.change_version <= OLD.change_version THEN
                    RAISE EXCEPTION 'open item % change_version must increase', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION engine.guard_open_items() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['open_amount','status','xmin'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'open items cannot be deleted'; END IF;
                  IF (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
                    RAISE EXCEPTION 'open item % may change only its open amount and status', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_open_items_change_version",
                schema: "engine",
                table: "open_items");

            migrationBuilder.DropColumn(
                name: "change_version",
                schema: "engine",
                table: "open_items");
        }
    }
}
