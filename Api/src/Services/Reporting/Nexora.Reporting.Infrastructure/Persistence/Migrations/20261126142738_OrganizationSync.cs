using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Reporting.Infrastructure.Persistence.Migrations
{
    /// <summary>X13 Plan 3: pending organisation re-read of a company (additive, nullable; the previous code ignores it).</summary>
    public partial class OrganizationSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "organization_sync_requested_at",
                schema: "reporting",
                table: "reporting_companies",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "organization_sync_requested_at",
                schema: "reporting",
                table: "reporting_companies");
        }
    }
}
