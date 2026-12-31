using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TaxConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tax_codes",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    treatment = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "Taxable"),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_codes", x => x.id);
                    table.CheckConstraint("ck_tax_codes_kind", "kind IN ('Goods','Service')");
                    table.CheckConstraint("ck_tax_codes_treatment", "treatment IN ('Taxable','Exempt','NilRated','NonGst')");
                    table.ForeignKey(
                        name: "fk_tax_codes_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_registrations",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    region_id = table.Column<Guid>(type: "uuid", nullable: false),
                    registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Regular"),
                    legal_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    trade_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_registrations", x => x.id);
                    table.CheckConstraint("ck_tax_registrations_dates", "effective_to IS NULL OR effective_to >= effective_from");
                    table.CheckConstraint("ck_tax_registrations_gstin_format", "gstin ~ '^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$'");
                    table.CheckConstraint("ck_tax_registrations_type", "registration_type IN ('Regular','Composition')");
                    table.ForeignKey(
                        name: "fk_tax_registrations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tax_registrations_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tax_registrations_tax_regions_region_id",
                        column: x => x.region_id,
                        principalSchema: "acctcfg",
                        principalTable: "tax_regions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "hsn_codes",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    kind = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    default_tax_code_id = table.Column<Guid>(type: "uuid", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hsn_codes", x => x.id);
                    table.CheckConstraint("ck_hsn_codes_code", "code ~ '^[0-9]{4,8}$'");
                    table.CheckConstraint("ck_hsn_codes_kind", "kind IN ('HSN','SAC') AND (kind <> 'SAC' OR code LIKE '99%')");
                    table.ForeignKey(
                        name: "fk_hsn_codes_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "acctcfg",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_hsn_codes_tax_codes_default_tax_code_id",
                        column: x => x.default_tax_code_id,
                        principalSchema: "acctcfg",
                        principalTable: "tax_codes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tax_rate_versions",
                schema: "acctcfg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_code_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    rate_percent = table.Column<decimal>(type: "numeric(7,4)", nullable: false),
                    cess_percent = table.Column<decimal>(type: "numeric(7,4)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tax_rate_versions", x => x.id);
                    table.CheckConstraint("ck_tax_rate_versions_cess", "cess_percent IS NULL OR cess_percent BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_tax_rate_versions_rate", "rate_percent BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "fk_tax_rate_versions_tax_codes_tax_code_id",
                        column: x => x.tax_code_id,
                        principalSchema: "acctcfg",
                        principalTable: "tax_codes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_hsn_codes_default_tax_code_id",
                schema: "acctcfg",
                table: "hsn_codes",
                column: "default_tax_code_id");

            migrationBuilder.CreateIndex(
                name: "ux_hsn_codes_code",
                schema: "acctcfg",
                table: "hsn_codes",
                columns: new[] { "organization_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tax_codes_organization_id",
                schema: "acctcfg",
                table: "tax_codes",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "ux_tax_rate_versions_code_date",
                schema: "acctcfg",
                table: "tax_rate_versions",
                columns: new[] { "tax_code_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tax_registrations_organization_id_unit_id",
                schema: "acctcfg",
                table: "tax_registrations",
                columns: new[] { "organization_id", "unit_id" });

            migrationBuilder.CreateIndex(
                name: "ix_tax_registrations_region_id",
                schema: "acctcfg",
                table: "tax_registrations",
                column: "region_id");

            migrationBuilder.CreateIndex(
                name: "ix_tax_registrations_unit_id",
                schema: "acctcfg",
                table: "tax_registrations",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_tax_registrations_gstin_active",
                schema: "acctcfg",
                table: "tax_registrations",
                columns: new[] { "organization_id", "gstin" },
                unique: true,
                filter: "active");

            // Phase4_Database_Design.md §5.3–§5.5: what EF cannot express.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_tax_codes_code_ci ON acctcfg.tax_codes (organization_id, lower(code));");
            migrationBuilder.Sql("""
                ALTER TABLE acctcfg.tax_registrations ADD CONSTRAINT ex_tax_registrations_no_overlap
                    EXCLUDE USING gist (unit_id WITH =, daterange(effective_from, coalesce(effective_to, 'infinity'::date), '[]') WITH &&) WHERE (active);
                """);
            migrationBuilder.Sql("""
                CREATE FUNCTION acctcfg.guard_tax_rate_version() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    -- Backstop of tax.rate_in_effect: the application checks the company's local date first.
                    IF OLD.effective_from <= current_date THEN
                        RAISE EXCEPTION 'tax.rate_in_effect: rate version % is in effect and cannot be changed or removed', OLD.id
                            USING ERRCODE = 'P0001';
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END;
                $$;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER tax_rate_versions_guard BEFORE UPDATE OR DELETE ON acctcfg.tax_rate_versions
                    FOR EACH ROW EXECUTE FUNCTION acctcfg.guard_tax_rate_version();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS tax_rate_versions_guard ON acctcfg.tax_rate_versions;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS acctcfg.guard_tax_rate_version();");

            migrationBuilder.DropTable(
                name: "hsn_codes",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "tax_rate_versions",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "tax_registrations",
                schema: "acctcfg");

            migrationBuilder.DropTable(
                name: "tax_codes",
                schema: "acctcfg");
        }
    }
}
