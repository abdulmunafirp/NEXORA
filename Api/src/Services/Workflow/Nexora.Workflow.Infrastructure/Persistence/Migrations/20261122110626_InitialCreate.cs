using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Workflow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "workflow");

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "workflow",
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
                schema: "workflow",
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
                name: "approval_rules",
                schema: "workflow",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transaction_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    amount_from = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false, defaultValue: 0m),
                    amount_to = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    require_independent_approver = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    priority = table.Column<int>(type: "integer", nullable: false, defaultValue: 100),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_rules", x => x.id);
                    table.CheckConstraint("ck_approval_rules_amounts", "amount_from >= 0 AND (amount_to IS NULL OR amount_to > amount_from)");
                    table.CheckConstraint("ck_approval_rules_priority", "priority >= 0");
                    table.ForeignKey(
                        name: "fk_approval_rules_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "workflow",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_approval_rules_organizations_organization_unit_id",
                        column: x => x.organization_unit_id,
                        principalSchema: "workflow",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "approval_instances",
                schema: "workflow",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency_code = table.Column<string>(type: "char(3)", nullable: false),
                    initiator_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    summary = table.Column<string>(type: "jsonb", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rule_snapshot = table.Column<string>(type: "jsonb", nullable: true),
                    current_level = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_instances", x => x.id);
                    table.CheckConstraint("ck_approval_instances_level", "current_level >= 1");
                    table.CheckConstraint("ck_approval_instances_rule", "(rule_id IS NULL) = (status = 'AutoApproved')");
                    table.CheckConstraint("ck_approval_instances_status", "status IN ('Pending','Approved','Rejected','Withdrawn','AutoApproved')");
                    table.ForeignKey(
                        name: "fk_approval_instances_approval_rules_rule_id",
                        column: x => x.rule_id,
                        principalSchema: "workflow",
                        principalTable: "approval_rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "approval_rule_levels",
                schema: "workflow",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    level = table.Column<short>(type: "smallint", nullable: false),
                    approver_role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approver_role_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_rule_levels", x => x.id);
                    table.CheckConstraint("ck_approval_rule_levels_level", "level BETWEEN 1 AND 10");
                    table.ForeignKey(
                        name: "fk_approval_rule_levels_approval_rules_rule_id",
                        column: x => x.rule_id,
                        principalSchema: "workflow",
                        principalTable: "approval_rules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "approval_steps",
                schema: "workflow",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    instance_id = table.Column<Guid>(type: "uuid", nullable: false),
                    level = table.Column<short>(type: "smallint", nullable: false),
                    approver_role_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    decision = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    independent = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_steps", x => x.id);
                    table.CheckConstraint("ck_approval_steps_decision", "decision IN ('Approved','Rejected')");
                    table.CheckConstraint("ck_approval_steps_reject_comment", "decision <> 'Rejected' OR length(comment) >= 5");
                    table.ForeignKey(
                        name: "fk_approval_steps_approval_instances_instance_id",
                        column: x => x.instance_id,
                        principalSchema: "workflow",
                        principalTable: "approval_instances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_approval_instances_organization_id_status",
                schema: "workflow",
                table: "approval_instances",
                columns: new[] { "organization_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_instances_rule_id",
                schema: "workflow",
                table: "approval_instances",
                column: "rule_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_instances_transaction_type_transaction_id",
                schema: "workflow",
                table: "approval_instances",
                columns: new[] { "transaction_type", "transaction_id" });

            migrationBuilder.CreateIndex(
                name: "ux_approval_instances_submission_id",
                schema: "workflow",
                table: "approval_instances",
                column: "submission_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_rule_levels_rule_id_level",
                schema: "workflow",
                table: "approval_rule_levels",
                columns: new[] { "rule_id", "level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_rules_organization_id",
                schema: "workflow",
                table: "approval_rules",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_rules_organization_unit_id",
                schema: "workflow",
                table: "approval_rules",
                column: "organization_unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_steps_instance_id_level",
                schema: "workflow",
                table: "approval_steps",
                columns: new[] { "instance_id", "level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_organizations_path",
                schema: "workflow",
                table: "organizations",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });
            // Partial indexes (Phase2A_Database_Design.md §5.2): rule selection, My approvals, one user decides one level.
            migrationBuilder.Sql("CREATE INDEX ix_approval_rules_selection ON workflow.approval_rules (organization_id, transaction_type, priority) WHERE active;");
            migrationBuilder.Sql("CREATE INDEX ix_approval_instances_pending ON workflow.approval_instances (organization_id, current_level) WHERE status = 'Pending';");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_approval_steps_instance_user ON workflow.approval_steps (instance_id, decided_by_user_id) WHERE independent;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_rule_levels",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "approval_steps",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "approval_instances",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "approval_rules",
                schema: "workflow");

            migrationBuilder.DropTable(
                name: "organizations",
                schema: "workflow");
        }
    }
}
