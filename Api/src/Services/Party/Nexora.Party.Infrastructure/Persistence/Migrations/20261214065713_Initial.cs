using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Nexora.Party.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "party");

            migrationBuilder.CreateTable(
                name: "address_types",
                schema: "party",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    applies_to = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_address_types", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "addresses",
                schema: "party",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    region = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    country_code = table.Column<string>(type: "char(2)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_addresses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "kyc_document_types",
                schema: "party",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    number_pattern = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    store_full_number = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_kyc_document_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "organizations",
                schema: "party",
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
                schema: "party",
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
                name: "parties",
                schema: "party",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    party_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    supplier_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    category = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    is_walk_in = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    walk_in_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    registration_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Unregistered"),
                    gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    pan = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    state_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    other_tax_id = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    snapshot_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_parties", x => x.id);
                    table.CheckConstraint("ck_parties_gstin_format", "gstin IS NULL OR gstin ~ '^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$'");
                    table.CheckConstraint("ck_parties_pan_format", "pan IS NULL OR pan ~ '^[A-Z]{5}[0-9]{4}[A-Z]$'");
                    table.CheckConstraint("ck_parties_pan_gstin", "gstin IS NULL OR pan IS NULL OR pan = substr(gstin, 3, 10)");
                    table.CheckConstraint("ck_parties_registration_type", "registration_type IN ('Registered','Composition','Unregistered','Consumer','Overseas')");
                    table.CheckConstraint("ck_parties_snapshot_version", "snapshot_version >= 1");
                    table.CheckConstraint("ck_parties_state_gstin", "gstin IS NULL OR state_code = substr(gstin, 1, 2)");
                    table.CheckConstraint("ck_parties_supplier_type", "(party_type = 'Customer' AND supplier_type IS NULL) OR (party_type <> 'Customer' AND supplier_type IN ('Trade','BullionDealer','JobWorker','Service'))");
                    table.CheckConstraint("ck_parties_type", "party_type IN ('Customer','Supplier','Both')");
                    table.CheckConstraint("ck_parties_walk_in", "NOT is_walk_in OR (party_type = 'Customer' AND gstin IS NULL AND registration_type = 'Consumer')");
                    table.CheckConstraint("ck_parties_walk_in_active", "NOT is_walk_in OR active");
                    table.CheckConstraint("ck_parties_walk_in_unit", "is_walk_in OR walk_in_unit_id IS NULL");
                    table.ForeignKey(
                        name: "fk_parties_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "party",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_parties_organizations_walk_in_unit_id",
                        column: x => x.walk_in_unit_id,
                        principalSchema: "party",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_code_sequences",
                schema: "party",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence_key = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    next_value = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_code_sequences", x => new { x.organization_id, x.sequence_key });
                    table.CheckConstraint("ck_party_code_sequences_next", "next_value >= 1");
                    table.ForeignKey(
                        name: "fk_party_code_sequences_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "party",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_migrations",
                schema: "party",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_count = table.Column<int>(type: "integer", nullable: false),
                    imported_count = table.Column<int>(type: "integer", nullable: false),
                    checksum_matches = table.Column<bool>(type: "boolean", nullable: false),
                    differences = table.Column<string>(type: "jsonb", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    started_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_migrations", x => x.organization_id);
                    table.CheckConstraint("ck_party_migrations_migrated", "state <> 'Migrated' OR checksum_matches");
                    table.CheckConstraint("ck_party_migrations_state", "state IN ('Pending','Running','Migrated','Failed')");
                    table.ForeignKey(
                        name: "fk_party_migrations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalSchema: "party",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_addresses",
                schema: "party",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    address_type_code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    address_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_addresses", x => x.id);
                    table.ForeignKey(
                        name: "fk_party_addresses_address_types_address_type_code",
                        column: x => x.address_type_code,
                        principalSchema: "party",
                        principalTable: "address_types",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_party_addresses_addresses_address_id",
                        column: x => x.address_id,
                        principalSchema: "party",
                        principalTable: "addresses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_party_addresses_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "party",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "party_branch_access",
                schema: "party",
                columns: table => new
                {
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_branch_access", x => new { x.party_id, x.unit_id });
                    table.ForeignKey(
                        name: "fk_party_branch_access_organizations_unit_id",
                        column: x => x.unit_id,
                        principalSchema: "party",
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_party_branch_access_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "party",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "party_contacts",
                schema: "party",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    role = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    mobile = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_contacts", x => x.id);
                    table.ForeignKey(
                        name: "fk_party_contacts_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "party",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "party_control_accounts",
                schema: "party",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    control_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ledger_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_control_accounts", x => x.id);
                    table.CheckConstraint("ck_party_control_accounts_kind", "control_kind IN ('Receivable','Payable')");
                    table.ForeignKey(
                        name: "fk_party_control_accounts_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "party",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "party_kyc",
                schema: "party",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kyc_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    verified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_kyc", x => x.id);
                    table.CheckConstraint("ck_party_kyc_verified", "(verified_by IS NULL) = (verified_at IS NULL)");
                    table.ForeignKey(
                        name: "fk_party_kyc_kyc_document_types_kyc_type_id",
                        column: x => x.kyc_type_id,
                        principalSchema: "party",
                        principalTable: "kyc_document_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_party_kyc_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "party",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "party_terms",
                schema: "party",
                columns: table => new
                {
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_days = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    credit_limit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    default_payment_mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    early_discount_percent = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    early_discount_days = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_party_terms", x => x.party_id);
                    table.CheckConstraint("ck_party_terms_credit_days", "credit_days BETWEEN 0 AND 3650");
                    table.CheckConstraint("ck_party_terms_credit_limit", "credit_limit IS NULL OR credit_limit >= 0");
                    table.CheckConstraint("ck_party_terms_early_discount", "(early_discount_percent IS NULL) = (early_discount_days IS NULL) AND (early_discount_percent IS NULL OR (early_discount_percent > 0 AND early_discount_percent <= 100 AND early_discount_days BETWEEN 1 AND 365))");
                    table.CheckConstraint("ck_party_terms_payment_mode", "default_payment_mode IS NULL OR default_payment_mode IN ('Cash','Card','Upi','BankTransfer','Cheque','Credit')");
                    table.ForeignKey(
                        name: "fk_party_terms_parties_party_id",
                        column: x => x.party_id,
                        principalSchema: "party",
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "party",
                table: "address_types",
                columns: new[] { "code", "active", "applies_to", "name", "sort_order" },
                values: new object[,]
                {
                    { "BILLING", true, "Organization,Party,Customer", "Billing", 20 },
                    { "CORRESPONDENCE", true, "Organization,Party,Customer", "Correspondence", 40 },
                    { "REGISTERED", true, "Organization,Party,Customer", "Registered", 10 },
                    { "SHIPPING", true, "Organization,Party,Customer", "Shipping", 30 }
                });

            migrationBuilder.CreateIndex(
                name: "ix_organizations_path",
                schema: "party",
                table: "organizations",
                column: "path")
                .Annotation("Npgsql:IndexOperators", new[] { "varchar_pattern_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_parties_organization_id_party_type_active",
                schema: "party",
                table: "parties",
                columns: new[] { "organization_id", "party_type", "active" });

            migrationBuilder.CreateIndex(
                name: "ix_parties_organization_id_supplier_type",
                schema: "party",
                table: "parties",
                columns: new[] { "organization_id", "supplier_type" },
                filter: "supplier_type IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_parties_walk_in_unit_id",
                schema: "party",
                table: "parties",
                column: "walk_in_unit_id");

            migrationBuilder.CreateIndex(
                name: "ix_party_addresses_address_id",
                schema: "party",
                table: "party_addresses",
                column: "address_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_party_addresses_address_type_code",
                schema: "party",
                table: "party_addresses",
                column: "address_type_code");

            migrationBuilder.CreateIndex(
                name: "ux_party_addresses_party_type",
                schema: "party",
                table: "party_addresses",
                columns: new[] { "party_id", "address_type_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_party_branch_access_unit_id",
                schema: "party",
                table: "party_branch_access",
                column: "unit_id");

            migrationBuilder.CreateIndex(
                name: "ux_party_contacts_primary",
                schema: "party",
                table: "party_contacts",
                column: "party_id",
                unique: true,
                filter: "is_primary");

            migrationBuilder.CreateIndex(
                name: "ix_party_control_accounts_ledger_account_id",
                schema: "party",
                table: "party_control_accounts",
                column: "ledger_account_id");

            migrationBuilder.CreateIndex(
                name: "ux_party_control_accounts_account",
                schema: "party",
                table: "party_control_accounts",
                columns: new[] { "party_id", "control_kind", "ledger_account_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_party_control_accounts_default",
                schema: "party",
                table: "party_control_accounts",
                columns: new[] { "party_id", "control_kind" },
                unique: true,
                filter: "is_default");

            migrationBuilder.CreateIndex(
                name: "ix_party_kyc_kyc_type_id",
                schema: "party",
                table: "party_kyc",
                column: "kyc_type_id");

            migrationBuilder.CreateIndex(
                name: "ix_party_kyc_party_id",
                schema: "party",
                table: "party_kyc",
                column: "party_id");

            migrationBuilder.CreateIndex(
                name: "ux_party_kyc_active_type",
                schema: "party",
                table: "party_kyc",
                columns: new[] { "party_id", "kyc_type_id" },
                unique: true,
                filter: "active");

            // Phase4_Database_Design.md §3.4 / §3.8: case-insensitive codes, one active GSTIN per company, one walk-in per
            // company or branch, the type-ahead trigram index, and the KYC history guard (P0001 → 409 record_immutable).
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_parties_code_ci ON party.parties (organization_id, lower(code));");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_parties_gstin_active ON party.parties (organization_id, gstin) WHERE active AND gstin IS NOT NULL;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_parties_walk_in ON party.parties (organization_id, coalesce(walk_in_unit_id, '00000000-0000-0000-0000-000000000000'::uuid)) WHERE is_walk_in;");
            migrationBuilder.Sql("CREATE INDEX ix_parties_search ON party.parties USING gin (lower(name) gin_trgm_ops);");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_kyc_document_types_code_ci ON party.kyc_document_types (lower(code));");
            migrationBuilder.Sql(
                """
                CREATE FUNCTION party.guard_party_kyc() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE keep text[] := ARRAY['active','verified_by','verified_at','modified_at','modified_by','xmin'];
                BEGIN
                  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'KYC records cannot be deleted'; END IF;
                  IF (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep)
                     OR (NEW.active AND NOT OLD.active)
                     OR (OLD.verified_by IS NOT NULL AND NEW.verified_by IS DISTINCT FROM OLD.verified_by)
                     OR (OLD.verified_at IS NOT NULL AND NEW.verified_at IS DISTINCT FROM OLD.verified_at) THEN
                    RAISE EXCEPTION 'KYC record % may only be retired or verified once', OLD.id;
                  END IF;
                  RETURN NEW;
                END $$;

                CREATE TRIGGER party_kyc_guard BEFORE UPDATE OR DELETE ON party.party_kyc
                  FOR EACH ROW EXECUTE FUNCTION party.guard_party_kyc();
                """);

            // §3.13: runtime role grants (no TRUNCATE, no sequences – ids are UUID v7 from the application).
            migrationBuilder.Sql(
                """
                REVOKE ALL ON SCHEMA party FROM PUBLIC;
                GRANT USAGE ON SCHEMA party TO nexora_party_app;
                GRANT SELECT, INSERT, UPDATE ON party.parties, party.party_terms, party.party_code_sequences, party.party_migrations, party.organizations TO nexora_party_app;
                GRANT SELECT, INSERT, UPDATE, DELETE ON party.party_control_accounts, party.party_addresses, party.addresses, party.party_contacts, party.party_branch_access TO nexora_party_app;
                GRANT SELECT, INSERT, UPDATE ON party.party_kyc TO nexora_party_app;
                GRANT SELECT ON party.kyc_document_types, party.address_types TO nexora_party_app;
                GRANT SELECT, INSERT ON party.processed_integration_events TO nexora_party_app;

                CREATE SCHEMA IF NOT EXISTS wolverine;
                REVOKE ALL ON SCHEMA wolverine FROM PUBLIC;
                GRANT USAGE, CREATE ON SCHEMA wolverine TO nexora_party_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS party.guard_party_kyc() CASCADE;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS party.ux_kyc_document_types_code_ci;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS party.ix_parties_search;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS party.ux_parties_walk_in;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS party.ux_parties_gstin_active;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS party.ux_parties_code_ci;");

            migrationBuilder.DropTable(
                name: "party_addresses",
                schema: "party");

            migrationBuilder.DropTable(
                name: "party_branch_access",
                schema: "party");

            migrationBuilder.DropTable(
                name: "party_code_sequences",
                schema: "party");

            migrationBuilder.DropTable(
                name: "party_contacts",
                schema: "party");

            migrationBuilder.DropTable(
                name: "party_control_accounts",
                schema: "party");

            migrationBuilder.DropTable(
                name: "party_kyc",
                schema: "party");

            migrationBuilder.DropTable(
                name: "party_migrations",
                schema: "party");

            migrationBuilder.DropTable(
                name: "party_terms",
                schema: "party");

            migrationBuilder.DropTable(
                name: "processed_integration_events",
                schema: "party");

            migrationBuilder.DropTable(
                name: "address_types",
                schema: "party");

            migrationBuilder.DropTable(
                name: "addresses",
                schema: "party");

            migrationBuilder.DropTable(
                name: "kyc_document_types",
                schema: "party");

            migrationBuilder.DropTable(
                name: "parties",
                schema: "party");

            migrationBuilder.DropTable(
                name: "organizations",
                schema: "party");
        }
    }
}
