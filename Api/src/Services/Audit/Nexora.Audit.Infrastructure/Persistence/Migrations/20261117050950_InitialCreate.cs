using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Audit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "audit");

            migrationBuilder.CreateTable(
                name: "audit_chain_checkpoints",
                schema: "audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_sequence_number = table.Column<long>(type: "bigint", nullable: false),
                    last_record_hash = table.Column<string>(type: "char(64)", nullable: false),
                    reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_chain_checkpoints", x => x.id);
                });

            // Hand-written (AuditTrail.md §1.2): EF cannot express range partitioning. Columns and the key match the
            // EF model (AuditRecordConfiguration). Monthly partitions on occurred_at; a DEFAULT partition catches
            // records outside the created months so nothing is ever rejected for lack of a partition.
            migrationBuilder.Sql(
                """
                CREATE TABLE audit.audit_records (
                    id uuid NOT NULL,
                    occurred_at timestamp with time zone NOT NULL,
                    sequence_number bigint NOT NULL,
                    recorded_at timestamp with time zone NOT NULL DEFAULT now(),
                    source_service character varying(100) NOT NULL,
                    category character varying(30) NOT NULL,
                    action character varying(150) NOT NULL,
                    outcome character varying(30) NOT NULL,
                    user_id character varying(100) NULL,
                    organization_id uuid NULL,
                    entity_type character varying(150) NULL,
                    entity_id character varying(150) NULL,
                    summary character varying(500) NOT NULL,
                    previous_values jsonb NULL,
                    new_values jsonb NULL,
                    client_ip character varying(45) NULL,
                    user_agent character varying(512) NULL,
                    correlation_id character varying(64) NULL,
                    metadata jsonb NULL,
                    previous_hash char(64) NOT NULL,
                    record_hash char(64) NOT NULL,
                    CONSTRAINT pk_audit_records PRIMARY KEY (id, occurred_at)
                ) PARTITION BY RANGE (occurred_at);

                CREATE TABLE audit.audit_records_default PARTITION OF audit.audit_records DEFAULT;

                DO $$
                DECLARE
                    first_month timestamp := date_trunc('month', now() AT TIME ZONE 'UTC');
                    month_start timestamp;
                BEGIN
                    FOR i IN 0..2 LOOP
                        month_start := first_month + make_interval(months => i);
                        EXECUTE format(
                            'CREATE TABLE IF NOT EXISTS audit.%I PARTITION OF audit.audit_records FOR VALUES FROM (%L) TO (%L)',
                            'audit_records_y' || to_char(month_start, 'YYYY') || 'm' || to_char(month_start, 'MM'),
                            to_char(month_start, 'YYYY-MM-DD"T"HH24:MI:SS"Z"'),
                            to_char(month_start + interval '1 month', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'));
                    END LOOP;
                END $$;
                """);

            migrationBuilder.CreateTable(
                name: "processed_integration_events",
                schema: "audit",
                columns: table => new
                {
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    consumer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processed_integration_events", x => new { x.event_id, x.consumer });
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_chain_checkpoints_last_sequence_number",
                schema: "audit",
                table: "audit_chain_checkpoints",
                column: "last_sequence_number");

            migrationBuilder.CreateIndex(
                name: "ix_audit_records_correlation_id",
                schema: "audit",
                table: "audit_records",
                column: "correlation_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_records_entity_type_entity_id",
                schema: "audit",
                table: "audit_records",
                columns: new[] { "entity_type", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_records_occurred_at",
                schema: "audit",
                table: "audit_records",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_records_organization_id_occurred_at",
                schema: "audit",
                table: "audit_records",
                columns: new[] { "organization_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_records_sequence_number_occurred_at",
                schema: "audit",
                table: "audit_records",
                columns: new[] { "sequence_number", "occurred_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_audit_records_user_id_occurred_at",
                schema: "audit",
                table: "audit_records",
                columns: new[] { "user_id", "occurred_at" });

            // Append-only protection (AuditTrail.md §1.2). Row triggers on the partitioned table are cloned to every
            // partition, including partitions created later. Applies to every role, including the owner.
            // Retention removes whole partitions (DETACH + DROP), which does not fire row triggers.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION audit.reject_audit_modification() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'audit tables are append-only: % on %.% is not allowed', TG_OP, TG_TABLE_SCHEMA, TG_TABLE_NAME
                        USING ERRCODE = '42501';
                END $$;

                CREATE TRIGGER audit_records_append_only
                    BEFORE UPDATE OR DELETE ON audit.audit_records
                    FOR EACH ROW EXECUTE FUNCTION audit.reject_audit_modification();

                CREATE TRIGGER audit_records_no_truncate
                    BEFORE TRUNCATE ON audit.audit_records
                    FOR EACH STATEMENT EXECUTE FUNCTION audit.reject_audit_modification();

                CREATE TRIGGER audit_chain_checkpoints_append_only
                    BEFORE UPDATE OR DELETE ON audit.audit_chain_checkpoints
                    FOR EACH ROW EXECUTE FUNCTION audit.reject_audit_modification();

                CREATE TRIGGER audit_chain_checkpoints_no_truncate
                    BEFORE TRUNCATE ON audit.audit_chain_checkpoints
                    FOR EACH STATEMENT EXECUTE FUNCTION audit.reject_audit_modification();
                """);

            // Least privilege for the runtime login (the role is created by setup-postgres.ps1 / deploy/postgres).
            // It may read and append audit data only; no UPDATE, DELETE, TRUNCATE or DDL on the audit schema.
            // Wolverine creates its own inbox/outbox tables at startup, so the runtime role may create objects in the
            // separate 'wolverine' schema (owned by the database owner) and nowhere else.
            migrationBuilder.Sql(
                """
                REVOKE ALL ON SCHEMA audit FROM PUBLIC;
                GRANT USAGE ON SCHEMA audit TO nexora_audit_app;
                GRANT SELECT, INSERT ON audit.audit_records TO nexora_audit_app;
                GRANT SELECT ON audit.audit_chain_checkpoints TO nexora_audit_app;
                GRANT SELECT, INSERT ON audit.processed_integration_events TO nexora_audit_app;

                CREATE SCHEMA IF NOT EXISTS wolverine;
                REVOKE ALL ON SCHEMA wolverine FROM PUBLIC;
                GRANT USAGE, CREATE ON SCHEMA wolverine TO nexora_audit_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS audit.reject_audit_modification() CASCADE;");

            migrationBuilder.DropTable(
                name: "audit_chain_checkpoints",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "audit_records",
                schema: "audit");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "audit");
        }
    }
}
