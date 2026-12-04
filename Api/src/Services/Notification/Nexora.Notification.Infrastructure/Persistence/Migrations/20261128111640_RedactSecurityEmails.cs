using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Notification.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RedactSecurityEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "redact_after_send",
                schema: "notification",
                table: "notification_types",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "body_redacted",
                schema: "notification",
                table: "email_messages",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "redact_after_send",
                schema: "notification",
                table: "notification_types");

            migrationBuilder.DropColumn(
                name: "body_redacted",
                schema: "notification",
                table: "email_messages");
        }
    }
}
