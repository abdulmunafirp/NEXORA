using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Audit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_directory",
                schema: "audit",
                columns: table => new
                {
                    user_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    username = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_directory", x => x.user_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_user_directory_username",
                schema: "audit",
                table: "user_directory",
                column: "username");

            // The runtime role upserts names from user events; it may not delete them (names of removed users stay
            // readable next to their historic audit records).
            migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE ON audit.user_directory TO {AuditDbContext.RuntimeRole};");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_directory",
                schema: "audit");
        }
    }
}
