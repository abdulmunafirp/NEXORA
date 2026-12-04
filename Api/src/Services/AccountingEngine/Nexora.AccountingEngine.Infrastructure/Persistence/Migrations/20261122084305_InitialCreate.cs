using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "engine");

            migrationBuilder.CreateSequence(
                name: "journal_draft_number_seq",
                schema: "engine");

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_financial_entity = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    base_currency_code = table.Column<string>(type: "char(3)", nullable: true),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_event_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organizations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "processed_integration_events",
                schema: "engine",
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

            migrationBuilder.CreateTable(
                name: "journals",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    draft_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    journal_date = table.Column<DateOnly>(type: "date", nullable: false),
                    period_id = table.Column<Guid>(type: "uuid", nullable: true),
                    year_id = table.Column<Guid>(type: "uuid", nullable: true),
                    narration = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    currency_code = table.Column<string>(type: "char(3)", nullable: false),
                    exchange_rate = table.Column<decimal>(type: "numeric(19,8)", precision: 19, scale: 8, nullable: false),
                    total_debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total_credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_total_debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_total_credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    has_control_account_warning = table.Column<bool>(type: "boolean", nullable: false),
                    source_module = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    source_document_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    source_document_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    source_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    copied_from_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversal_of_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reversed_by_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approval_instance_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    submitted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by_user_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    independent_approval_required = table.Column<bool>(type: "boolean", nullable: false),
                    posted_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    posted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    rejection_comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journals", x => x.id);
                    table.CheckConstraint("ck_journals_balanced_when_posted", "status NOT IN ('Posted','Reversed') OR (total_debit = total_credit AND base_total_debit = base_total_credit AND base_total_debit > 0)");
                    table.CheckConstraint("ck_journals_number_when_posted", "(number IS NOT NULL) = (status IN ('Posted','Reversed'))");
                    table.CheckConstraint("ck_journals_rate", "exchange_rate > 0");
                    table.CheckConstraint("ck_journals_reversal_link", "(journal_type = 'Reversal') = (reversal_of_journal_id IS NOT NULL)");
                    table.CheckConstraint("ck_journals_reversed_link", "(status = 'Reversed') = (reversed_by_journal_id IS NOT NULL)");
                    table.CheckConstraint("ck_journals_status", "status IN ('Draft','Submitted','UnderApproval','Approved','Rejected','Cancelled','Posted','Reversed')");
                    table.CheckConstraint("ck_journals_totals", "total_debit >= 0 AND total_credit >= 0 AND base_total_debit >= 0 AND base_total_credit >= 0");
                    table.CheckConstraint("ck_journals_type", "journal_type IN ('General','Reversal','Opening','Closing')");
                    table.ForeignKey(
                        name: "fk_journals_journals_copied_from_journal_id",
                        column: x => x.copied_from_journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_journals_journals_reversal_of_journal_id",
                        column: x => x.reversal_of_journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_journals_journals_reversed_by_journal_id",
                        column: x => x.reversed_by_journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_journals_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "engine",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "journal_lines",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_debit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_credit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journal_lines", x => x.id);
                    table.CheckConstraint("ck_journal_lines_base_one_side", "base_debit >= 0 AND base_credit >= 0 AND ((base_debit = 0) <> (base_credit = 0))");
                    table.CheckConstraint("ck_journal_lines_line_no", "line_no >= 1");
                    table.CheckConstraint("ck_journal_lines_one_side", "debit >= 0 AND credit >= 0 AND ((debit = 0) <> (credit = 0))");
                    table.ForeignKey(
                        name: "fk_journal_lines_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "journal_status_history",
                schema: "engine",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    to_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journal_status_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_journal_status_history_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "engine",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_journal_id_line_no",
                schema: "engine",
                table: "journal_lines",
                columns: new[] { "journal_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_ledger_account_id",
                schema: "engine",
                table: "journal_lines",
                column: "ledger_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_journal_status_history_journal_id_changed_at",
                schema: "engine",
                table: "journal_status_history",
                columns: new[] { "journal_id", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_journals_copied_from_journal_id",
                schema: "engine",
                table: "journals",
                column: "copied_from_journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_journals_created_by",
                schema: "engine",
                table: "journals",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "ix_journals_organization_id_journal_date",
                schema: "engine",
                table: "journals",
                columns: new[] { "organization_id", "journal_date" });

            migrationBuilder.CreateIndex(
                name: "ix_journals_organization_id_status",
                schema: "engine",
                table: "journals",
                columns: new[] { "organization_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_journals_organization_unit_id",
                schema: "engine",
                table: "journals",
                column: "organization_unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_journals_reversal_of_journal_id",
                schema: "engine",
                table: "journals",
                column: "reversal_of_journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_journals_reversed_by_journal_id",
                schema: "engine",
                table: "journals",
                column: "reversed_by_journal_id");

            migrationBuilder.CreateIndex(
                name: "ix_journals_submission_id",
                schema: "engine",
                table: "journals",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_organizations_path",
                schema: "engine",
                table: "organizations",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });
            // Partial / unique indexes (Phase2A_Database_Design.md §4.3).
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_journals_number ON engine.journals (organization_id, number) WHERE number IS NOT NULL;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_journals_draft_number ON engine.journals (organization_id, draft_number);");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_journals_reversal_of ON engine.journals (reversal_of_journal_id) WHERE reversal_of_journal_id IS NOT NULL;");
            migrationBuilder.Sql("CREATE INDEX ix_journals_pending_by_period ON engine.journals (organization_id, period_id, status) WHERE status IN ('Submitted','UnderApproval','Approved');");

            // Immutability guards (design §4.5): they apply to every role, including the owner.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION engine.reject_modification() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                  RAISE EXCEPTION 'engine.% is append-only (% rejected)', TG_TABLE_NAME, TG_OP;
                END $$;

                CREATE FUNCTION engine.guard_journal_lines() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE s varchar(30);
                BEGIN
                  IF TG_OP = 'UPDATE' AND NEW.journal_id <> OLD.journal_id THEN
                    RAISE EXCEPTION 'journal lines cannot move between journals';
                  END IF;
                  SELECT status INTO s FROM engine.journals WHERE id = COALESCE(NEW.journal_id, OLD.journal_id);
                  IF s IS DISTINCT FROM 'Draft' THEN
                    RAISE EXCEPTION 'journal lines can change only while the journal is Draft (status %)', s;
                  END IF;
                  RETURN COALESCE(NEW, OLD);
                END $$;

                CREATE FUNCTION engine.guard_journals() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['status','reversed_by_journal_id','modified_at','modified_by'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'journals cannot be deleted'; END IF;
                  IF OLD.status IN ('Reversed','Cancelled','Rejected') THEN
                    RAISE EXCEPTION 'journal % is final (status %)', OLD.id, OLD.status;
                  END IF;
                  IF OLD.status = 'Posted' AND (NEW.status <> 'Reversed' OR NEW.reversed_by_journal_id IS NULL
                       OR (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep)) THEN
                    RAISE EXCEPTION 'posted journal % can only be marked Reversed', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER journals_guard BEFORE UPDATE OR DELETE ON engine.journals
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_journals();
                CREATE TRIGGER journals_no_truncate BEFORE TRUNCATE ON engine.journals
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER journal_lines_draft_only BEFORE INSERT OR UPDATE OR DELETE ON engine.journal_lines
                  FOR EACH ROW EXECUTE FUNCTION engine.guard_journal_lines();
                CREATE TRIGGER journal_lines_no_truncate BEFORE TRUNCATE ON engine.journal_lines
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER journal_status_history_append_only BEFORE UPDATE OR DELETE ON engine.journal_status_history
                  FOR EACH ROW EXECUTE FUNCTION engine.reject_modification();
                CREATE TRIGGER journal_status_history_no_truncate BEFORE TRUNCATE ON engine.journal_status_history
                  FOR EACH STATEMENT EXECUTE FUNCTION engine.reject_modification();
                """);

            // Runtime login (design §4.6): no DDL, no TRUNCATE, no UPDATE/DELETE on the append-only history. Wolverine
            // creates its own inbox/outbox tables at startup, so the runtime role may create objects in 'wolverine' only.
            migrationBuilder.Sql(
                """
                REVOKE ALL ON SCHEMA engine FROM PUBLIC;
                GRANT USAGE ON SCHEMA engine TO nexora_engine_app;
                GRANT SELECT, INSERT ON engine.journal_status_history TO nexora_engine_app;
                GRANT SELECT, INSERT, UPDATE ON engine.journals, engine.organizations TO nexora_engine_app;
                GRANT SELECT, INSERT, UPDATE, DELETE ON engine.journal_lines TO nexora_engine_app;
                GRANT SELECT, INSERT ON engine.processed_integration_events TO nexora_engine_app;
                GRANT USAGE, SELECT ON SEQUENCE engine.journal_draft_number_seq TO nexora_engine_app;

                CREATE SCHEMA IF NOT EXISTS wolverine;
                REVOKE ALL ON SCHEMA wolverine FROM PUBLIC;
                GRANT USAGE, CREATE ON SCHEMA wolverine TO nexora_engine_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_journals() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.guard_journal_lines() CASCADE;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS engine.reject_modification() CASCADE;");
            migrationBuilder.DropTable(
                name: "journal_lines",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "journal_status_history",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "journals",
                schema: "engine");

            migrationBuilder.DropTable(
                name: "organizations",
                schema: "engine");

            migrationBuilder.DropSequence(
                name: "journal_draft_number_seq",
                schema: "engine");
        }
    }
}
