using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Workflow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApprovalStepOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "system_override",
                schema: "workflow",
                table: "approval_steps",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "system_override",
                schema: "workflow",
                table: "approval_steps");
        }
    }
}
