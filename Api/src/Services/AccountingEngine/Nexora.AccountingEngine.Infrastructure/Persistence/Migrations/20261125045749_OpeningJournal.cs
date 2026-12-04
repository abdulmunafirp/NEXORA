using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingEngine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OpeningJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ux_journals_opening_per_company",
                schema: "engine",
                table: "journals",
                column: "organization_id",
                unique: true,
                filter: "journal_type = 'Opening' AND status NOT IN ('Cancelled','Rejected','Reversed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_journals_opening_per_company",
                schema: "engine",
                table: "journals");
        }
    }
}
