# Phase 4 – Database Design

| Item | Value |
|---|---|
| Phase | 4 – Operational Modules (Jewellery Retail and Manufacturing) |
| Status | **Sprint 17 part (C1 Party master, C2 Tax configuration) written 2026-12-14, approved 2026-12-14** (DB-4 approved at G1-C1). **Sprint 18 C3 part (§8 `nexora_inventory`, §9) written 2026-12-18, approved 2026-12-18 (G1-C3).** **C4 part (§10 stock, §11) written 2026-12-18, approved 2026-12-18 (G1-C4).** **C5 part (§12 `nexora_purchasing`, §13) written 2026-12-19, approved 2026-12-19 (G1-C5).** **C6 part (§14 payments and returns, §15) written 2026-12-19, approved 2026-12-19 (G1-C6).** **C7 part (§16 job work and fine-gold settlement, §17) written 2026-12-20, approved 2026-12-20 (G1-C7).** **C8 part (§18 `nexora_sales`, §19) written 2026-12-20, approved 2026-12-20 (G1-C8).** Sections for 19–23 (Inventory, Purchasing, Sales, Reporting projections) are added with their sprint files |
| Scope (Sprint 17) | New database `nexora_party` (schema `party`); changes to `nexora_acct_engine` (`engine.parties` becomes a projection, `party_master_modes`); new tax tables in `nexora_acct_config` (`acctcfg`) |
| Business meaning | `docs/sprints/Phase4_Overview.md`, `PartyMaster.md`, `TaxConfiguration.md`. If this document and a sprint file disagree, fix both before coding |
| Conventions | `Phase2A_Database_Design.md` §2 unchanged (snake_case, `pk_` / `ux_` / `ix_` / `fk_` / `ck_` / `ex_` names, UUID v7 from the application, audit columns `created_at / created_by varchar(100) / modified_at / modified_by`, `xmin` row version, `active boolean DEFAULT true`, codes `varchar(30)` unique on `lower(code)`, `numeric(19,4)`, `date` / `timestamptz`, logical cross-database references without FKs, FKs `ON DELETE RESTRICT` inside a database unless stated) · §2.4 organisation projection |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Overview

| Database | New tables | Changed tables |
|---|---|---|
| `nexora_party` / `party` (new) | `organizations` (projection), `address_types`, `addresses`, `parties`, `party_addresses`, `party_contacts`, `party_terms`, `party_control_accounts`, `kyc_document_types`, `party_kyc`, `party_branch_access`, `party_code_sequences`, `party_migrations`, `processed_events` | – |
| `nexora_acct_engine` / `engine` | `party_master_modes` | `parties` (+ `snapshot_version`, `supplier_type`; master-only columns frozen) |
| `nexora_acct_config` / `acctcfg` | `tax_regions`, `tax_registrations`, `tax_codes`, `tax_rate_versions`, `hsn_codes` | – |

```
 nexora_party (party)                                 nexora_acct_engine (engine)
 ┌────────────────────────────────────────┐ PartySnapshotV1  ┌──────────────────────────────────────┐
 │ parties (+tax columns) ─┬─ party_terms │═════════════════▶│ parties (projection, snapshot_version)│
 │                         ├─ party_control_accounts ────────▶│ party_control_accounts (projection)   │
 │                         ├─ party_addresses ─ addresses     │ party_master_modes                    │
 │                         ├─ party_contacts                  │ journal_lines / open_items (unchanged)│
 │                         ├─ party_kyc ─ kyc_document_types  │                                       │
 │                         └─ party_branch_access             │◀── PartyMigration.Export (gRPC) ──────│
 │ party_code_sequences, party_migrations                     │──▶ PartyUsage.Get (gRPC)              │
 │ organizations (projection), processed_events               └──────────────────────────────────────┘
 └────────────────────────────────────────┘
        │ AccountLookup / TaxService.GetRegions (gRPC)        PartyCreated/Updated/StatusChangedV1
        ▼                                                     ══════════════▶ nexora_reporting (unchanged)
 nexora_acct_config (acctcfg)
 ┌──────────────────────────────────────────────────────────────┐
 │ tax_regions (global) ◀── tax_registrations ──▶ organizations  │
 │ tax_codes ─ tax_rate_versions        hsn_codes ──▶ tax_codes  │
 └──────────────────────────────────────────────────────────────┘
```

### 1.1 Deviations from the sprint files (DB-1 already applied to `PartyMaster.md` §1.2; DB-2 and DB-3 are physical details only)

| # | Change | Reason |
|---|---|---|
| DB-1 | `PartyMaster.md` §1.2: the tax details are **columns of `parties`** (`registration_type`, `gstin`, `pan`, `state_code`, `other_tax_id`), not a separate 1:1 table `party_tax_details` | "GSTIN unique per company among active parties" needs `organization_id`, `active` and `gstin` in one row for a partial unique index; a 1:1 table adds a join to every lookup and no benefit |
| DB-2 | Party codes in `Auto` mode use a small `party_code_sequences` table (row lock), not the gapless document numbering | Party codes are master data; gaps are harmless, but codes must be unique and readable |
| DB-4 (**proposed in `Phase4_C1_Task_Plan.md` K2 – applies only if G1-C1 approves it**) | The Engine's `party_master_modes` row is switched by a synchronous gRPC `PartyMigration.Switch` (checksum compared under a row lock), not by a `PartySnapshotV1` flag; `MigrationCompleted` is dropped from the event | Closes the window in which an Engine-side edit made after the export would be lost |
| DB-3 | The Engine keeps its `party_addresses`, `tax_id`, `email`, `phone` **frozen** after a company is migrated (no longer maintained) and drops them in a later clean-up migration once every company is `PartyService` | Lets a failed migration fall back to the 2B screens without data loss (PartyMaster §1.8 step 5) |

---

## 2. Conventions added in Phase 4

### 2.1 Runtime roles
Like the Engine and Audit, the new services connect as a **runtime role** with only the grants they need; migrations run as the
owner (`ConnectionStrings:DatabaseOwner`). Sprint 17 adds `nexora_party_app`, created by `tools/local-dev/setup-postgres.ps1`
(idempotent) with its password from `configure-secrets.ps1`. TRUNCATE is never granted. Accounting Configuration keeps its
current connection (no runtime role, as in 2A).

### 2.2 Guard triggers
Rows that must not be deleted or changed after a point use a `BEFORE UPDATE OR DELETE` trigger calling a schema function that
raises `P0001`; the infrastructure maps it to **409 `record_immutable`** (or the documented code), as in 2A / 2B.

### 2.3 Patterns checked by the database
Format checks that protect the stored data are repeated as `ck_` constraints (GSTIN, PAN, state code, HSN). Check characters,
cross-field rules and anything needing other services stay in the application.

---

## 3. `nexora_party` (schema `party`)

### 3.1 Entity relationships

```mermaid
erDiagram
    organizations ||--o{ parties : owns
    parties ||--|| party_terms : has
    parties ||--o{ party_control_accounts : has
    parties ||--o{ party_addresses : has
    party_addresses }o--|| addresses : uses
    party_addresses }o--|| address_types : typed
    parties ||--o{ party_contacts : has
    parties ||--o{ party_kyc : has
    party_kyc }o--|| kyc_document_types : typed
    parties ||--o{ party_branch_access : restricted
    organizations ||--o{ party_code_sequences : numbers
    organizations ||--o| party_migrations : migrates
```

### 3.2 `organizations` (projection)
Same table as every other service (`Phase2A_Database_Design.md` §2.4): fed by `OrganizationCreatedV1 / UpdatedV1 /
StatusChangedV1`, back-filled through `OrganizationService` gRPC on first start. Used for FKs, walk-in branches and branch
restriction (`path`).

### 3.3 `address_types`, `addresses`
The shared model from `Nexora.BuildingBlocks.Infrastructure/Persistence/AddressModel.cs` (as in User Administration and the
Engine): `address_types` (`code` PK, `name`, `applies_to`, `active`) seeded with `BILLING`, `SHIPPING`, `REGISTERED`
(`applies_to` = `Party`); `addresses` (`id`, `line1` NOT NULL, `line2`, `city`, `region`, `postal_code`, `country_code char(2)`,
creation / modification audit).

### 3.4 `parties` (new – C1)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK; same id as the 2B Engine party for migrated rows |
| organization_id | uuid | No | | FK → `organizations` |
| code | varchar(30) | No | | `ux_parties_code_ci` UNIQUE (`organization_id`, `lower(code)`) |
| name | varchar(200) | No | | |
| display_name | varchar(200) | No | | |
| party_type | varchar(20) | No | | `ck_parties_type`: `Customer` / `Supplier` / `Both` |
| supplier_type | varchar(20) | Yes | | `ck_parties_supplier_type`: `(party_type = 'Customer' AND supplier_type IS NULL) OR (party_type <> 'Customer' AND supplier_type IN ('Trade','BullionDealer','JobWorker','Service'))` |
| category | varchar(30) | Yes | | |
| is_walk_in | boolean | No | false | `ck_parties_walk_in`: `NOT is_walk_in OR (party_type = 'Customer' AND gstin IS NULL AND registration_type = 'Consumer')` |
| walk_in_unit_id | uuid | Yes | | FK → `organizations`; `ck_parties_walk_in_unit`: `is_walk_in OR walk_in_unit_id IS NULL` |
| email | varchar(256) | Yes | | |
| mobile | varchar(20) | Yes | | |
| notes | varchar(1000) | Yes | | |
| registration_type | varchar(20) | No | `'Unregistered'` | `ck_parties_registration_type`: `Registered` / `Composition` / `Unregistered` / `Consumer` / `Overseas` (DB-1) |
| gstin | varchar(15) | Yes | | Sensitive. `ck_parties_gstin_format`: `gstin IS NULL OR gstin ~ '^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$'` |
| pan | varchar(10) | Yes | | Sensitive. `ck_parties_pan_format`: `pan IS NULL OR pan ~ '^[A-Z]{5}[0-9]{4}[A-Z]$'`; `ck_parties_pan_gstin`: `gstin IS NULL OR pan IS NULL OR pan = substr(gstin, 3, 10)` |
| state_code | varchar(10) | Yes | | Logical → `acctcfg.tax_regions.code`; `ck_parties_state_gstin`: `gstin IS NULL OR state_code = substr(gstin, 1, 2)` |
| other_tax_id | varchar(50) | Yes | | Sensitive |
| snapshot_version | bigint | No | 1 | +1 on every change (application), carried in `PartySnapshotV1` |
| active | boolean | No | true | `ck_parties_walk_in_active`: `NOT is_walk_in OR active` |

Indexes:
- `ux_parties_code_ci` (`organization_id`, `lower(code)`) – raw SQL
- `ux_parties_gstin_active` (`organization_id`, `gstin`) WHERE `active AND gstin IS NOT NULL` – raw SQL (409 `party.gstin_duplicate`)
- `ux_parties_walk_in` (`organization_id`, `coalesce(walk_in_unit_id, '00000000-0000-0000-0000-000000000000'::uuid)`) WHERE `is_walk_in` – raw SQL
- `ix_parties_organization_id_party_type_active` – lists and lookup by type
- `ix_parties_organization_id_supplier_type` (partial, `supplier_type IS NOT NULL`) – karigar lists
- `ix_parties_search` GIN (`organization_id`, `lower(name) gin_trgm_ops`) – type-ahead `PartyLookup.Search` (extension `pg_trgm`, created by the owner migration `CREATE EXTENSION IF NOT EXISTS pg_trgm`)

`UniqueViolations` mapping: `ux_parties_code_ci` → 409 `party.code_duplicate`; `ux_parties_gstin_active` → 409
`party.gstin_duplicate`; `ux_parties_walk_in` → 409 `party.walkin_exists`.

### 3.5 `party_terms` (new – C1)
`xmin`; no separate audit (changes are audited through the party).

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| party_id | uuid | No | | PK; FK → `parties` ON DELETE CASCADE |
| credit_days | integer | No | 0 | `ck_party_terms_credit_days`: `0..3650` |
| credit_limit | numeric(19,4) | Yes | | `ck_party_terms_credit_limit`: `credit_limit IS NULL OR credit_limit >= 0` |
| default_payment_mode | varchar(20) | Yes | | `ck_party_terms_payment_mode`: `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` / `Credit` |
| early_discount_percent | numeric(7,4) | Yes | | `ck_party_terms_early_discount`: `(early_discount_percent IS NULL) = (early_discount_days IS NULL) AND (early_discount_percent IS NULL OR (early_discount_percent > 0 AND early_discount_percent <= 100 AND early_discount_days BETWEEN 1 AND 365))` |
| early_discount_days | integer | Yes | | |

Walk-in rules (credit limit 0, no `Credit` mode) are enforced in the application: the check would need the parent row.

### 3.6 `party_control_accounts` (new – C1)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| party_id | uuid | No | | FK → `parties` ON DELETE CASCADE |
| control_kind | varchar(20) | No | | `ck_party_control_accounts_kind`: `Receivable` / `Payable` |
| ledger_account_id | uuid | No | | Logical (Accounting Configuration) |
| is_default | boolean | No | false | |
| sort_order | integer | No | | |

Indexes: `ux_party_control_accounts_account` (`party_id`, `control_kind`, `ledger_account_id`) UNIQUE;
`ux_party_control_accounts_default` (`party_id`, `control_kind`) UNIQUE WHERE `is_default`;
`ix_party_control_accounts_ledger_account_id` (usage questions from Accounting Configuration later).
"One default per kind in use" and "max 20 per kind" are application rules (checked with the parent's type).

### 3.7 `party_addresses`, `party_contacts` (new – C1)

`party_addresses`: `id` PK, `party_id` FK → `parties` CASCADE, `address_type_code` FK → `address_types`, `address_id` FK →
`addresses`; `ux_party_addresses_party_type` (`party_id`, `address_type_code`) UNIQUE; `ix_party_addresses_address_id`.
Replacing the list deletes the old link rows and their `addresses` rows in the same transaction (2B behaviour).

`party_contacts`:

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| party_id | uuid | No | | FK → `parties` ON DELETE CASCADE |
| name | varchar(200) | No | | |
| role | varchar(100) | Yes | | |
| mobile | varchar(20) | Yes | | |
| email | varchar(256) | Yes | | |
| is_primary | boolean | No | false | `ux_party_contacts_primary` (`party_id`) UNIQUE WHERE `is_primary` |
| sort_order | integer | No | | |

### 3.8 `kyc_document_types`, `party_kyc` (new – C1)

`kyc_document_types` (global, seeded idempotently from `Kyc/kyc-document-types.json`; + audit, `xmin`):

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| code | varchar(30) | No | | `ux_kyc_document_types_code_ci` UNIQUE (`lower(code)`) |
| name | varchar(100) | No | | |
| number_pattern | varchar(200) | No | | Regular expression, checked by the application |
| store_full_number | boolean | No | true | `AADHAAR` seeded with false |
| active | boolean | No | true | |

`party_kyc` (+ creation audit, `modified_at / modified_by`, `xmin`):

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| party_id | uuid | No | | FK → `parties` (RESTRICT – history is kept) |
| kyc_type_id | uuid | No | | FK → `kyc_document_types` |
| number | varchar(50) | No | | Full number or last 4 characters; sensitive |
| document_id | uuid | Yes | | Logical (Document service) |
| verified_by | varchar(100) | Yes | | `ck_party_kyc_verified`: `(verified_by IS NULL) = (verified_at IS NULL)` |
| verified_at | timestamptz | Yes | | |
| active | boolean | No | true | |

Indexes: `ux_party_kyc_active_type` (`party_id`, `kyc_type_id`) UNIQUE WHERE `active`; `ix_party_kyc_party_id`.
Trigger `party_kyc_guard` (function `party.guard_party_kyc()`): DELETE refused; UPDATE may only set `active` true → false and
`verified_by / verified_at` from NULL to a value (plus `modified_*`). Anything else → `P0001` → 409 `record_immutable`.

### 3.9 `party_branch_access` (new – C1)
`party_id` FK → `parties` CASCADE, `unit_id` FK → `organizations`; PK (`party_id`, `unit_id`); `ix_party_branch_access_unit_id`.
Lists and `PartyLookup` filter: no rows for the party **or** a row whose `unit_id` is in the caller's data-scope units.

### 3.10 `party_code_sequences` (new – C1, DB-2)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| organization_id | uuid | No | | PK part; FK → `organizations` |
| sequence_key | varchar(30) | No | | PK part; `Customer` / `Supplier` |
| next_value | bigint | No | 1 | `ck_party_code_sequences_next`: `next_value >= 1` |

Allocation: `UPDATE … SET next_value = next_value + 1 WHERE … RETURNING next_value - 1` inside the create transaction (row
lock; the row is created on first use with `INSERT … ON CONFLICT DO NOTHING`). A generated code that collides with a manually
typed code skips to the next value (bounded retry, 10).

### 3.11 `party_migrations` (new – C1)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| organization_id | uuid | No | | PK; FK → `organizations` |
| state | varchar(20) | No | `'Pending'` | `ck_party_migrations_state`: `Pending` / `Running` / `Migrated` / `Failed` |
| source_count | integer | No | 0 | |
| imported_count | integer | No | 0 | |
| checksum_matches | boolean | No | false | `ck_party_migrations_migrated`: `state <> 'Migrated' OR checksum_matches` |
| differences | jsonb | Yes | | Ids and field names only, never tax-id values |
| started_at | timestamptz | Yes | | |
| completed_at | timestamptz | Yes | | |
| started_by | varchar(100) | Yes | | |
| attempts | integer | No | 0 | |

Concurrency: a run takes `pg_try_advisory_xact_lock(hashtextextended('party-migration:' || organization_id, 0))` per company;
a second runner skips the company. Companies created after C1 get a `Migrated` row from `OrganizationCreatedV1` (financial
entities only).

### 3.12 Messaging tables
Wolverine durable inbox / outbox tables in the schema `party` (created by Wolverine at start-up, as in every service) and
`processed_events` (`event_id uuid` PK, `processed_at timestamptz`) for consumer idempotency (organisation events).

### 3.13 Runtime role `nexora_party_app` (grants added by the migrations)

| Table | SELECT | INSERT | UPDATE | DELETE |
|---|---|---|---|---|
| parties, party_terms, party_code_sequences, party_migrations, organizations | ✓ | ✓ | ✓ | – |
| party_control_accounts, party_addresses, addresses, party_contacts, party_branch_access | ✓ | ✓ | ✓ | ✓ (list replace) |
| party_kyc | ✓ | ✓ | ✓ (limited by trigger) | – (trigger also refuses) |
| kyc_document_types, address_types | ✓ | – | – | – (seeded by the owner) |
| processed_events, Wolverine tables | ✓ | ✓ | ✓ | ✓ |

Sequences: none (UUID v7 from the application). TRUNCATE never granted.

### 3.14 Migrations (Party, run as owner)

| Checkpoint | Migration | Content |
|---|---|---|
| C1 | `Initial` | schema `party`, `pg_trgm`, all §3 tables, checks, raw-SQL unique indexes, `party_kyc_guard`, grants to `nexora_party_app` |
| C1 | seeders | address types, KYC document types (idempotent upsert); organisation back-fill; `party_migrations` rows (`Pending` for existing financial entities) |

---

## 4. `nexora_acct_engine` (schema `engine`) – changes

### 4.1 `parties` (changed – C1): sub-ledger projection

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| snapshot_version | bigint | No | 0 | New. Highest applied `PartySnapshotV1.Version` |
| supplier_type | varchar(20) | Yes | | New. Same check values as Party; mapping dimension later |
| tax_id, email, phone | (existing) | Yes | | **Frozen** for migrated companies (DB-3); dropped by `PartyProjectionCleanup` once every company is `PartyService` |

Projection write (consumer of `PartySnapshotV1`, one transaction):
```sql
INSERT INTO engine.parties (id, organization_id, code, name, party_type, supplier_type, category, credit_days,
                            receivable_account_id, payable_account_id, active, snapshot_version, created_at, created_by)
VALUES (…)
ON CONFLICT (id) DO UPDATE SET code = EXCLUDED.code, name = EXCLUDED.name, …, snapshot_version = EXCLUDED.snapshot_version,
                               modified_at = now(), modified_by = 'party-projection'
WHERE engine.parties.snapshot_version < EXCLUDED.snapshot_version;
```
followed, only when the row was written, by replacing `party_control_accounts` for the party (delete + insert, existing
grants allow it). The existing checks `ck_parties_accounts`, `ck_parties_type`, `ck_parties_credit_days` stay; the projection
data always satisfies them because Party enforces the same rules. A violation means a contract defect, so the message goes to
the DLQ and is not ignored.

A migrated party keeps `snapshot_version` 0 until its first snapshot arrives (the import publishes one for every party, §3.11).

### 4.2 `party_master_modes` (new – C1)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| organization_id | uuid | No | | PK; FK → `organizations` |
| mode | varchar(20) | No | `'Engine'` | `ck_party_master_modes_mode`: `Engine` / `PartyService` |
| switched_at | timestamptz | Yes | | `ck_party_master_modes_switched`: `(mode = 'PartyService') = (switched_at IS NOT NULL)` |

A missing row means `Engine` for companies that existed before C1. The row is written as `PartyService` by the first
`PartySnapshotV1` with `MigrationCompleted = true`, and by `OrganizationCreatedV1` for new companies after C1. Once a row is
`PartyService` it never goes back. The trigger `party_master_modes_guard` refuses UPDATE to `Engine` and DELETE. The 2B
party write endpoints read the mode (cached in Redis for 60 s, invalidated by the consumer).

### 4.3 Runtime role `nexora_engine_app` (grants)
`party_master_modes`: SELECT, INSERT, UPDATE (trigger-limited). The `parties` and `party_control_accounts` grants are unchanged.

### 4.4 Migrations (Engine, run as owner)

| Checkpoint | Migration | Content |
|---|---|---|
| C1 | `PartyProjection` | `parties.snapshot_version`, `parties.supplier_type` + check, `party_master_modes` + guard, grants |
| later (after every company is `PartyService`) | `PartyProjectionCleanup` | drop `parties.tax_id`, `email`, `phone`, `engine.party_addresses` and orphaned `engine.addresses` rows of parties; written with its own task plan |

No change to `journal_lines`, `open_items`, `allocations` (party ids are kept).

---

## 5. `nexora_acct_config` (schema `acctcfg`) – tax tables (C2)

### 5.1 Entity relationships

```mermaid
erDiagram
    tax_regions ||--o{ tax_registrations : locates
    organizations ||--o{ tax_registrations : registers
    organizations ||--o{ tax_codes : owns
    tax_codes ||--o{ tax_rate_versions : dated
    organizations ||--o{ hsn_codes : owns
    tax_codes ||--o{ hsn_codes : defaults
```

### 5.2 `tax_regions` (new, global)
+ `created_at`, `modified_at` (seeder), `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| country_code | char(2) | No | | |
| code | varchar(10) | No | | `ux_tax_regions_country_code` UNIQUE (`country_code`, `code`); `ck_tax_regions_code_in`: `country_code <> 'IN' OR code ~ '^[0-9]{2}$'` |
| name | varchar(100) | No | | |
| intra_state_component | varchar(10) | No | `'SGST'` | `ck_tax_regions_component`: `SGST` / `UTGST` |
| active | boolean | No | true | |

Seeded from `Tax/gst-state-codes.json` by an idempotent seeder (upsert on `country_code, code`; codes missing from the file are
set inactive, never deleted).

### 5.3 `tax_registrations` (new)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` (company) |
| unit_id | uuid | No | | FK → `organizations` (company or unit) |
| gstin | varchar(15) | No | | Sensitive; same format check as `parties` (`ck_tax_registrations_gstin_format`) |
| region_id | uuid | No | | FK → `tax_regions` |
| registration_type | varchar(20) | No | `'Regular'` | `ck_tax_registrations_type`: `Regular` / `Composition` |
| legal_name | varchar(200) | No | | |
| trade_name | varchar(200) | Yes | | |
| effective_from | date | No | | |
| effective_to | date | Yes | | `ck_tax_registrations_dates`: `effective_to IS NULL OR effective_to >= effective_from` |
| active | boolean | No | true | |

Constraints and indexes:
- `ex_tax_registrations_no_overlap` EXCLUDE USING gist (`unit_id` WITH =, `daterange(effective_from, coalesce(effective_to, 'infinity'), '[]')` WITH &&) WHERE (`active`) – needs `btree_gist`, already used by `ex_financial_years_no_overlap` (2A); the migration still runs `CREATE EXTENSION IF NOT EXISTS btree_gist`
- `ux_tax_registrations_gstin_active` (`organization_id`, `gstin`) UNIQUE WHERE `active`
- `ix_tax_registrations_organization_id_unit_id`

The region must match the GSTIN's first two digits. Because that needs the region code, it is an application rule (`TaxConfiguration.md` §1.2).
Resolution "nearest ancestor with a registration" joins `organizations.path` (`ix_organizations_path`).

### 5.4 `tax_codes` (new)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| code | varchar(30) | No | | `ux_tax_codes_code_ci` UNIQUE (`organization_id`, `lower(code)`) |
| name | varchar(100) | No | | |
| kind | varchar(10) | No | | `ck_tax_codes_kind`: `Goods` / `Service` |
| treatment | varchar(10) | No | `'Taxable'` | `ck_tax_codes_treatment`: `Taxable` / `Exempt` / `NilRated` / `NonGst` |
| active | boolean | No | true | |

### 5.5 `tax_rate_versions` (new, append-mostly)
Creation pair only.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| tax_code_id | uuid | No | | FK → `tax_codes` |
| effective_from | date | No | | `ux_tax_rate_versions_code_date` UNIQUE (`tax_code_id`, `effective_from`) |
| rate_percent | numeric(7,4) | No | | `ck_tax_rate_versions_rate`: `rate_percent BETWEEN 0 AND 100` |
| cess_percent | numeric(7,4) | Yes | | `ck_tax_rate_versions_cess`: `cess_percent IS NULL OR cess_percent BETWEEN 0 AND 100` |
| created_at, created_by | | No | | |

"Rate 0 for non-taxable treatments" is checked by the application (the treatment lives on the parent).
Lookup "version in force on a date": `ix_tax_rate_versions_code_date` serves
`WHERE tax_code_id = @id AND effective_from <= @date ORDER BY effective_from DESC LIMIT 1`.

Trigger `tax_rate_versions_guard` (function `acctcfg.guard_tax_rate_version()`): UPDATE / DELETE refused when
`OLD.effective_from <= current_date` → `P0001` → 409 `tax.rate_in_effect`. The application checks the same rule first with the
**company's local date**. The trigger uses the database date (UTC) as the backstop, which is up to one day behind India's date
between 00:00 and 05:30 IST, so the application check is the binding one.

### 5.6 `hsn_codes` (new)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| code | varchar(8) | No | | `ux_hsn_codes_code` UNIQUE (`organization_id`, `code`); `ck_hsn_codes_code`: `code ~ '^[0-9]{4,8}$'` |
| kind | varchar(3) | No | | `ck_hsn_codes_kind`: `kind IN ('HSN','SAC') AND (kind <> 'SAC' OR code LIKE '99%')` |
| description | varchar(300) | No | | |
| default_tax_code_id | uuid | No | | FK → `tax_codes` |
| active | boolean | No | true | |

The kind match (HSN ↔ Goods, SAC ↔ Service) is an application rule (`tax.hsn_kind_mismatch`).

### 5.7 Migrations (Accounting Configuration)

| Checkpoint | Migration | Content |
|---|---|---|
| C2 | `TaxConfiguration` | `btree_gist` (if missing), §5.2–§5.6 tables, checks, exclusion constraint, partial unique indexes, `tax_rate_versions_guard` |
| C2 | seeders | tax regions from `Tax/gst-state-codes.json`; per-company template copy happens at run time (`apply-template` / first use), not in the migration |

---

## 6. No schema change in Sprint 17

- **Configuration:** new settings through the catalogues (`parties.code.mode`, `numbering.party.customer.format`,
  `numbering.party.supplier.format`, `parties.gstin.required-for-registered`, `parties.kyc.independent-verification`,
  `tax.rounding.level`).
- **Identity:** service client `nexora-party` in `ServiceTokens:Clients` (configuration + user secret).
- **User Administration:** permission catalogue registered by Party at start-up; menu seed adds *Masters* (data seed, existing tables).
- **Reporting:** no change. `parties` projection keeps consuming `PartyCreated/Updated/StatusChangedV1` (new publisher).

---

## 7. Data volume and performance notes

- `parties`: a jewellery business has thousands to low tens of thousands of customers (many retail buyers). The trigram index
  keeps type-ahead search under ~10 ms at 100k rows. Lists use the type / active index with keyset paging.
- `PartyLookup.GetMany` reads by PK in one query (`id = ANY(@ids)`) with the terms and default accounts joined.
- Migration export / import pages by id (500 per page); a company with 10k parties migrates in a few seconds and runs once.
- `tax_rate_versions` and `tax_codes` are tiny and cached in Redis per company (`tax:{org}:codes`, invalidated by
  `TaxCodeChangedV1`). `Resolve` makes no database round trip on a cache hit, except for the registration, which is also cached
  (`tax:{org}:reg:{unit}`).

---

## 8. `nexora_inventory` (schema `inventory`) – Sprint 18, C3 (approved 2026-12-18)

Business meaning: `InventoryMasters.md`, `BoardRates.md`. Stock tables (`stock_pieces`, `metal_lots`, `stock_movements`,
`stock_reservations`, valuation) are added with `StockManagement.md` (C4).

### 8.1 Entity relationships

```mermaid
erDiagram
    organizations ||--o{ metals : owns
    metals ||--o{ purities : has
    metals ||--o{ item_categories : defaults
    purities ||--o{ item_categories : defaults
    item_categories ||--o{ designs : groups
    organizations ||--o{ design_code_sequences : numbers
    organizations ||--o{ warehouses : "unit holds"
    warehouses ||--o{ locations : has
    purities ||--o{ board_rates : priced
    board_rates ||--o{ board_rates : "basis of"
    board_rates ||--o{ rate_locks : locked
```

### 8.2 `organizations` (projection), messaging tables
Same as every service (`Phase2A_Database_Design.md` §2.4; `path` used for the unit check and branch scope). Wolverine outbox /
inbox in schema `wolverine`, `processed_events` for idempotent consumers.

### 8.3 `metals`, `purities`
+ audit, `xmin`.

| Table.column | Type | Null | Default | Notes |
|---|---|---|---|---|
| metals.id | uuid | No | | PK |
| metals.organization_id | uuid | No | | FK → `organizations` |
| metals.code | varchar(30) | No | | `ux_metals_code_ci` UNIQUE (`organization_id`, `lower(code)`) |
| metals.name | varchar(100) | No | | |
| metals.weight_unit | varchar(10) | No | `'g'` | `ck_metals_weight_unit`: `g` |
| metals.active | boolean | No | true | |
| purities.id | uuid | No | | PK |
| purities.organization_id | uuid | No | | FK → `organizations` |
| purities.metal_id | uuid | No | | FK → `metals` |
| purities.code | varchar(30) | No | | `ux_purities_code_ci` UNIQUE (`metal_id`, `lower(code)`) |
| purities.name | varchar(100) | No | | |
| purities.purity_percent | numeric(7,4) | No | | `ck_purities_percent`: `> 0 AND <= 100` |
| purities.is_rate_basis | boolean | No | false | `ux_purities_basis` UNIQUE (`metal_id`) WHERE `is_rate_basis AND active` |
| purities.rate_mode | varchar(10) | No | `'Derived'` | `ck_purities_rate_mode`: `Derived` / `Manual`; `ck_purities_basis_derived`: `NOT is_rate_basis OR rate_mode = 'Derived'` |
| purities.sort_order | integer | No | 0 | |
| purities.active | boolean | No | true | |

### 8.4 `item_categories`
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| code | varchar(30) | No | | `ux_item_categories_code_ci` UNIQUE (`organization_id`, `lower(code)`) |
| name | varchar(100) | No | | |
| kind | varchar(10) | No | | `ck_item_categories_kind`: `Jewellery` / `Metal` / `Stone` / `Service` |
| metal_id | uuid | Yes | | FK → `metals`; `ck_item_categories_metal`: (`kind IN ('Jewellery','Metal')`) = (`metal_id IS NOT NULL AND purity_id IS NOT NULL`) |
| purity_id | uuid | Yes | | FK → `purities` (same metal: application rule) |
| making_basis | varchar(15) | No | `'PerGram'` | `ck_item_categories_making_basis`: `PerGram` / `Fixed` / `PercentOfMetal` |
| making_value | numeric(19,4) | No | 0 | `ck_item_categories_making`: `>= 0 AND (making_basis <> 'PercentOfMetal' OR making_value <= 100)` |
| wastage_percent | numeric(7,4) | No | 0 | `ck_item_categories_wastage`: `BETWEEN 0 AND 100` |
| hallmark_charge | numeric(19,4) | No | 0 | `ck_item_categories_hallmark`: `>= 0` |
| huid_required | boolean | No | false | `ck_item_categories_huid`: `NOT huid_required OR kind = 'Jewellery'` |
| hsn_code | varchar(8) | Yes | | `ck_item_categories_hsn`: `hsn_code IS NULL OR hsn_code ~ '^[0-9]{4,8}$'`; logical reference to `acctcfg.hsn_codes` |
| tax_code_id | uuid | Yes | | logical reference to `acctcfg.tax_codes` |
| sort_order | integer | No | 0 | |
| active | boolean | No | true | |

`ix_item_categories_organization_id_active`.

### 8.5 `designs`, `design_code_sequences`
+ audit, `xmin` (designs).

| Table.column | Type | Null | Default | Notes |
|---|---|---|---|---|
| designs.id | uuid | No | | PK |
| designs.organization_id | uuid | No | | FK → `organizations` |
| designs.code | varchar(30) | No | | `ux_designs_code_ci` UNIQUE (`organization_id`, `lower(code)`) |
| designs.name | varchar(100) | No | | trigram index `ix_designs_search` (`code \|\| ' ' \|\| name` gin_trgm_ops) for the type-ahead, as `parties` |
| designs.category_id | uuid | No | | FK → `item_categories` |
| designs.est_net_weight_min / max | numeric(12,3) | Yes | | `ck_designs_weights`: both ≥ 0 and `max >= min` when both set |
| designs.making_value | numeric(19,4) | Yes | | `>= 0` |
| designs.wastage_percent | numeric(7,4) | Yes | | `BETWEEN 0 AND 100` |
| designs.notes | varchar(500) | Yes | | |
| designs.active | boolean | No | true | |
| design_code_sequences.organization_id | uuid | No | | PK, FK → `organizations` |
| design_code_sequences.next_value | bigint | No | 1 | row lock (`SELECT … FOR UPDATE`), read without EF composition (C1 F4 lesson) |

### 8.6 `warehouses`, `locations`
+ audit, `xmin`.

| Table.column | Type | Null | Default | Notes |
|---|---|---|---|---|
| warehouses.id | uuid | No | | PK |
| warehouses.organization_id | uuid | No | | FK → `organizations` |
| warehouses.unit_id | uuid | No | | FK → `organizations`; `ix_warehouses_unit_id` |
| warehouses.code | varchar(30) | No | | `ux_warehouses_code_ci` UNIQUE (`organization_id`, `lower(code)`) |
| warehouses.name | varchar(100) | No | | |
| warehouses.active | boolean | No | true | |
| locations.id | uuid | No | | PK |
| locations.organization_id | uuid | No | | FK → `organizations` |
| locations.warehouse_id | uuid | No | | FK → `warehouses` |
| locations.unit_id | uuid | No | | copied from the warehouse (scope filter); `ix_locations_unit_id` |
| locations.code | varchar(30) | No | | `ux_locations_code_ci` UNIQUE (`warehouse_id`, `lower(code)`) |
| locations.name | varchar(100) | No | | |
| locations.type | varchar(10) | No | | `ck_locations_type`: `Showroom` / `Counter` / `Safe` / `Karigar` / `InTransit` / `Melting`; `ck_locations_party`: (`type = 'Karigar'`) = (`party_id IS NOT NULL`) |
| locations.party_id | uuid | Yes | | logical reference to `party.parties`; `ux_locations_karigar` UNIQUE (`warehouse_id`, `party_id`) WHERE `active AND type = 'Karigar'` |
| locations.active | boolean | No | true | `ux_locations_transit` UNIQUE (`warehouse_id`) WHERE `type = 'InTransit'` |

### 8.7 `board_rates` (append-only)
Creation pair only (`created_at`, `created_by`); no `xmin` concurrency (rows never change except the status column once).

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| metal_id | uuid | No | | FK → `metals` |
| purity_id | uuid | No | | FK → `purities` |
| rate_per_gram | numeric(19,4) | No | | `ck_board_rates_rate`: `> 0` |
| rate_date | date | No | | company local date of `effective_at` (computed by the application from `general.time-zone`) |
| effective_at | timestamptz | No | | |
| source | varchar(10) | No | | `ck_board_rates_source`: `Manual` / `Derived`; `ck_board_rates_basis`: (`source = 'Derived'`) = (`basis_rate_id IS NOT NULL`) |
| basis_rate_id | uuid | Yes | | FK → `board_rates` |
| entry_id | uuid | No | | rows entered together |
| status | varchar(20) | No | `'Active'` | `ck_board_rates_status`: `PendingApproval` / `Active` / `Rejected` |
| approval_submission_id | uuid | Yes | | |
| approved_by | varchar(100) | Yes | | |
| approved_at | timestamptz | Yes | | |
| note | varchar(300) | Yes | | |
| created_at, created_by | | No | | |

Indexes:
- `ix_board_rates_lookup` (`organization_id`, `purity_id`, `rate_date`, `effective_at` DESC) WHERE `status = 'Active'` – serves
  "in force at *t*": `WHERE organization_id = @org AND purity_id = @p AND rate_date = @d AND effective_at <= @t ORDER BY effective_at DESC LIMIT 1`.
- `ix_board_rates_history` (`organization_id`, `metal_id`, `rate_date`).
- `ix_board_rates_entry_id`, `ix_board_rates_approval_submission_id`.

Trigger `board_rates_guard` (function `inventory.guard_board_rate()`): DELETE refused; UPDATE refused unless only `status`,
`approved_by`, `approved_at` change and `OLD.status = 'PendingApproval'` → `P0001` `record_immutable: …` → 409.

### 8.8 `rate_locks` (immutable)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| metal_id, purity_id | uuid | No | | FK → `metals`, `purities` |
| board_rate_id | uuid | No | | FK → `board_rates` |
| rate_per_gram | numeric(19,4) | No | | copied |
| locked_at | timestamptz | No | | |
| owner_type | varchar(50) | No | | |
| owner_id | uuid | No | | `ux_rate_locks_owner` UNIQUE (`owner_type`, `owner_id`, `purity_id`) – idempotent `LockRate` |
| created_at, created_by | | No | | |

Trigger `rate_locks_guard` (function `inventory.guard_rate_lock()`): UPDATE / DELETE refused → `P0001` `record_immutable`.

### 8.9 Runtime role `nexora_inventory_app` (grants added by the migrations)
SELECT, INSERT, UPDATE on every table; DELETE only on `wolverine` tables and `processed_events`; no TRUNCATE. `board_rates` and
`rate_locks` changes are limited by their triggers. Created by `setup-postgres.ps1` (idempotent), password from
`configure-secrets.ps1`.

### 8.10 Migrations (Inventory, run as owner)

| Checkpoint | Migration | Content |
|---|---|---|
| C3 | `Initial` | `pg_trgm` (if missing), §8.2–§8.8 tables, checks, indexes, guard functions and triggers, grants |
| C3 | seeders | none per company at start-up; `apply-template` copies `Inventory/inventory-template-in.json` on request |

## 9. Other database changes in Sprint 18 (C3)

| Database | Change |
|---|---|
| `nexora_acct_config` / `acctcfg` | New `tax_code_usages` (`category_id` uuid PK, `organization_id` uuid NOT NULL FK → `organizations`, `hsn_code` varchar(8) NULL, `tax_code_id` uuid NULL, `active` boolean NOT NULL, `occurred_at` timestamptz NOT NULL – last event wins); `ix_tax_code_usages_org_hsn` (`organization_id`, `hsn_code`) WHERE `active`, `ix_tax_code_usages_org_code` (`organization_id`, `tax_code_id`) WHERE `active`. Fed by `ItemCategoryChangedV1` (`InventoryMasters.md` §1.6). Migration `TaxCodeUsages` |
| Configuration, Identity, User Administration, Workflow | No schema change: settings and permissions through the catalogues; client `nexora-inventory` (configuration); menu seed rows; `Workflow:TransactionTypes` gains `inventory.board-rate` (configuration) |

## 10. `nexora_inventory` (schema `inventory`) – stock, Sprint 18, C4 (approved 2026-12-18)

Business meaning: `StockManagement.md`. Migration `Stock` (run as owner). All new tables carry `organization_id` FK →
`organizations`; branch-scoped tables carry `unit_id` FK → `organizations` (`IUnitScoped`).

### 10.1 Entity relationships

```mermaid
erDiagram
    stock_documents ||--o{ stock_document_lines : has
    stock_documents ||--o{ stock_movements : posts
    stock_documents ||--o{ stock_accounting_events : publishes
    stock_documents ||--o{ stock_pieces : creates
    stock_documents ||--o{ stock_lots : creates
    stock_lots ||--o{ stock_pieces : "tagged into"
    stock_pieces ||--o{ stock_movements : moves
    stock_lots ||--o{ stock_movements : moves
    stock_pieces ||--o{ stock_reservations : reserved
    locations ||--o{ stock_pieces : holds
    locations ||--o{ stock_lots : holds
    metals ||--|| metal_cost_pools : "valued by"
    organizations ||--o{ stock_document_sequences : numbers
    organizations ||--o{ stock_code_sequences : "tags / lots"
```

### 10.2 `stock_documents`, `stock_document_lines`
+ audit, `xmin` (documents).

| Table.column | Type | Null | Default | Notes |
|---|---|---|---|---|
| stock_documents.id | uuid | No | | PK |
| .organization_id, .unit_id | uuid | No | | `ix_stock_documents_unit_id` |
| .document_type | varchar(20) | No | | `ck_stock_documents_type`: `Receipt` / `Tagging` / `Transfer` / `Adjustment` / `Melt` / `Count` |
| .number | varchar(40) | Yes | | `ux_stock_documents_number` UNIQUE (`organization_id`, `document_type`, `number`) WHERE `number IS NOT NULL` |
| .draft_ref | varchar(40) | No | | `DRAFT-` + id prefix |
| .document_date | date | No | | |
| .status | varchar(20) | No | `'Draft'` | `ck_stock_documents_status`: `Draft` / `Submitted` / `Posted` / `Dispatched` / `Received` / `Rejected` / `Cancelled` / `Open` / `Closed` |
| .reason, .note | varchar(300) | Yes | | |
| .target_unit_id, .target_location_id | uuid | Yes | | transfers; `ix_stock_documents_target_unit_id` (target branch sees dispatched transfers) |
| .source_location_id | uuid | Yes | | transfers, counts (`count` location); `ux_stock_documents_open_count` UNIQUE (`source_location_id`) WHERE `document_type = 'Count' AND status = 'Open'` |
| .source_lot_id | uuid | Yes | | tagging; FK → `stock_lots` |
| .source_count_id | uuid | Yes | | adjustment from a count; FK → `stock_documents` |
| .total_value | numeric(19,4) | No | 0 | `>= 0` |
| .approval_submission_id | uuid | Yes | | `ix_stock_documents_approval_submission_id` |
| .approved_by, .received_by, .posted_by | varchar(100) | Yes | | |
| .approved_at, .posted_at, .dispatched_at, .received_at | timestamptz | Yes | | |
| .rejection_reason | varchar(300) | Yes | | |
| .accounting_status | varchar(15) | No | `'NotRequired'` | `ck_stock_documents_accounting`: `NotRequired` / `Pending` / `Posted` / `Failed` |
| stock_document_lines.id | uuid | No | | PK |
| .document_id | uuid | No | | FK → `stock_documents`; `ux_stock_document_lines_no` UNIQUE (`document_id`, `line_no`) |
| .line_no | integer | No | | `> 0` |
| .direction | varchar(3) | No | | `In` / `Out` |
| .piece_id, .lot_id | uuid | Yes | | FK → `stock_pieces` / `stock_lots` (set at posting for created rows) |
| .category_id, .design_id, .metal_id, .purity_id | uuid | Yes | | FK → masters |
| .description | varchar(200) | Yes | | |
| .stone_details | varchar(300) | Yes | | |
| .purity_percent | numeric(7,4) | Yes | | `> 0 AND <= 100` |
| .gross_weight, .stone_weight, .net_weight, .fine_weight, .counted_gross_weight | numeric(12,3) | Yes | | `>= 0` |
| .counted_found | boolean | Yes | | counts |
| .huid | varchar(6) | Yes | | `^[A-Z0-9]{6}$` |
| .cost_metal, .cost_making, .cost_stone, .cost_hallmark, .cost_value | numeric(19,4) | Yes | | `>= 0` |
| .location_id | uuid | Yes | | FK → `locations` |

Trigger `stock_documents_guard` (function `inventory.guard_stock_document()`): DELETE refused; when `OLD.status` is `Posted`,
`Received`, `Closed`, `Rejected` or `Cancelled`, UPDATE may change only `accounting_status` and `modified_*`; `Dispatched` may change
to `Received` with the receipt columns → `P0001` `record_immutable` otherwise. Trigger `stock_document_lines_guard`: UPDATE /
DELETE refused once the document is not `Draft` / `Open` / `Submitted` (`piece_id` / `lot_id` / `cost_*` may still be set while
`Submitted` → posted in the same transaction).

### 10.3 `stock_pieces`
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id, unit_id | uuid | No | | |
| tag_no | varchar(30) | No | | `ux_stock_pieces_tag_ci` UNIQUE (`organization_id`, `lower(tag_no)`); `ck_stock_pieces_tag`: `^[A-Za-z0-9-]{1,30}$` |
| category_id, metal_id, purity_id | uuid | No | | FK → masters |
| design_id | uuid | Yes | | FK → `designs` |
| description | varchar(200) | No | | trigram index `ix_stock_pieces_search` (`tag_no \|\| ' ' \|\| description`) |
| purity_percent | numeric(7,4) | No | | `> 0 AND <= 100` |
| gross_weight, stone_weight, net_weight, fine_weight | numeric(12,3) | No | stone 0 | `ck_stock_pieces_weights`: `gross_weight > 0 AND stone_weight >= 0 AND net_weight > 0 AND net_weight = gross_weight - stone_weight AND fine_weight > 0` |
| stone_details | varchar(300) | Yes | | |
| huid | varchar(6) | Yes | | `ck_stock_pieces_huid`: `huid ~ '^[A-Z0-9]{6}$'`; `ux_stock_pieces_huid` UNIQUE (`organization_id`, `huid`) WHERE `huid IS NOT NULL` |
| hallmarked_on | date | Yes | | |
| location_id | uuid | No | | FK → `locations`; `ix_stock_pieces_location_status` (`location_id`, `status`) |
| status | varchar(20) | No | `'InStock'` | `ck_stock_pieces_status`: `InStock` / `Reserved` / `InTransit` / `OnApproval` / `WithKarigar` / `Sold` / `Melted` / `WrittenOff` / `ReturnedToSupplier` (C6b; length 15 → 20, migration `PieceStatusLength`) |
| cost_metal, cost_making, cost_stone, cost_hallmark, cost_total | numeric(19,4) | No | 0 | `ck_stock_pieces_cost`: all `>= 0` and `cost_total = cost_metal + cost_making + cost_stone + cost_hallmark` |
| source_document_id | uuid | No | | FK → `stock_documents` |
| source_lot_id | uuid | Yes | | FK → `stock_lots` |

`ix_stock_pieces_unit_status` (`unit_id`, `status`), `ix_stock_pieces_category_id`, `ix_stock_pieces_purity_id`.
Trigger `stock_pieces_guard`: DELETE refused; UPDATE of the weight, purity, category, metal, cost or source columns refused →
`P0001` `record_immutable` (status, location, HUID and hallmark date change through the application).

### 10.4 `stock_lots`, `metal_cost_pools`
+ audit, `xmin` (both).

| Table.column | Type | Null | Default | Notes |
|---|---|---|---|---|
| stock_lots.id | uuid | No | | PK |
| .organization_id, .unit_id | uuid | No | | |
| .lot_no | varchar(30) | No | | `ux_stock_lots_no_ci` UNIQUE (`organization_id`, `lower(lot_no)`) |
| .category_id, .metal_id, .purity_id | uuid | No | | FK → masters |
| .purity_percent | numeric(7,4) | No | | `> 0 AND <= 100` |
| .valuation | varchar(10) | No | | `Average` / `Specific` |
| .gross_weight, .fine_weight | numeric(12,3) | No | | `> 0` |
| .open_gross_weight, .open_fine_weight | numeric(12,3) | No | | `ck_stock_lots_open`: `0 <= open_gross_weight <= gross_weight AND 0 <= open_fine_weight <= fine_weight` |
| .cost_received, .open_cost | numeric(19,4) | No | 0 | `ck_stock_lots_cost`: `>= 0`, `open_cost <= cost_received`, `valuation = 'Specific' OR (cost_received = 0 AND open_cost = 0)` |
| .location_id | uuid | No | | FK → `locations`; `ix_stock_lots_location_status` |
| .status | varchar(10) | No | `'Open'` | `Open` / `Closed`; `ck_stock_lots_closed`: `status = 'Open' OR open_fine_weight = 0` |
| .source_document_id | uuid | No | | FK → `stock_documents` |
| metal_cost_pools.organization_id, .metal_id | uuid | No | | PK (`organization_id`, `metal_id`); FK → `metals` |
| .fine_weight | numeric(14,3) | No | 0 | `>= 0` |
| .value | numeric(19,4) | No | 0 | `>= 0`; `ck_metal_cost_pools_empty`: `fine_weight > 0 OR value = 0` |

Trigger `stock_lots_guard`: DELETE refused; UPDATE of anything but the open columns, `status`, `location_id` and `modified_*`
refused. Pools are read with `SELECT … FOR UPDATE` (no EF composition, C1 F4 lesson).

### 10.5 `stock_movements` (append-only)
Creation pair only (`created_at`, `created_by`); no `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id, unit_id | uuid | No | | |
| document_id | uuid | No | | FK → `stock_documents`; `ix_stock_movements_document_id` |
| document_type | varchar(20) | No | | |
| document_number | varchar(40) | No | | |
| line_no | integer | No | | |
| movement_type | varchar(20) | No | | `ck_stock_movements_type`: the 17 types of `StockManagement.md` §1.4 |
| piece_id, lot_id | uuid | Yes | | FK; `ck_stock_movements_item`: exactly one set; `ix_stock_movements_piece_id`, `ix_stock_movements_lot_id` |
| from_location_id, to_location_id | uuid | Yes | | FK → `locations`; `ck_stock_movements_locations`: at least one set and they differ |
| pieces | smallint | No | | `ck_stock_movements_pieces`: (`piece_id IS NOT NULL`) = (`pieces = 1`), else 0 |
| gross_weight, net_weight, fine_weight | numeric(12,3) | No | | `>= 0`, `fine_weight > 0` |
| cost_value | numeric(19,4) | No | | `>= 0` |
| business_date | date | No | | `ix_stock_movements_org_date` (`organization_id`, `business_date`) |
| occurred_at | timestamptz | No | | |
| source_event_id | uuid | Yes | | C5+: `ux_stock_movements_source_event` UNIQUE (`source_event_id`, `line_no`) WHERE `source_event_id IS NOT NULL` |
| created_at, created_by | | No | | |

Trigger `stock_movements_guard` (function `inventory.guard_stock_movement()`): UPDATE / DELETE refused → `P0001` `record_immutable`.

### 10.6 `stock_reservations`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | |
| piece_id | uuid | No | | FK → `stock_pieces`; `ux_stock_reservations_active` UNIQUE (`piece_id`) WHERE `released_at IS NULL` |
| owner_type | varchar(50) | No | | `ix_stock_reservations_owner` (`owner_type`, `owner_id`) WHERE `released_at IS NULL` |
| owner_id | uuid | No | | |
| reserved_at | timestamptz | No | | |
| expires_at | timestamptz | Yes | | `ix_stock_reservations_expiry` (`expires_at`) WHERE `released_at IS NULL AND expires_at IS NOT NULL` |
| released_at | timestamptz | Yes | | |
| release_reason | varchar(10) | Yes | | `Owner` / `Expired` / `Issued`; `ck_stock_reservations_release`: (`released_at IS NULL`) = (`release_reason IS NULL`) |
| created_by | varchar(100) | No | | |

Trigger `stock_reservations_guard`: DELETE refused; UPDATE only from active to released.

### 10.7 Sequences and accounting events

| Table.column | Type | Null | Default | Notes |
|---|---|---|---|---|
| stock_document_sequences.organization_id | uuid | No | | PK part |
| .document_type | varchar(20) | No | | PK part |
| .scope_unit_id | uuid | No | | PK part (the branch when the format holds `{BRANCH}`, else the company id) |
| .year_id | uuid | No | | PK part (financial year from `PeriodService`) |
| .next_value | bigint | No | 1 | row lock inside the posting transaction → gapless (D11) |
| stock_code_sequences.organization_id, .unit_id, .kind | uuid / uuid / varchar(5) | No | | PK; kind `Tag` / `Lot` |
| .next_value | bigint | No | 1 | row lock inside the posting transaction |
| stock_accounting_events.event_id | uuid | No | | PK (= `SourceEventId` of the accounting event) |
| .document_id | uuid | No | | FK → `stock_documents`; `ix_stock_accounting_events_document_id` |
| .event_code | varchar(60) | No | | |
| .status | varchar(10) | No | `'Pending'` | `Pending` / `Posted` / `Failed` |
| .journal_id, .journal_number | uuid / varchar(40) | Yes | | |
| .reason_code, .message | varchar(60) / varchar(500) | Yes | | |
| .published_at, .answered_at | timestamptz | No / Yes | | |

### 10.8 Runtime role `nexora_inventory_app`
SELECT, INSERT, UPDATE on the new tables; no DELETE, no TRUNCATE. The guard triggers limit the updates (ST-04 checks them with
direct SQL as the runtime role).

### 10.9 Migrations (Inventory, run as owner)

| Checkpoint | Migration | Content |
|---|---|---|
| C4 | `Stock` | §10.2–§10.7 tables, checks, indexes, guard functions and triggers, grants |

## 11. Other database changes in Sprint 18 (C4)

| Database | Change |
|---|---|
| `nexora_acct_config` / `acctcfg` | `accounting_event_mappings` gains `item_category varchar(30) NULL` (condition, compared ignoring case); the application's "same slot" rule (`AccountingEventMapping.SameSlot`, no database index today) includes it; specificity adds 8 for an item category (stored values of existing rows unchanged, all have no item category). Event catalogue rows `STOCK_ADJUSTMENT_POSTED` v1 and `METAL_LOSS_POSTED` v1 loaded from `accounting-events.json` (data). Migration `MappingItemCategory` |
| `nexora_acct_engine` / `engine` | No schema change: posting-exception payloads are JSON; payloads with category lines are stored as they arrive and older payloads stay readable |
| Configuration, Identity, User Administration, Workflow | No schema change: new settings and permissions through the catalogues; `nexora-inventory` gains `accounts.year.view` (configuration); seven menu seed rows; `Workflow:TransactionTypes` gains `inventory.adjustment` and `inventory.melt` (configuration) |

## 12. `nexora_purchasing` (schema `purchasing`) – Sprint 19, C5 (approved 2026-12-19)

Business meaning: `SupplierBills.md`. New database and runtime role created by `tools/local-dev/setup-postgres.ps1` (user action);
migration `Initial` (run as owner). Tables carry `organization_id` FK → `organizations`; bills carry `unit_id` FK → `organizations`
(`IUnitScoped`). Party, Inventory and Accounting Configuration ids are logical references (no FK across databases).

### 12.1 Entity relationships

```mermaid
erDiagram
    organizations ||--o{ purchase_bills : "company / branch"
    purchase_bills ||--o{ purchase_bill_lines : has
    purchase_bills ||--o{ purchase_accounting_events : publishes
    organizations ||--o{ purchase_bill_sequences : numbers
```

### 12.2 `organizations` (projection), messaging tables
As Inventory §8.2: `organizations` (id, parent, path, code, name, kind, active) from `OrganizationCreated/Updated/StatusChangedV1`
with back-fill; Wolverine outbox / inbox / dead-letter tables in schema `purchasing` (created by the template).

### 12.3 `purchase_bills`
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id, unit_id | uuid | No | | `ix_purchase_bills_unit_id`; `ix_purchase_bills_org_date` (`organization_id`, `bill_date` DESC) |
| party_id | uuid | No | | `ix_purchase_bills_party_id` (Party id) |
| party_name | varchar(200) | No | | name at the last save |
| party_code | varchar(30) | No | | |
| party_gstin | varchar(15) | Yes | | snapshot at posting (masked in reads without `parties.taxid.reveal`) |
| party_state_code | varchar(2) | Yes | | snapshot |
| party_registration_type | varchar(20) | Yes | | snapshot |
| party_address | varchar(600) | Yes | | snapshot (billing address, one text) |
| supplier_bill_no | varchar(40) | No | | as typed |
| supplier_bill_key | varchar(40) | No | | upper case, spaces removed; `ux_purchase_bills_supplier_no` UNIQUE (`organization_id`, `party_id`, `year_id`, `supplier_bill_key`) WHERE `status NOT IN ('Cancelled','Rejected')` |
| bill_date, due_date | date | No | | `ck_purchase_bills_due`: `due_date >= bill_date` |
| year_id | uuid | No | | financial year (`PeriodService`) |
| number | varchar(40) | Yes | | `ux_purchase_bills_number` UNIQUE (`organization_id`, `number`) WHERE `number IS NOT NULL` |
| draft_ref | varchar(40) | No | | `DRAFT-` + id prefix |
| status | varchar(15) | No | `'Draft'` | `ck_purchase_bills_status`: `Draft` / `Submitted` / `Posted` / `Rejected` / `Cancelled` |
| location_id | uuid | Yes | | receiving location (Inventory) |
| inter_state | boolean | No | false | |
| tax_treatment | varchar(15) | No | `'Charged'` | `Charged` / `NotCharged` |
| taxable_amount, tax_amount, total_amount | numeric(19,4) | No | 0 | `>= 0` |
| round_off | numeric(19,4) | No | 0 | limit checked by the application (setting) |
| tax_overridden | boolean | No | false | |
| rate_version_ids | uuid[] | No | `'{}'` | |
| attachment_count | integer | No | 0 | `>= 0` |
| note | varchar(500) | Yes | | |
| approval_type | varchar(40) | Yes | | `purchasing.bill` / `purchasing.bill.tax-override` |
| approval_submission_id | uuid | Yes | | `ix_purchase_bills_approval_submission_id` |
| approved_by, posted_by | varchar(100) | Yes | | |
| approved_at, posted_at | timestamptz | Yes | | |
| rejection_reason | varchar(300) | Yes | | |
| accounting_status | varchar(15) | No | `'NotRequired'` | `NotRequired` (draft) / `Pending` / `Posted` / `Failed` |
| journal_id | uuid | Yes | | |
| journal_number | varchar(40) | Yes | | |
| accounting_message | varchar(500) | Yes | | |
| stock_status | varchar(15) | No | `'NotRequired'` | `NotRequired` / `Pending` / `Received` |
| stock_document_id | uuid | Yes | | Inventory receipt |
| stock_document_number | varchar(40) | Yes | | |

Trigger `purchase_bills_guard` (function `purchasing.guard_purchase_bill()`): DELETE refused; when `OLD.status` is `Posted`,
`Rejected` or `Cancelled`, UPDATE may change only `accounting_status`, `journal_*`, `accounting_message`, `stock_*`,
`attachment_count` and `modified_*` → `P0001` `record_immutable` otherwise (mapped to 409).

### 12.4 `purchase_bill_lines`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| bill_id | uuid | No | | FK → `purchase_bills`; `ux_purchase_bill_lines_no` UNIQUE (`bill_id`, `line_no`) |
| line_no | integer | No | | `> 0` |
| line_kind | varchar(10) | No | | `ck_purchase_bill_lines_kind`: `Metal` / `Jewellery` / `Stone` / `Service` |
| category_id | uuid | No | | Inventory category |
| category_code | varchar(30) | No | | sent as the item category of the accounting line |
| metal_id, purity_id | uuid | Yes | | stock lines |
| purity_percent | numeric(7,4) | Yes | | `> 0 AND <= 100` |
| description | varchar(200) | No | | |
| gross_weight, stone_weight, net_weight, fine_weight | numeric(12,3) | Yes | | `>= 0`; `ck_purchase_bill_lines_stock`: stock lines (`Metal`, `Jewellery`) have `purity_id`, `purity_percent`, `gross_weight > 0`, `fine_weight > 0`; value lines have no weights |
| amount | numeric(19,4) | No | | `> 0` |
| hsn_code | varchar(10) | Yes | | |
| tax_code_id, default_tax_code_id | uuid | Yes | | Accounting Configuration |
| tax_code | varchar(20) | Yes | | |
| rate_version_id | uuid | Yes | | |
| tax_rate_percent | numeric(7,4) | Yes | | |
| cgst_amount, sgst_amount, utgst_amount, igst_amount, cess_amount, tax_amount | numeric(19,4) | No | 0 | `>= 0` |
| lot_id | uuid | Yes | | Inventory lot (from the receipt answer) |
| lot_number | varchar(40) | Yes | | |

Trigger `purchase_bill_lines_guard`: DELETE and UPDATE refused once the bill is not `Draft` / `Submitted`, except setting `lot_id` /
`lot_number` from null (receipt answer). Draft lines are replaced by the application on update (DELETE allowed only while the
bill is `Draft` – the runtime role holds DELETE on this table only, guarded by the trigger).

### 12.5 Sequences and accounting events

| Table.column | Type | Null | Default | Notes |
|---|---|---|---|---|
| purchase_bill_sequences.organization_id | uuid | No | | PK part |
| .scope_unit_id | uuid | No | | PK part (branch when the format holds `{BRANCH}`, else the company id) |
| .year_id | uuid | No | | PK part |
| .next_value | bigint | No | 1 | row lock inside the posting transaction → gapless (D11) |
| purchase_accounting_events.event_id | uuid | No | | PK (= `SourceEventId`) |
| .bill_id | uuid | No | | FK → `purchase_bills`; `ix_purchase_accounting_events_bill_id` |
| .event_code | varchar(60) | No | | `PURCHASE_BILL_POSTED` |
| .status | varchar(10) | No | `'Pending'` | `Pending` / `Posted` / `Failed` |
| .journal_id, .journal_number | uuid / varchar(40) | Yes | | |
| .reason_code, .message | varchar(60) / varchar(500) | Yes | | |
| .published_at, .answered_at | timestamptz | No / Yes | | |

### 12.6 Runtime role `nexora_purchasing_app`
SELECT, INSERT, UPDATE on every table; DELETE only on `purchase_bill_lines` (draft line replacement, guarded); no TRUNCATE.
PB-06 checks the guards with direct SQL as the runtime role.

### 12.7 Migrations (Purchasing, run as owner)

| Checkpoint | Migration | Content |
|---|---|---|
| C5 | `Initial` | §12.2–§12.5 tables, checks, indexes, guard functions and triggers, grants |

## 13. Other database changes in Sprint 19 (C5)

| Database | Change |
|---|---|
| `nexora_inventory` / `inventory` | `stock_documents` gains `source_module varchar(20) NULL`, `source_document_id uuid NULL`, `source_document_number varchar(40) NULL`; `ux_stock_documents_source` UNIQUE (`organization_id`, `source_module`, `source_document_id`) WHERE `source_document_id IS NOT NULL` (one receipt per bill); `stock_document_lines` gains `source_line_id uuid NULL` (bill line → lot in the answer). The guard trigger is unchanged (columns written at insert). Migration `StockSource` |
| `nexora_acct_config` / `acctcfg` | No schema change: catalogue row `PURCHASE_BILL_POSTED` v1 loaded from `accounting-events.json` (data) |
| `nexora_acct_engine` / `engine` | No schema change |
| `nexora_document` | No schema change: owner routing by owner-type prefix is configuration |
| Configuration, Identity, User Administration, Workflow | No schema change: settings and permissions through the catalogues; client `nexora-purchasing` (configuration); menu group *Purchasing* with *Supplier bills* (seed rows); `Workflow:TransactionTypes` gains `purchasing.bill` and `purchasing.bill.tax-override` (configuration) |
| PostgreSQL server | New database `nexora_purchasing`, owner and runtime role `nexora_purchasing_app` (`setup-postgres.ps1`, user action) |

## 14. `nexora_purchasing` – supplier payments and purchase returns – Sprint 19, C6 (approved 2026-12-19)

Business meaning: `SupplierPayments.md` (C6a) and `SupplierBills.md` §2 (C6b). Conventions as §12 (money `numeric(19,4)`, weights
`numeric(12,3)`, audit + `xmin` on every header, `IUnitScoped` through `unit_id`).

### 14.1 Entity relationships

```mermaid
erDiagram
    supplier_payments ||--o{ supplier_payment_allocations : "settles"
    purchase_bills ||--o{ purchase_returns : "returned by"
    purchase_returns ||--o{ purchase_return_lines : "has"
    purchase_bill_lines ||--o{ purchase_return_lines : "returned as"
    purchase_bills ||--o{ purchase_accounting_events : "C5"
    supplier_payments ||--o{ purchase_accounting_events : "C6a"
    purchase_returns ||--o{ purchase_accounting_events : "C6b"
```

### 14.2 `supplier_payments` (C6a)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id, unit_id | uuid | No | | `ix_supplier_payments_unit_id`; `ix_supplier_payments_org_date` (`organization_id`, `payment_date` DESC) |
| party_id | uuid | No | | `ix_supplier_payments_party_date` (`organization_id`, `party_id`, `payment_date`) – also the cash-limit sum |
| party_name, party_code | varchar(200) / varchar(30) | No | | at the last save |
| payment_date | date | No | | |
| year_id | uuid | No | | |
| number | varchar(40) | Yes | | `ux_supplier_payments_number` UNIQUE (`organization_id`, `number`) WHERE `number IS NOT NULL` |
| draft_ref | varchar(40) | No | | |
| status | varchar(15) | No | `'Draft'` | `ck_supplier_payments_status`: `Draft` / `Submitted` / `Posted` / `Rejected` / `Cancelled` |
| mode | varchar(15) | No | | `ck_supplier_payments_mode`: `BankTransfer` / `Cheque` / `Cash` / `Upi` |
| bank_account_id | uuid | No | | Engine bank / cash account (logical reference) |
| bank_account_name | varchar(200) | No | | display; the number is never stored |
| bank_account_kind | varchar(10) | No | | `Bank` / `Cash`; `ck_supplier_payments_mode_kind`: `(mode = 'Cash') = (bank_account_kind = 'Cash')` |
| instrument_no | varchar(50) | Yes | | `ck_supplier_payments_cheque`: `mode <> 'Cheque' OR (instrument_no IS NOT NULL AND instrument_date IS NOT NULL)` |
| instrument_date | date | Yes | | |
| paid_amount | numeric(19,4) | No | 0 | money out (*Paying*), `>= 0` |
| discount_amount, allocated_amount, advance_amount | numeric(19,4) | No | 0 | `>= 0`; `ck_supplier_payments_totals`: `allocated_amount = paid_amount - advance_amount + discount_amount` and `paid_amount + discount_amount > 0` |
| note | varchar(500) | Yes | | |
| approval_submission_id | uuid | Yes | | `ix_supplier_payments_approval_submission_id` |
| approved_by, posted_by | varchar(100) | Yes | | |
| approved_at, posted_at | timestamptz | Yes | | |
| rejection_reason | varchar(300) | Yes | | |
| accounting_status | varchar(15) | No | `'NotRequired'` | as bills |
| journal_id, journal_number, accounting_message | uuid / varchar(40) / varchar(500) | Yes | | |

Trigger `supplier_payments_guard` (function `purchasing.guard_supplier_payment()`): as `guard_purchase_bill()` – DELETE refused; a
`Posted` / `Rejected` / `Cancelled` row may change only `accounting_status`, `journal_*`, `accounting_message`, `modified_*`.

### 14.3 `supplier_payment_allocations` (C6a)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| payment_id | uuid | No | | FK → `supplier_payments`; `ux_supplier_payment_allocations_ref` UNIQUE (`payment_id`, `document_ref`) |
| line_no | integer | No | | `> 0` |
| open_item_id | uuid | No | | Engine open item seen on the screen (information; the Engine resolves by ref) |
| document_ref | varchar(50) | No | | our bill number or another open item's ref |
| bill_id | uuid | Yes | | when the ref is a Purchasing bill (supplier bill no. for display) |
| document_date, due_date | date | No | | at the last save |
| outstanding_amount | numeric(19,4) | No | | at the last save / posting re-check, `> 0` |
| discount_amount | numeric(19,4) | No | 0 | `>= 0` |
| discount_overridden | boolean | No | false | |
| amount | numeric(19,4) | No | 0 | money allocated, `>= 0`; `ck_supplier_payment_allocations_amounts`: `amount + discount_amount > 0 AND amount + discount_amount <= outstanding_amount` |

Trigger: lines change only while the payment is `Draft` (as bill lines); DELETE granted for draft replacement only.

### 14.4 `purchase_returns` and `purchase_return_lines` (C6b)
`purchase_returns` + audit, `xmin`: `id`, `organization_id`, `unit_id` (= the bill's), `bill_id` (FK → `purchase_bills`,
`ix_purchase_returns_bill_id`), `bill_number varchar(40)`, `party_id`, `party_name`, `party_code`, party snapshot columns as bills (copied
from the bill), `return_date date` (`ck_purchase_returns_date` is checked by the application against the bill date), `year_id`,
`number varchar(40)` (`ux_purchase_returns_number`), `draft_ref`, `status` (as bills), `reason varchar(500) NOT NULL`, `inter_state`,
`tax_treatment`, `taxable_amount`, `tax_amount`, `round_off`, `total_amount` (`>= 0`), `stock_value numeric(19,4) NULL` (from Inventory),
approval / posting / rejection columns as bills, `accounting_status`, `journal_*`, `accounting_message`, `stock_status varchar(15)`
(`ck_purchase_returns_stock`: `NotRequired` / `Pending` / `Issued` / `Failed`), `stock_document_id`, `stock_document_number`,
`stock_message varchar(500)`. Guard as bills (posted rows: only accounting, stock and `modified_*` columns).

| `purchase_return_lines` column | Type | Null | Notes |
|---|---|---|---|
| id, return_id | uuid | No | PK; FK → `purchase_returns`; `ux_purchase_return_lines_no` (`return_id`, `line_no`) |
| bill_line_id | uuid | No | FK → `purchase_bill_lines`; `ix_purchase_return_lines_bill_line_id` (Σ returned per bill line) |
| line_no | integer | No | `> 0` |
| line_kind, category_id, category_code | varchar(10) / uuid / varchar(30) | No | copied from the bill line |
| lot_id | uuid | Yes | Inventory lot (lot return) |
| piece_ids | uuid[] | No | default `'{}'`; tagged pieces (piece return) |
| tag_numbers | varchar(40)[] | No | default `'{}'`; display |
| gross_weight, net_weight, fine_weight | numeric(12,3) | Yes | stock lines `> 0`, `net_weight <= gross_weight` (net = metal weight issued from the lot; added in C6b, as-built AB-C6b-1); value lines null (`ck_purchase_return_lines_stock`, and `lot_id IS NULL OR cardinality(piece_ids) = 0`) |
| amount | numeric(19,4) | No | `> 0` |
| cgst_amount, sgst_amount, utgst_amount, igst_amount, cess_amount, tax_amount | numeric(19,4) | No | `>= 0`, shares of the bill line |
| stock_value | numeric(19,4) | Yes | Inventory's value of the returned stock (answer) |

Line guard as bill lines (only `stock_value` may be set once after posting).

### 14.5 Sequences and accounting events (changed)

- `purchase_bill_sequences` is renamed **`document_sequences`** and gains `document_type varchar(20) NOT NULL DEFAULT 'PurchaseBill'`
  (`PurchaseBill` / `SupplierPayment` / `PurchaseReturn`); PK (`organization_id`, `document_type`, `scope_unit_id`, `year_id`). Existing
  rows keep their values (gapless continues).
- `purchase_accounting_events`: `bill_id` becomes NULL-able; new `payment_id uuid NULL` (FK → `supplier_payments`) and `return_id uuid NULL`
  (FK → `purchase_returns`), indexed; `ck_purchase_accounting_events_owner`: exactly one of the three is set; `event_code` adds
  `SUPPLIER_PAYMENT_MADE`, `PURCHASE_RETURN_POSTED`.

### 14.6 Runtime role and migrations
DELETE stays limited to draft line tables (`purchase_bill_lines`, `supplier_payment_allocations`, `purchase_return_lines`), guarded.

| Checkpoint | Migration | Content |
|---|---|---|
| C6a | `SupplierPayments` | §14.2, §14.3, §14.5 (sequence rename, accounting-event owner columns), guards, grants |
| C6b | `PurchaseReturns` | §14.4, guards, grants |

## 15. Other database changes in Sprint 19 (C6)

| Database | Change |
|---|---|
| `nexora_acct_engine` / `engine` | **C6a:** `ix_open_items_document_ref` (`organization_id`, `party_id`, `ledger_account_id`, `document_ref`) WHERE `status IN ('Open','PartlyAllocated')` – lookup by ref inside the posting. No change to `allocations` (source `Voucher` with the Auto journal, Z4), `open_items` or `posting_exceptions` |
| `nexora_acct_config` / `acctcfg` | No schema change: catalogue rows `SUPPLIER_PAYMENT_MADE` v1 (C6a) and `PURCHASE_RETURN_POSTED` v1 (C6b) from `accounting-events.json` |
| `nexora_inventory` / `inventory` | **C6b:** `ck_stock_documents_type` adds `PurchaseReturn`; `ck_stock_pieces_status` adds `ReturnedToSupplier` (in the *gone* set); `ck_stock_movements_type` already holds `PurchaseReturn` (built from `MovementTypes.All`); guard functions unchanged |
| Configuration, Identity, User Administration, Workflow | No schema change: catalogues (keys, settings), client `nexora-purchasing` gains `accounts.payables.lookup`, `inventory.stock.view`; menu items *Supplier payments*, *Purchase returns* (seed rows); `Workflow:TransactionTypes` `purchasing.payment`, `purchasing.return` |

## 16. `nexora_purchasing` – karigar job work and fine-gold settlement – Sprint 20, C7 (approved 2026-12-20)

Business meaning: `KarigarJobWork.md` §1 (C7a) and §2 (C7b). Conventions as §12 and §14 (money `numeric(19,4)`, weights `numeric(12,3)`,
purity / percentages `numeric(7,4)`, audit + `xmin` on every header, `IUnitScoped` through `unit_id`, guard triggers on posted rows, DELETE only on
draft lines).

### 16.1 Entity relationships

```mermaid
erDiagram
    job_orders ||--o{ job_order_lines : "has"
    job_orders ||--o{ karigar_metal_documents : "optional reference"
    job_orders ||--o{ job_receipts : "received by"
    karigar_metal_documents ||--o{ karigar_metal_document_lines : "has"
    job_receipts ||--o{ job_receipt_pieces : "has"
    job_order_lines ||--o{ job_receipt_pieces : "made as"
    metal_settlements ||--o{ metal_settlement_lines : "has"
    karigar_metal_balances ||--o{ karigar_metal_ledger : "sum of"
    karigar_metal_documents ||--o{ purchase_accounting_events : "C7a"
    job_receipts ||--o{ purchase_accounting_events : "C7a"
    metal_settlements ||--o{ purchase_accounting_events : "C7b"
```

### 16.2 `job_orders`, `job_order_lines` (C7a)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| job_orders.id | uuid | No | | PK |
| .organization_id, .unit_id | uuid | No | | `ix_job_orders_unit_id`; `ix_job_orders_org_date` (`organization_id`, `order_date` DESC) |
| .party_id, .party_name, .party_code | uuid / varchar(200) / varchar(30) | No | | karigar at the last save; `ix_job_orders_party` (`organization_id`, `party_id`) |
| .order_date, .promised_date | date | No / Yes | | `ck_job_orders_dates`: `promised_date IS NULL OR promised_date >= order_date` |
| .year_id | uuid | No | | |
| .number, .draft_ref | varchar(40) | Yes / No | | `ux_job_orders_number` UNIQUE (`organization_id`, `number`) WHERE `number IS NOT NULL` |
| .status | varchar(15) | No | `'Draft'` | `ck_job_orders_status`: `Draft` / `Open` / `Completed` / `Cancelled` |
| .note | varchar(500) | Yes | | |
| .confirmed_at, .completed_at | timestamptz | Yes | | with `*_by varchar(100)` |
| job_order_lines.id, .job_order_id | uuid | No | | PK; FK; `ux_job_order_lines_no` (`job_order_id`, `line_no`) |
| .line_no | integer | No | | `> 0` |
| .category_id, .category_code, .metal_id, .purity_id, .purity_percent | uuid / varchar(30) / uuid / uuid / numeric(7,4) | No | | copied from Inventory at save |
| .design_id, .design_code | uuid / varchar(30) | Yes | | |
| .description | varchar(200) | No | | |
| .stone_details | varchar(300) | Yes | | |
| .pieces_ordered, .pieces_received | integer | No | 1 / 0 | `ck_job_order_lines_pieces`: `pieces_ordered > 0 AND pieces_received >= 0` |
| .est_gross_weight, .est_net_weight | numeric(12,3) | Yes | | `>= 0`, net ≤ gross |
| .wastage_percent | numeric(7,4) | No | | `>= 0 AND <= 30` |
| .making_per_gram | numeric(19,4) | No | | `>= 0` |

Guard `purchasing.guard_job_order()`: DELETE refused; lines change only while `Draft` except `pieces_received` (receipt posting); a `Completed` /
`Cancelled` order changes only `modified_*`.

### 16.3 `karigar_metal_documents`, `karigar_metal_document_lines` (C7a – metal issue / return)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| karigar_metal_documents.id | uuid | No | | PK |
| .organization_id, .unit_id, .party_id, .party_name, .party_code | | No | | as job orders; `ix_karigar_metal_documents_party` |
| .kind | varchar(10) | No | | `ck_karigar_metal_documents_kind`: `Issue` / `Return` |
| .job_order_id | uuid | Yes | | FK → `job_orders` (information) |
| .document_date, .year_id | date / uuid | No | | |
| .number, .draft_ref | varchar(40) | Yes / No | | `ux_karigar_metal_documents_number` UNIQUE (`organization_id`, `kind`, `number`) |
| .status | varchar(15) | No | `'Draft'` | `Draft` / `Posted` / `Cancelled` |
| .metal_id | uuid | No | | one metal per document |
| .total_fine_weight | numeric(12,3) | No | 0 | `>= 0` |
| .stock_value | numeric(19,4) | Yes | | from Inventory |
| .stock_status, .stock_document_id, .stock_document_number, .stock_message | varchar(15) / uuid / varchar(40) / varchar(500) | | `'NotRequired'` | `ck_…_stock`: `NotRequired` / `Pending` / `Issued` / `Failed` |
| .accounting_status, .journal_id, .journal_number, .accounting_message | | | `'NotRequired'` | as bills |
| .posted_at, .posted_by, .note | | Yes | | |
| karigar_metal_document_lines.id, .document_id, .line_no | uuid / uuid / integer | No | | `ux_karigar_metal_document_lines_no` |
| .lot_id | uuid | Yes | | issue: source lot (Inventory); return: the new lot (answer) |
| .category_id, .category_code, .purity_id, .purity_percent | | No | | |
| .gross_weight, .fine_weight | numeric(12,3) | No | | `> 0`; fine = gross × purity % |
| .location_id | uuid | Yes | | return: receiving location; `ck_…_return_location`: issue lines have none |
| .stock_value | numeric(19,4) | Yes | | from Inventory |

### 16.4 `job_receipts`, `job_receipt_pieces` (C7a)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| job_receipts.id | uuid | No | | PK |
| .organization_id, .unit_id, .party_id, .party_name, .party_code | | No | | |
| .job_order_id | uuid | No | | FK → `job_orders`; `ix_job_receipts_job_order_id` |
| .receipt_date, .year_id | date / uuid | No | | |
| .number, .draft_ref | varchar(40) | Yes / No | | `ux_job_receipts_number` |
| .status | varchar(15) | No | `'Draft'` | `Draft` / `Posted` / `Cancelled` |
| .karigar_ref | varchar(40) | Yes | | the karigar's challan / bill no. |
| .location_id | uuid | No | | receiving location |
| .metal_id | uuid | No | | |
| .net_fine_weight, .allowance_weight, .consumed_weight | numeric(12,3) | No | | Σ of the pieces; consumed = net fine + allowance |
| .from_balance_weight, .owed_weight | numeric(12,3) | No | 0 | `ck_job_receipts_owed`: `from_balance_weight + owed_weight = consumed_weight` |
| .board_rate, .basis_purity_percent, .owed_value | numeric(19,4) / numeric(7,4) / numeric(19,4) | Yes / Yes / No | 0 | rate used when `owed_weight > 0` (`ck_job_receipts_rate`) |
| .making_amount, .stone_amount, .hallmark_amount | numeric(19,4) | No | 0 | `>= 0` (accrued charges) |
| .consumed_value | numeric(19,4) | Yes | | from Inventory |
| stock / accounting / posting columns | | | | as §16.3 |
| job_receipt_pieces.id, .receipt_id, .line_no | uuid / uuid / integer | No | | `ux_job_receipt_pieces_no` |
| .job_order_line_id | uuid | No | | FK → `job_order_lines` |
| .category_id, .design_id, .purity_id, .purity_percent | | No / Yes | | |
| .description, .stone_details | varchar(200) / varchar(300) | No / Yes | | |
| .gross_weight, .stone_weight, .net_weight, .fine_weight, .allowance_weight | numeric(12,3) | No | | `net_weight = gross_weight - stone_weight > 0` (`ck_job_receipt_pieces_weights`) |
| .wastage_percent, .making_per_gram | numeric(7,4) / numeric(19,4) | No | | copied from the order line |
| .huid | varchar(6) | Yes | | `^[A-Z0-9]{6}$`; `ux_job_receipt_pieces_huid` UNIQUE (`receipt_id`, `huid`) |
| .stone_value, .hallmark_charge, .making_amount | numeric(19,4) | No | 0 | |
| .owed_value | numeric(19,4) | No | 0 | the piece's share |
| .piece_id, .tag_no, .cost_value | uuid / varchar(40) / numeric(19,4) | Yes | | from Inventory's answer |

### 16.5 `karigar_metal_ledger` (append-only), `karigar_metal_balances` (C7a)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| karigar_metal_ledger.id | uuid | No | | PK |
| .organization_id, .unit_id, .party_id, .metal_id | uuid | No | | `ix_karigar_metal_ledger_account` (`organization_id`, `unit_id`, `party_id`, `metal_id`, `entry_date`, `created_at`) |
| .entry_date | date | No | | document date |
| .document_type | varchar(20) | No | | `MetalIssue` / `MetalReturn` / `JobReceipt` / `MetalSettlement` |
| .document_id, .document_number | uuid / varchar(40) | No | | `ux_karigar_metal_ledger_document` UNIQUE (`document_type`, `document_id`, `metal_id`) |
| .debit_weight, .credit_weight | numeric(12,3) | No | 0 | `>= 0`, exactly one > 0 (`ck_karigar_metal_ledger_side`) |
| .owed_value_change | numeric(19,4) | No | 0 | + receipt owed value, − settlement relieved |
| .created_at, .created_by | | No | | creation pair only |
| karigar_metal_balances.organization_id, .unit_id, .party_id, .metal_id | uuid | No | | PK (all four) |
| .fine_balance | numeric(14,3) | No | 0 | Dr + / Cr − |
| .owed_fine, .owed_value | numeric(14,3) / numeric(19,4) | No | 0 | `ck_karigar_metal_balances_owed`: `owed_fine = GREATEST(-fine_balance, 0)` and `(owed_fine = 0) = (owed_value = 0)` |
| .xmin | | | | locked `FOR UPDATE` by every posting |

Trigger `karigar_metal_ledger_guard`: UPDATE and DELETE refused (`P0001` `record_immutable`). Runtime role: SELECT, INSERT on the ledger;
SELECT, INSERT, UPDATE on balances.

### 16.6 `metal_settlements`, `metal_settlement_lines` (C7b)

`metal_settlements` + audit, `xmin`: `id`, `organization_id`, `unit_id`, `party_id`, `party_name`, `party_code`, `metal_id`, `settlement_date`,
`year_id`, `number` (`ux_metal_settlements_number`), `draft_ref`, `status` (`Draft` / `Submitted` / `Posted` / `Rejected` / `Cancelled`),
`total_fine_weight numeric(12,3) > 0`, `payable_relieved numeric(19,4) NULL` (at posting), `inventory_cost numeric(19,4) NULL` (Inventory),
`gain_loss numeric(19,4) NULL` (signed), approval columns as bills (`approval_submission_id` indexed), stock and accounting columns as §16.3,
`note`. `metal_settlement_lines`: `id`, `settlement_id` (FK), `line_no`, `lot_id`, `category_id`, `category_code`, `purity_percent`,
`gross_weight`, `fine_weight` (`> 0`), `stock_value numeric(19,4) NULL`. Guards as bills.

### 16.7 Sequences and accounting events (changed)

- `document_sequences.document_type` adds `JobOrder`, `MetalIssue`, `MetalReturn`, `JobReceipt` (C7a), `MetalSettlement` (C7b)
  (`ck_document_sequences_type` replaced by the migrations).
- `purchase_accounting_events`: new owner columns `metal_document_id` (FK → `karigar_metal_documents`), `job_receipt_id` (FK → `job_receipts`)
  (C7a) and `settlement_id` (FK → `metal_settlements`) (C7b), indexed; `ck_purchase_accounting_events_owner` becomes `num_nonnulls(...) = 1` over all
  six; `event_code` adds `JOBWORK_METAL_ISSUED`, `JOBWORK_METAL_RECEIVED`, `METAL_SETTLEMENT_POSTED`.

### 16.8 Runtime role and migrations
DELETE stays limited to draft line tables (now also `job_order_lines`, `karigar_metal_document_lines`, `job_receipt_pieces`,
`metal_settlement_lines`), guarded; no DELETE on the ledger or balances.

| Checkpoint | Migration | Content |
|---|---|---|
| C7a | `JobWork` | §16.2–§16.5, §16.7 (C7a part), guards, grants |
| C7b | `MetalSettlements` | §16.6, §16.7 (C7b part), guards, grants |

## 17. Other database changes in Sprint 20 (C7)

| Database | Change |
|---|---|
| `nexora_inventory` / `inventory` | `ck_stock_documents_type` adds `KarigarIssue`, `KarigarReturn`, `KarigarReceipt` (C7a), `MetalSettlement` (C7b); `ck_stock_movements_type` adds `JobWorkReturn`, `JobWorkConsume` (`JobWorkIssue`, `JobWorkReceipt`, `SettlementIssue` exist); no new table: the karigar's location is a `locations` row of type `Karigar` (created on demand, `ux_locations_karigar` already enforces one per warehouse and party); `ux_stock_documents_source` already makes each Purchasing document one stock document. Migrations `KarigarStock` (C7a), `SettlementStock` (C7b) |
| `nexora_acct_config` / `acctcfg` | No schema change: catalogue rows `JOBWORK_METAL_ISSUED` v1, `JOBWORK_METAL_RECEIVED` v1 (C7a), `METAL_SETTLEMENT_POSTED` v1 (C7b) from `accounting-events.json`; no new account role (fixed-account mapping rules, J5) |
| `nexora_acct_engine` / `engine` | No schema change (payloads with category lines and no party control line) |
| Configuration, Identity, User Administration, Workflow | No schema change: settings and permission keys through the catalogues; menu items *Job work*, *Karigar metal* (seed rows); `Workflow:TransactionTypes` `purchasing.metal-settlement` |

## 18. `nexora_sales` (schema `sales`) – sales orders – Sprint 21, C8 (written 2026-12-20, approved 2026-12-20)

Business meaning: `SalesOrders.md`. Conventions as §12 (money `numeric(19,4)`, weights `numeric(12,3)`, purity / percentages `numeric(7,4)`,
rates per gram `numeric(19,4)`, audit + `xmin` on every header, `IUnitScoped` through `unit_id`, guard triggers, DELETE only on draft lines).
Owner `nexora`, runtime role `nexora_sales_app`.

### 18.1 Entity relationships

```mermaid
erDiagram
    organizations ||--o{ sales_orders : "company / branch"
    sales_orders ||--o{ sales_order_lines : "has"
    sales_orders ||--o{ sales_order_rate_locks : "rate-fixed"
    sales_orders ||--o{ sales_order_advances : "C8b"
    sales_order_advances ||--o{ sales_accounting_events : "C8b"
    sales_orders ||--o{ sales_accounting_events : "cancellation, C8b"
    organizations ||--o{ document_sequences : "numbers"
```

### 18.2 `organizations` (projection), messaging tables
As Purchasing §12.2: `organizations` from `OrganizationCreated/Updated/StatusChangedV1` with back-fill; Wolverine outbox / inbox /
dead-letter tables and `processed_integration_events` in schema `sales` (template).

### 18.3 `sales_orders` (C8a; C8b columns marked)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id, unit_id | uuid | No | | `ix_sales_orders_unit_id`; `ix_sales_orders_org_date` (`organization_id`, `booking_date` DESC) |
| customer_id, customer_name, customer_code | uuid / varchar(200) / varchar(30) | No | | `ix_sales_orders_customer` (`organization_id`, `customer_id`); name / code at the last save |
| customer_gstin, customer_state_code, customer_registration_type, customer_mobile | varchar(15) / varchar(2) / varchar(20) / varchar(20) | Yes | | snapshot at confirmation (GSTIN masked in reads without `parties.taxid.reveal`) |
| order_type | varchar(20) | No | | `ck_sales_orders_type`: `Custom` / `StockReservation` / `Repair` |
| booking_date, promised_date | date | No | | `ck_sales_orders_dates`: `promised_date >= booking_date` |
| year_id | uuid | No | | financial year of the booking date |
| karigar_id, karigar_name, karigar_code | uuid / varchar(200) / varchar(30) | Yes | | `ck_sales_orders_karigar`: only when `order_type = 'Custom'` |
| rate_option | varchar(15) | No | | `ck_sales_orders_rate_option`: `Fixed` / `Unfixed` / `NotApplicable` (Repair) |
| number, draft_ref | varchar(40) | Yes / No | | `ux_sales_orders_number` UNIQUE (`organization_id`, `number`) WHERE `number IS NOT NULL` |
| status | varchar(15) | No | `'Draft'` | `ck_sales_orders_status`: `Draft` / `Confirmed` / `InProduction` / `Ready` / `CancelPending` / `Cancelled` (C9 adds `Invoiced`, `Closed`) |
| est_taxable, est_tax, est_total, suggested_advance | numeric(19,4) | No | 0 | `>= 0`; estimate at the last save / confirmation |
| inter_state | boolean | No | false | |
| rate_version_ids | uuid[] | No | `'{}'` | tax rate versions of the estimate |
| note | varchar(500) | Yes | | |
| confirmed_at, ready_at, cancelled_at | timestamptz | Yes | | with `*_by varchar(100)` |
| advance_held | numeric(19,4) | No | 0 | C8b; `>= 0`; Σ posted advances − settled by cancellation |
| job_order_status | varchar(15) | No | `'NotRequired'` | C8b; `NotRequired` / `Pending` / `Created` / `Open` / `Completed` / `Cancelled` / `Failed` |
| job_order_id, job_order_number | uuid / varchar(40) | Yes | | C8b; Purchasing job order (`DRAFT-…` until confirmed there) |
| job_order_message | varchar(500) | Yes | | C8b |
| cancel_reason | varchar(300) | Yes | | C8b |
| refund_amount, forfeit_amount | numeric(19,4) | No | 0 | C8b; `ck_sales_orders_cancel_split`: `>= 0` |
| refund_mode, refund_bank_account_id, refund_bank_account_name | varchar(15) / uuid / varchar(200) | Yes | | C8b |
| previous_status | varchar(15) | Yes | | C8b; restored when the cancellation is rejected |
| approval_submission_id | uuid | Yes | | C8b; `ix_sales_orders_approval_submission_id` |
| rejection_reason | varchar(300) | Yes | | C8b |
| accounting_status, journal_id, journal_number, accounting_message | varchar(15) / uuid / varchar(40) / varchar(500) | No / Yes | `'NotRequired'` | C8b; the cancellation's journal |

Trigger `sales_orders_guard` (`sales.guard_sales_order()`): DELETE refused; when `OLD.status` is not `Draft`, UPDATE may not change
`customer_*` (except the confirmation snapshot), `order_type`, `rate_option`, `karigar_*`, `booking_date`, `number`, `year_id`, `est_*`; when
`OLD.status = 'Cancelled'` only `accounting_*`, `journal_*`, `job_order_*` and `modified_*` may change → `P0001` `record_immutable` (409).

### 18.4 `sales_order_lines` (C8a)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK; **stable** across draft saves (owner of design photos) |
| order_id | uuid | No | | FK → `sales_orders`; `ux_sales_order_lines_no` UNIQUE (`order_id`, `line_no`) |
| line_no | integer | No | | `> 0` |
| description | varchar(200) | No | | |
| category_id, category_code, category_kind | uuid / varchar(30) / varchar(15) | No | | from Inventory at save |
| metal_id, purity_id, purity_code | uuid / uuid / varchar(20) | Yes | | weight lines |
| purity_percent | numeric(7,4) | Yes | | `> 0 AND <= 100` |
| est_gross_weight, est_net_weight, est_fine_weight | numeric(12,3) | Yes | | `>= 0`, `ck_sales_order_lines_weights`: net ≤ gross |
| pieces | integer | No | 1 | `> 0` |
| making_basis | varchar(15) | Yes | | `PerGram` / `Fixed` / `PercentOfMetal` |
| making_value, default_making_value | numeric(19,4) | Yes | | `>= 0` |
| wastage_percent, default_wastage_percent | numeric(7,4) | Yes | | `>= 0 AND <= 30` |
| hallmark_charge | numeric(19,4) | No | 0 | per piece |
| stone_details | varchar(300) | Yes | | |
| est_stone_value | numeric(19,4) | No | 0 | `>= 0` |
| service_charge | numeric(19,4) | Yes | | Repair lines, `> 0` |
| customer_piece | varchar(300) | Yes | | Repair: the customer's piece (description, weight as text) |
| design_ref | varchar(40) | Yes | | |
| piece_id, tag_no | uuid / varchar(40) | Yes | | Stock Reservation (C8b) |
| hsn_code, tax_code_id, tax_code | varchar(10) / uuid / varchar(20) | Yes | | |
| rate_per_gram | numeric(19,4) | Yes | | rate of the estimate (lock after confirmation) |
| est_metal_value, est_value_addition, est_making, est_hallmarking, est_line_value, est_tax | numeric(19,4) | No | 0 | `>= 0` |
| pricing_overridden | boolean | No | false | |

Trigger `sales_order_lines_guard`: INSERT / UPDATE / DELETE only while the parent is `Draft` → `record_immutable` otherwise.

### 18.5 `sales_order_rate_locks` (C8a)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| order_id | uuid | No | | FK; `ux_sales_order_rate_locks_purity` UNIQUE (`order_id`, `purity_id`) |
| purity_id, metal_id | uuid | No | | |
| lock_id, rate_id | uuid | No | | Inventory `rate_locks` / `board_rates` |
| rate_per_gram | numeric(19,4) | No | | `> 0` |
| locked_at | timestamptz | No | | |
| est_net_weight, locked_net_weight | numeric(12,3) | No | | locked = est × (1 + tolerance %), `>= est_net_weight` |
| tolerance_percent | numeric(7,4) | No | | setting value at confirmation |

Insert-only (no UPDATE / DELETE grant).

### 18.6 `sales_order_advances` (C8b)
+ audit.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| order_id | uuid | No | | FK; `ix_sales_order_advances_order` |
| organization_id, unit_id | uuid | No | | |
| number | varchar(40) | No | | `ux_sales_order_advances_number` UNIQUE (`organization_id`, `number`) |
| advance_date | date | No | | |
| year_id | uuid | No | | |
| mode | varchar(15) | No | | `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` |
| bank_account_id, bank_account_name, bank_account_kind | uuid / varchar(200) / varchar(10) | No | | Engine bank / cash account |
| amount | numeric(19,4) | No | | `> 0` |
| reference | varchar(60) | Yes | | card / UPI / cheque reference |
| accounting_status, journal_id, journal_number, accounting_message | | | `'Pending'` | as §12.3 |

Trigger `sales_order_advances_guard`: DELETE refused; UPDATE only of `accounting_*`, `journal_*`, `modified_*`.

### 18.7 `document_sequences`, `sales_accounting_events`

- `document_sequences` (`organization_id`, `document_type`, `scope_unit_id`, `year_id`, `next_value`) as Purchasing C6; `ck_document_sequences_type`
  `SalesOrder` (C8a), `SalesAdvance` (C8b); row lock in the posting transaction → gapless.
- `sales_accounting_events` (C8b): `event_id` PK (= `SourceEventId`), owner `advance_id` (FK → `sales_order_advances`) **or** `order_id`
  (FK → `sales_orders`, cancellation) – `ck_sales_accounting_events_owner` `num_nonnulls(advance_id, order_id) = 1`; `event_code`
  `CUSTOMER_ADVANCE_RECEIVED` / `SALES_ORDER_CANCELLED`; `status`, `journal_*`, `reason_code`, `message`, `published_at`, `answered_at` as §12.5.

### 18.8 Runtime role and migrations
`nexora_sales_app`: SELECT, INSERT, UPDATE on every table except `sales_order_rate_locks` (SELECT, INSERT); DELETE only on `sales_order_lines`
(draft, guarded); no TRUNCATE. SO-04 checks the guards with direct SQL as the runtime role.

| Checkpoint | Migration | Content |
|---|---|---|
| C8a | `Initial` | §18.2–§18.5, §18.7 (sequences), guards, grants |
| C8b | `OrderAdvances` | §18.3 C8b columns, §18.6, §18.7 (`SalesAdvance`, `sales_accounting_events`), guards, grants |

## 19. Other database changes in Sprint 21 (C8)

| Database | Change |
|---|---|
| `nexora_purchasing` / `purchasing` | C8b migration `SalesOrderLink`: `job_orders` + `sales_order_id uuid NULL`, `sales_order_number varchar(40) NULL`, `customer_name varchar(200) NULL`; `ux_job_orders_sales_order` UNIQUE (`organization_id`, `sales_order_id`) WHERE `sales_order_id IS NOT NULL` (one job order per sales order); `job_order_lines` + `sales_order_line_id uuid NULL`; guard unchanged (columns set at insert) |
| `nexora_inventory` / `inventory` | No change: `rate_locks` and `stock_reservations` take any owner type (`sales.order`) |
| `nexora_acct_config` / `acctcfg` | No schema change: catalogue row `SALES_ORDER_CANCELLED` v1 (C8b) from `accounting-events.json` |
| `nexora_acct_engine` / `engine` | No schema change |
| `nexora_document` | No schema change: owner prefix `sales.` is configuration |
| Configuration, Identity, User Administration, Workflow | No schema change: settings and keys through the catalogues; client `nexora-sales`; menu group *Sales* with *Orders* (seed rows); `Workflow:TransactionTypes` `sales.order.cancel` (C8b) |
| PostgreSQL server | New database `nexora_sales`, runtime role `nexora_sales_app` (`setup-postgres.ps1`, user action) |

## 20. `nexora_sales` (schema `sales`) – sales invoices – Sprint 22, C9 (written 2026-12-23, approved 2026-12-23)

Business meaning: `SalesInvoices.md`. Conventions as §18 (money `numeric(19,4)`, weights `numeric(12,3)`, percentages `numeric(7,4)`, rates
`numeric(19,4)`, audit + `xmin` on every header, `IUnitScoped` through `unit_id`, guard triggers). Owner `nexora`, runtime role `nexora_sales_app`.

### 20.1 Entity relationships

```mermaid
erDiagram
    sales_invoices ||--o{ sales_invoice_lines : "has"
    sales_invoices ||--o{ sales_invoice_tenders : "paid by"
    sales_invoice_tenders ||--o| sales_order_advances : "Advance (C9b)"
    sales_invoice_lines }o--o| sales_order_lines : "OrderPiece / Service (C9b)"
    sales_invoices }o--o| sales_orders : "C9b"
    sales_invoices ||--o{ sales_accounting_events : "revenue journal"
    organizations ||--o{ document_sequences : "SalesInvoice per branch"
```

### 20.2 `sales_invoices` (C9a; C9b columns marked)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK (also the reservation owner id) |
| organization_id, unit_id | uuid | No | | `ix_sales_invoices_unit_id`; `ix_sales_invoices_org_date` (`organization_id`, `invoice_date` DESC) |
| customer_id, customer_name, customer_code, is_walk_in | uuid / varchar(200) / varchar(30) / boolean | No | | `ix_sales_invoices_customer` (`organization_id`, `customer_id`) |
| walk_in_name, walk_in_mobile | varchar(200) / varchar(20) | Yes | | `ck_sales_invoices_walk_in`: `walk_in_name` NOT NULL when `is_walk_in` |
| customer_gstin, customer_state_code, customer_registration_type | varchar(15) / varchar(2) / varchar(20) | Yes | | snapshot at posting |
| invoice_date | date | No | | |
| year_id | uuid | No | | |
| number, draft_ref | varchar(40) | Yes / No | | `ux_sales_invoices_number` UNIQUE (`organization_id`, `number`) WHERE `number IS NOT NULL` |
| status | varchar(20) | No | `'Draft'` | `ck_sales_invoices_status`: `Draft` / `PendingApproval` / `Posted` / `Cancelled` |
| inter_state | boolean | No | false | |
| metal_value, value_addition, making, discount, stones, hallmarking, service_charges, taxable, cgst, sgst, utgst, igst, cess, round_off, total | numeric(19,4) | No | 0 | `>= 0` except `round_off`; `ck_sales_invoices_total` |
| rate_version_ids | uuid[] | No | `'{}'` | |
| approval_reasons | varchar(300) | Yes | | `Discount` / `RateOverride` codes with the figures |
| rejection_reason | varchar(500) | Yes | | last rejection |
| submitted_at, posted_at, cancelled_at | timestamptz | Yes | | with `*_by varchar(100)` |
| stock_status | varchar(10) | No | `'None'` | `None` / `Pending` / `Issued` / `Failed`; `stock_document_number varchar(40)`, `stock_message varchar(500)` |
| accounting_status, journal_id, journal_number, accounting_message | | | `'None'` | as §18.6 |
| order_id, order_number | uuid / varchar(40) | Yes | | C9b; `ix_sales_invoices_order` |

Trigger `sales_invoices_guard`: DELETE refused; a `Posted` or `Cancelled` row changes only `stock_*`, `accounting_*`, `journal_*`, `modified_*`.

### 20.3 `sales_invoice_lines` (C9a; C9b kinds marked)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| invoice_id | uuid | No | | FK; `ix_sales_invoice_lines_invoice` |
| line_no | int | No | | `ux_sales_invoice_lines_no` (`invoice_id`, `line_no`) |
| kind | varchar(15) | No | | `ck_sales_invoice_lines_kind`: `Piece` / `OrderPiece` (C9b) / `Service` (C9b) |
| piece_id, tag_no, huid | uuid / varchar(40) / varchar(6) | Yes | | required for `Piece` / `OrderPiece`; `ux_sales_invoice_lines_piece` UNIQUE (`piece_id`) WHERE `piece_id IS NOT NULL AND is_posted` (a piece is sold once) |
| description | varchar(200) | No | | |
| category_id, category_code, purity_id, purity_percent | uuid / varchar(30) / uuid / numeric(7,4) | Yes | | |
| gross_weight, stone_weight, net_weight, fine_weight | numeric(12,3) | No | 0 | |
| rate_source | varchar(10) | No | `'Board'` | `Board` / `Override` / `Locked` (C9b) |
| board_rate, rate, locked_rate, locked_weight | numeric(19,4) / numeric(19,4) / numeric(19,4) / numeric(12,3) | Yes | | `locked_*` C9b |
| wastage_percent, making_basis, making_value, default_wastage_percent, default_making_value | | | | as §18.4 |
| metal_value, value_addition, making, discount, stones, hallmarking, service_charge, taxable, tax, line_value | numeric(19,4) | No | 0 | `ck_sales_invoice_lines_discount`: `discount <= making` |
| tax_code_id, hsn_code | uuid / varchar(10) | Yes | | |
| cost | numeric(19,4) | Yes | | from Inventory's answer; never returned without `inventory.cost.view` |
| order_line_id | uuid | Yes | | C9b; `ux_sales_invoice_lines_order_line` UNIQUE WHERE NOT NULL and `is_posted` |
| is_posted | boolean | No | false | set in the posting transaction |

Trigger `sales_invoice_lines_guard`: DELETE and UPDATE refused once `is_posted` (except `cost`, set once from NULL).

### 20.4 `sales_invoice_tenders`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| invoice_id | uuid | No | | FK; `ix_sales_invoice_tenders_invoice` |
| mode | varchar(15) | No | | `ck_sales_invoice_tenders_mode`: `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` / `Advance` (C9b) / `Credit` (C9b) |
| amount | numeric(19,4) | No | | `> 0` |
| bank_account_id, bank_account_name, bank_account_kind | uuid / varchar(200) / varchar(10) | Yes | | money modes only (`ck_sales_invoice_tenders_account`) |
| reference | varchar(60) | Yes | | |
| advance_number, advance_id | varchar(40) / uuid | Yes | | C9b, mode `Advance` |
| due_date | date | Yes | | C9b, mode `Credit` |
| is_posted | boolean | No | false | |

Trigger `sales_invoice_tenders_guard`: DELETE and UPDATE refused once `is_posted`.

### 20.5 Changes to C8 tables (C9b)

- `sales_orders.status`: `ck_sales_orders_status` adds `PartlyInvoiced`, `Invoiced` (no `Closed`, M17); `advance_held` reduced by adjusted advances.
- `sales_order_lines` + `invoiced_invoice_id uuid NULL`, `invoiced_at timestamptz NULL` (guard allows setting them once).
- `sales_order_rate_locks` + `invoiced_weight numeric(12,3) NOT NULL DEFAULT 0` (`<= locked_weight`); runtime role gains UPDATE of that column only (column grant).
- `sales_order_advances` + `adjusted_amount numeric(19,4) NOT NULL DEFAULT 0` (guard allows increases only).

### 20.6 `document_sequences`, `sales_accounting_events`

- `ck_document_sequences_type` adds `SalesInvoice`; `scope_unit_id` = the branch when the format holds `{BRANCH}` (per-branch sequence).
- `sales_accounting_events` + `invoice_id uuid NULL` (FK); `ck_sales_accounting_events_owner` becomes `num_nonnulls(advance_id, order_id, invoice_id) = 1`;
  `event_code` adds `SALES_TAX_INVOICE_POSTED`.

### 20.7 Runtime role and migrations
`nexora_sales_app`: SELECT, INSERT, UPDATE on the new tables (guarded); DELETE only on `sales_invoice_lines` and `sales_invoice_tenders` (draft
lines and tenders are replaced; the guards refuse it once posted); no DELETE of invoices; no TRUNCATE. SI-06 checks the guards with direct SQL as the runtime role.

| Checkpoint | Migration | Content |
|---|---|---|
| C9a | `Invoices` | §20.2–§20.4 (C9a columns and kinds), §20.6, guards, grants |
| C9b | `InvoiceOrders` | §20.2 / §20.3 / §20.4 C9b columns and checks, §20.5 |

## 21. Other database changes in Sprint 22 (C9)

| Database | Change |
|---|---|
| `nexora_inventory` / `inventory` | C9a migration `SaleDocuments`: `ck_stock_documents_type` + `Sale`; movement type `SaleIssue` and piece status `Sold` exist (C4); `stock_reservations` unchanged (owner type `sales.invoice`; take-over in C9b is an UPDATE of the owner columns in the reserve transaction) |
| `nexora_acct_config` / `acctcfg` | No schema change: catalogue rows `SALES_TAX_INVOICE_POSTED` v1, `STOCK_ISSUED_FOR_SALE` v1 from `accounting-events.json` |
| `nexora_acct_engine` / `engine` | No schema change: per-line bank accounts and in-journal settlement use the existing journal lines, open items and allocations (source `Voucher`) |
| Configuration, User Administration, Workflow | No schema change: settings through the catalogues; menu item *Invoices* (seed row); `Workflow:TransactionTypes` `sales.invoice` |
| Identity, Party, PostgreSQL server | No change |

## 22. `nexora_sales` (schema `sales`) – receipts, refunds, sales returns – Sprint 22, C10 (written 2026-12-24, approved 2026-12-24)

Business meaning: `SalesReturnsAndReceipts.md`. Conventions as §18 / §20 (money `numeric(19,4)`, weights `numeric(12,3)`, audit + `xmin` on
every header, `IUnitScoped` through `unit_id`, guard triggers). Owner `nexora`, runtime role `nexora_sales_app`.

### 22.1 Entity relationships

```mermaid
erDiagram
    customer_receipts ||--o{ customer_receipt_allocations : "allocates (C10a)"
    customer_refunds ||--o{ customer_refund_allocations : "refunds (C10a)"
    customer_refund_allocations }o--o| sales_order_advances : "AR refunded"
    sales_invoices ||--o{ sales_returns : "returned by (C10b)"
    sales_returns ||--o{ sales_return_lines : "has"
    sales_return_lines }o--|| sales_invoice_lines : "returns"
    sales_returns ||--o{ sales_return_tenders : "refund / credit"
    customer_receipts ||--o{ sales_accounting_events : "journal"
    customer_refunds ||--o{ sales_accounting_events : "journal"
    sales_returns ||--o{ sales_accounting_events : "journal"
```

### 22.2 `customer_receipts` (C10a)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id, unit_id | uuid | No | | `ix_customer_receipts_unit_id`; `ix_customer_receipts_org_date` (`organization_id`, `receipt_date` DESC) |
| customer_id, customer_name, customer_code | uuid / varchar(200) / varchar(30) | No | | `ix_customer_receipts_customer` (`organization_id`, `customer_id`, `receipt_date`) – also the cash-of-day lookup |
| receipt_date | date | No | | |
| year_id | uuid | No | | |
| number, draft_ref | varchar(40) | Yes / No | | `ux_customer_receipts_number` UNIQUE (`organization_id`, `number`) WHERE `number IS NOT NULL` |
| status | varchar(20) | No | `'Draft'` | `ck_customer_receipts_status`: `Draft` / `Submitted` / `Posted` / `Rejected` / `Cancelled` |
| mode | varchar(15) | No | | `ck_customer_receipts_mode`: `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` |
| bank_account_id, bank_account_name, bank_account_kind | uuid / varchar(200) / varchar(10) | No | | |
| reference, cheque_number | varchar(60) / varchar(20) | Yes | | `ck_customer_receipts_cheque`: `cheque_number` NOT NULL when `mode = 'Cheque'`; `cheque_date date NULL` |
| amount, allocated, discount, on_account | numeric(19,4) | No | 0 | `amount > 0`; `ck_customer_receipts_split`: `on_account = amount - allocated`, all `>= 0` |
| notes | varchar(500) | Yes | | |
| rejection_reason | varchar(500) | Yes | | |
| submitted_at, posted_at, cancelled_at | timestamptz | Yes | | with `*_by varchar(100)` |
| accounting_status, journal_id, journal_number, accounting_message | | | `'None'` | as §18.6 |

Trigger `customer_receipts_guard`: DELETE refused; a `Posted` / `Rejected` / `Cancelled` row changes only `accounting_*`, `journal_*`, `modified_*`.

### 22.3 `customer_receipt_allocations` (C10a)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| receipt_id | uuid | No | | FK; `ux_customer_receipt_allocations_item` (`receipt_id`, `open_item_id`) |
| open_item_id, document_ref, document_date, due_date | uuid / varchar(40) / date / date | No / No / No / Yes | | as listed by the Engine |
| open_amount | numeric(19,4) | No | | when chosen (display only; the Engine re-checks) |
| amount, discount | numeric(19,4) | No | 0 | `amount >= 0`, `discount >= 0`, `amount + discount > 0` |
| is_posted | boolean | No | false | |

Trigger `customer_receipt_allocations_guard`: DELETE and UPDATE refused once `is_posted`.

### 22.4 `customer_refunds`, `customer_refund_allocations` (C10a)

`customer_refunds`: as `customer_receipts` without `allocated`, `discount`, `on_account`, `cheque_*` kept; + `reason varchar(500) NOT NULL`;
number `ux_customer_refunds_number`; checks `ck_customer_refunds_status`, `ck_customer_refunds_mode`; guard `customer_refunds_guard` (same rule).

`customer_refund_allocations`: `id`, `refund_id` (FK), `open_item_id`, `document_ref`, `kind` (`ck_…_kind`: `Advance` / `CreditNote`),
`open_amount`, `amount` (`> 0`), `advance_id uuid NULL` (the order advance when the ref is an `AR/…` of an order – `advance_held` reduced at
posting), `is_posted`; guard as §22.3.

### 22.5 `sales_returns` (C10b)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id, unit_id | uuid | No | | `ix_sales_returns_unit_id`; `ix_sales_returns_org_date` |
| invoice_id, invoice_number, invoice_date | uuid / varchar(40) / date | No | | FK `sales_invoices`; `ix_sales_returns_invoice` |
| customer_id, customer_name, customer_code, is_walk_in, walk_in_name, walk_in_mobile, customer_gstin, customer_state_code | | | | snapshot copied from the invoice |
| return_date, year_id | date / uuid | No | | |
| number, draft_ref | varchar(40) | Yes / No | | `ux_sales_returns_number` UNIQUE (`organization_id`, `number`) WHERE NOT NULL |
| status | varchar(20) | No | `'Draft'` | `ck_sales_returns_status`: `Draft` / `Submitted` / `Posted` / `Rejected` / `Cancelled` |
| reason | varchar(500) | No | | |
| metal_value, value_addition, making, discount, stones, hallmarking, taxable, cgst, sgst, utgst, igst, cess, round_off, total | numeric(19,4) | No | 0 | `>= 0` except `round_off`; `ck_sales_returns_total` |
| refunded, credit, invoice_open | numeric(19,4) | No | 0 | `refunded + credit = total`; `invoice_open` at posting |
| rejection_reason | varchar(500) | Yes | | |
| submitted_at, posted_at, cancelled_at | timestamptz | Yes | | with `*_by` |
| stock_status | varchar(10) | No | `'None'` | `None` / `Pending` / `Returned` / `Failed`; `stock_document_number`, `stock_message` |
| accounting_status, journal_id, journal_number, accounting_message | | | `'None'` | as §18.6 |

Trigger `sales_returns_guard`: DELETE refused; a `Posted` / `Rejected` / `Cancelled` row changes only `stock_*`, `accounting_*`, `journal_*`, `modified_*`.

### 22.6 `sales_return_lines`, `sales_return_tenders` (C10b)

`sales_return_lines`: `id`, `return_id` (FK), `line_no`, `invoice_line_id` (FK `sales_invoice_lines`; `ux_sales_return_lines_invoice_line` UNIQUE
WHERE `is_active` – set while the return is Draft / Submitted / Posted, cleared on Rejected / Cancelled), `piece_id`, `tag_no`, `huid`,
`description`, `category_id`, `category_code`, `purity_id`, `purity_percent`, weights, `metal_value`, `value_addition`, `making`, `discount`,
`stones`, `hallmarking`, `taxable`, `tax` (copied), `cost numeric(19,4) NULL` (from Inventory's answer, never returned without
`inventory.cost.view`), `is_active`, `is_posted`. Guard: DELETE / UPDATE refused once `is_posted` (except `cost`, set once from NULL).

`sales_return_tenders`: as `sales_invoice_tenders` (§20.4) with `ck_sales_return_tenders_mode`: `Cash` / `Card` / `Upi` / `BankTransfer` /
`Cheque` / `Credit`; account required for money modes; guard as §20.4.

### 22.7 `document_sequences`, `sales_accounting_events`, invoices

- `ck_document_sequences_type` adds `CustomerReceipt`, `CustomerRefund` (C10a), `SalesReturn` (C10b, per branch with `{BRANCH}`).
- `sales_accounting_events` + `receipt_id`, `refund_id` (C10a), `return_id` (C10b) `uuid NULL` (FK); `ck_sales_accounting_events_owner`
  becomes `num_nonnulls(advance_id, order_id, invoice_id, receipt_id, refund_id, return_id) = 1`; `event_code` adds the three Sales codes.
- `sales_invoices` + `credit_warning varchar(300) NULL` (C10a, set at posting under *Warn*); `approval_reasons` may hold `CreditLimit`.
- `sales_order_advances` + `refunded_amount numeric(19,4) NOT NULL DEFAULT 0` (C10a; guard allows increases only; `adjusted + refunded <= amount`).

### 22.8 Runtime role and migrations
`nexora_sales_app`: SELECT, INSERT, UPDATE on the new tables (guarded); DELETE only on allocation, line and tender tables (draft rows are
replaced; guards refuse it once posted); no DELETE of headers; no TRUNCATE. CR-09 / SR-08 check the guards with direct SQL as the runtime role.

| Checkpoint | Migration | Content |
|---|---|---|
| C10a | `ReceiptsAndRefunds` | §22.2–§22.4, §22.7 C10a parts, guards, grants |
| C10b | `SalesReturns` | §22.5–§22.6, §22.7 C10b parts, guards, grants |

## 23. Other database changes in Sprint 22 (C10)

| Database | Change |
|---|---|
| `nexora_inventory` / `inventory` | C10b migration `SaleReturnDocuments`: `ck_stock_documents_type` + `SaleReturn`; movement type `SaleReturn` exists (C4); piece transition `Sold → InStock` is a domain rule (no schema change) |
| `nexora_acct_config` / `acctcfg` | No schema change: catalogue rows `CUSTOMER_RECEIPT_RECEIVED`, `CUSTOMER_REFUND_PAID` (C10a), `SALES_RETURN_POSTED`, `STOCK_RETURNED_FROM_SALE` (C10b) from `accounting-events.json` |
| `nexora_acct_engine` / `engine` | No schema change: allocations, `UpToOpen`, `CreditNote` kind and in-journal settlement exist (C6 / C9) |
| Configuration, User Administration, Workflow | No schema change: settings through the catalogues; menu items *Receipts*, *Returns* (seed rows); `Workflow:TransactionTypes` `sales.receipt`, `sales.refund`, `sales.return` |
| Identity, Party, PostgreSQL server | No change |

## 24. `nexora_acct_config` (schema `acctcfg`) – mapping-set templates – Sprint 23, C11a (written 2026-12-24, approved 2026-12-24)

Business meaning: `OperationalAccountingEvents.md` §2. Pattern of `coa_templates` / `coa_template_lines` / `company_chart_profiles`
(`ChartOfAccounts.md` §1.5): templates are loaded from files at start-up and never edited through the API. Owner `nexora`, runtime role
`nexora_acctcfg_app`.

### 24.1 Entity relationships

```mermaid
erDiagram
    mapping_set_templates ||--o{ mapping_set_template_accounts : "declares"
    mapping_set_templates ||--o{ mapping_set_template_rules : "declares"
    mapping_set_templates ||--o{ company_mapping_set_applications : "applied as"
    company_mapping_set_applications }o--|| organizations : "company"
    mapping_set_template_rules }o--o| mapping_set_template_accounts : "fixed account (by code)"
```

### 24.2 `mapping_set_templates`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| code | varchar(60) | No | | `ux_mapping_set_templates_code_version` UNIQUE (`code`, `version`) |
| version | int | No | | `> 0` |
| name | varchar(200) | No | | |
| chart_standard | varchar(60) | No | | `coa_templates.code` the set is written for (`STANDARD-IND-AS`) |
| description | varchar(1000) | Yes | | |
| loaded_at | timestamptz | No | | |

### 24.3 `mapping_set_template_accounts`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| template_id | uuid | No | | FK cascade; `ux_mapping_set_template_accounts_code` UNIQUE (`template_id`, `code`) |
| code | varchar(20) | No | | |
| name | varchar(200) | No | | used only when the account is created |
| group_code | varchar(20) | No | | parent group in the chart standard |
| account_type | varchar(20) | No | | must match an existing account with the code (MS-R2) |
| is_new | boolean | No | | `false` = expected from the chart standard |

### 24.4 `mapping_set_template_rules`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| template_id | uuid | No | | FK cascade; `ux_mapping_set_template_rules_slot` UNIQUE (`template_id`, `event_code`, `component`, `side`) |
| event_code, component | varchar(60) | No | | must exist in the active catalogue when loaded (else the file is refused and logged) |
| side | varchar(2) | No | | `ck_mapping_set_template_rules_side`: `Dr` / `Cr` |
| account_source | varchar(10) | No | | `ck_…_source`: `Fixed` (with `account_code`) / `Role` (with `account_role`) |
| account_code | varchar(20) | Yes | | a code of §24.3 |
| account_role | varchar(30) | Yes | | `PartyControl` / `BankAccount` |

### 24.5 `company_mapping_set_applications`
+ audit columns.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK `organizations`; `ix_company_mapping_set_applications_org` (`organization_id`, `applied_at` DESC) |
| template_id | uuid | No | | FK `mapping_set_templates` (Restrict) |
| template_code, template_version | varchar(60) / int | No | | copied for display |
| accounts_created, accounts_used, rules_added, rules_kept | int | No | 0 | `>= 0` |
| summary | jsonb | No | | created account ids and added rule ids (for the audit trail and RC-02) |
| applied_at | timestamptz | No | | |
| applied_by | varchar(100) | No | | |

Append-only: the runtime role has no UPDATE / DELETE grant on `company_mapping_set_applications` (trigger `company_mapping_set_applications_guard`
refuses both). Template tables are written only by the start-up loader (same role; no API path writes them).

### 24.6 Existing tables

No change to `ledger_accounts` or `accounting_event_mappings`: applied accounts and rules are ordinary rows (created through the existing
domain methods, so their checks, triggers and events apply). The apply takes `company_chart_profiles` `FOR UPDATE` (MS-R7).

| Checkpoint | Migration | Content |
|---|---|---|
| C11a | `MappingSetTemplates` | §24.2–§24.5, guard, grants |

### 24.7 As-built (C11a, migration `20261224174318_MappingSetTemplates`)

| Design | As built |
|---|---|
| `mapping_set_templates.chart_standard` varchar(60) | two columns: `accounting_standard` varchar(20) (`IND_AS`, checked against the company profile – sprint file AB-2) and `chart_template_code` varchar(30) (`STANDARD-IND-AS`, for display) |
| account / rule columns | template accounts also carry `line_no` and `statement_classification_code` varchar(50) (used when the account is created); `account_type` is `account_type_code` varchar(20); codes are varchar(30) (`ChartCodes.MaxLength`); rules carry `line_no`; `component` is varchar(40) |
| event codes checked at load | checked at preview / apply (sprint file AB-3) |
| `applied_at` / `applied_by` | the standard audit columns `created_at` / `created_by` (+ `modified_at` / `modified_by`, never set); index `ix_company_mapping_set_applications_org` (`organization_id`, `created_at`); also `ix_company_mapping_set_applications_template_id` |
| `summary` | jsonb `{ "accounts": [ids], "rules": [ids] }` |
| grants | no table grants (Accounting Configuration's migrations carry none); append-only is enforced by trigger `company_mapping_set_applications_guard` (function `acctcfg.guard_mapping_set_application()`, error `mapping_set.application_immutable`), which refuses UPDATE and DELETE for every role (RC-02) |
| `company_chart_profiles FOR UPDATE` | the chart's advisory lock (sprint file AB-4) |

## 25. `nexora_reporting` (schema `reporting`) – operational reconciliation – Sprint 23, C11b, and other changes (written 2026-12-24, approved 2026-12-24)

Business meaning: `OperationalAccountingEvents.md` §3. Separate from the Phase 3 `reconciliation_runs` / `reconciliation_differences`
(projection ↔ Engine), which stay unchanged (O14). Owner `nexora`, runtime role `nexora_reporting_app`.

### 25.1 `operational_reconciliation_runs`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | `ux_operational_reconciliation_runs_running` UNIQUE (`organization_id`) WHERE `outcome = 'Running'`; `ix_…_org_started` (`organization_id`, `started_at` DESC) |
| trigger | varchar(10) | No | | `ck_…_trigger`: `Scheduled` / `Manual` |
| outcome | varchar(10) | No | `'Running'` | `ck_…_outcome`: `Running` / `Matched` / `Drift` / `Failed` |
| window_from, window_to | date | No | | document-date window of check D |
| documents_checked, differences_documents, differences_stock, differences_payable, differences_open_items, differences_stock_legs | int | No | 0 | counts per check (D, S, M, O, K) |
| stock_expected, stock_gl, payable_expected, payable_gl, accrual_unbilled, accrual_gl | numeric(19,4) | Yes | | company totals (S, M; J information) |
| open_exceptions, pending_events | int | No | 0 | OR-R3 / OR-R4 |
| truncated | boolean | No | false | `MaxDifferences` reached |
| failure_reason | varchar(500) | Yes | | `Failed` only |
| requested_by | varchar(100) | Yes | | manual runs |
| started_at, finished_at | timestamptz | No / Yes | | |
| claimed_at | timestamptz | Yes | | **as built (C11b):** set when a worker claims the run (`UPDATE … SET claimed_at = now() WHERE id = … AND claimed_at IS NULL`, the Phase 3 run pattern); at start-up a claimed `Running` run is failed (worker restarted) |

### 25.2 `operational_reconciliation_differences`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| run_id, seq | uuid / int | No | | PK (`run_id`, `seq`); FK cascade |
| check_code | varchar(2) | No | | `ck_…_check`: `D` / `S` / `M` / `O` / `K` / `J` |
| kind | varchar(30) | No | | `ck_…_kind`: `EventMissing`, `JournalMissing`, `AnswerMissing`, `StatusMismatch`, `JournalWithoutDocument`, `DuplicateJournal`, `StockValue`, `StockAccount`, `StockLocation`, `MetalPayable`, `OpenItems`, `StockPending`, `StockFailed`, `JobWorkAccrual`, `UnbilledJobWork` (`StockAccount` / `StockLocation` / `JobWorkAccrual` / `UnbilledJobWork` are information rows, not counted as drift) |
| source_module, document_type | varchar(30) | Yes | | |
| document_id | varchar(100) | Yes | | as sent to the Engine |
| document_number | varchar(40) | Yes | | |
| source_event_id, journal_id | uuid | Yes | | |
| journal_number | varchar(40) | Yes | | |
| ledger_account_id | uuid | Yes | | with `account_code varchar(20)` |
| expected, actual, difference | numeric(19,4) | Yes | | |
| message | varchar(500) | No | | |

Runs older than `RunRetentionDays` are deleted with their differences by the existing retention worker (extended).

| Checkpoint | Migration | Content |
|---|---|---|
| C11b | `OperationalReconciliation` | §25.1–§25.2. **As built:** no GRANT statements in the migration – the schema's default privileges for `nexora_reporting_app` (as for every other Reporting table) give the runtime role its rights; column `claimed_at` added (§25.1); int count columns carry no database default (EF writes every value) |

### 25.3 Other database changes in Sprint 23 (C11)

| Database | Change |
|---|---|
| `nexora_acct_engine` / `engine` | No schema change. New read queries for `LedgerFeed.GetSourceEvents` (`processed_accounting_events` + open `posting_exceptions` + automatic journals), `GetAccountBalances` (GL rows), `VerifyOpenItems` (existing `VerifyAsync`, organisation filter added to its party-account subquery) |
| `nexora_sales`, `nexora_purchasing`, `nexora_inventory` | No schema change. Read queries over `*_accounting_events` and the posted document tables; Inventory valuation totals from `stock_pieces`, `stock_lots`, `metal_cost_pools`; Purchasing Σ `karigar_metal_balances.owed_value`, job-receipt charges and karigar bill service charges; stock legs from the `stock_status` columns of posted Sales / Purchasing documents. Indexes checked in S1 (an `ix_*_accounting_events_created` index added only if a query plan needs it) |
| User Administration | Seed row: menu item `reports.operational-reconciliation` (C11b; group *Reports*, icon `ReconciliationOutlined`, sort 95, permission `reports.reconciliation.view` – the seeder adds it to existing databases) |
| Identity, Configuration, Workflow, Party, PostgreSQL server | No schema change (Identity: service-client permission configuration only) |

---

## 26. `nexora_reporting` (schema `reporting`) – operational projections – Sprint 23, C12 (written 2026-12-25, approved 2026-12-25)

Business meaning: `OperationalReports.md` §1–§2. Owner `nexora`, runtime role `nexora_reporting_app` (rights through the schema's default
privileges – no GRANT in the migrations, as C11b). All tables carry `organization_id`; rows with a branch carry `unit_id` and are
`IUnitScoped` (branch scope); reference and board-rate rows are company-level. No foreign keys to other databases; FKs inside Reporting
`ON DELETE CASCADE` from lines to their header. Every projected row carries `seen_run_id uuid NULL` (the operational rebuild's mark – §1.5
of the sprint file) and `applied_at timestamptz` (when Reporting wrote it).

### 26.1 Changes to `reporting_companies`

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| operational_status | varchar(20) | No | `'NotLoaded'` | `ck_…_operational_status`: `NotLoaded` / `Loading` / `Live` / `Rebuilding` / `Faulted` |
| operational_loaded_at | timestamptz | Yes | | first `Live` |
| operational_last_event_at | timestamptz | Yes | | newest applied operational event (`meta.operationalDataAsOf`) |
| operational_resync_requested | varchar(200) | Yes | | comma list of record kinds to re-read (`SalesDocuments`, `Orders`, `PurchaseDocuments`, `KarigarEntries`, `Movements`, `BoardRates`, `InventoryReference`) with `operational_resync_requested_at timestamptz` (latest request time – X13 rule) |

`rebuild_runs.kind` gains `OperationalLoad` / `OperationalRebuild` (check constraint widened); `reconciliation_differences.kind` gains
`OperationalDocument`, `OperationalOrder`, `OperationalStock`, `KarigarMetal`, `BoardRate` (varchar(20) is enough; check widened);
`reconciliation_differences.detail` carries the record kind, key and field.

### 26.2 `sales_documents` (C12a)

| Column | Type | Null | Notes |
|---|---|---|---|
| document_id | uuid | No | PK |
| organization_id, unit_id | uuid | No | `ix_sales_documents_org_date` (`organization_id`, `document_date`, `document_number`); `ix_…_unit_date` |
| document_type | varchar(10) | No | `ck_…`: `Invoice` / `Return` |
| document_number | varchar(40) | No | |
| document_date | date | No | |
| posted_at | timestamptz | No | |
| party_id | uuid | Yes | named customer; walk-in invoices carry the branch's walk-in party |
| party_name | varchar(200) | No | display name (walk-in: the typed name – never the mobile) |
| is_walk_in, b2b, inter_state | boolean | No | |
| registration_type | varchar(20) | No | |
| state_code | varchar(5) | Yes | place of supply (OP-R4: no GSTIN) |
| order_number, original_document_number | varchar(40) | Yes | invoice from an order / return's invoice |
| original_document_id | uuid | Yes | |
| metal_value, value_addition, making, discount, stones, hallmarking, service_charges, taxable, cgst, sgst, utgst, igst, cess, round_off, total | numeric(19,4) | No | header as posted (returns positive here; signs applied by the report) |
| gross_weight, net_weight, fine_weight | numeric(14,3) | No | Σ lines |
| pieces | int | No | |
| tender_summary | varchar(300) | Yes | "Cash 10,000.00; Card 1,73,664.66" (built from the tenders for the register row) |
| seen_run_id, applied_at | | | §26 |

### 26.3 `sales_document_lines`, `sales_document_tenders` (C12a)

`sales_document_lines`: PK (`document_id`, `line_no`); `line_kind varchar(20)`, `tag_number varchar(40)`, `category_id uuid`,
`category_code varchar(30)`, `purity_id uuid`, `purity_code varchar(30)`, `hsn_code varchar(10)`, `tax_code varchar(30)`,
`tax_rate_percent numeric(7,4)`, `pieces int`, `gross_weight / stone_weight / net_weight / fine_weight numeric(14,3)`,
`rate_per_gram numeric(19,4)`, `metal_value, value_addition, making, stones, hallmarking, service_charge, discount, taxable, cgst, sgst,
utgst, igst, cess, line_value numeric(19,4)`; `ix_sales_document_lines_hsn` (`hsn_code`, `tax_rate_percent`).
`sales_document_tenders`: PK (`document_id`, `seq`); `mode varchar(20)`, `amount numeric(19,4)`, `bank_account_name varchar(200)`,
`advance_number varchar(40)`, `due_date date`.

### 26.4 `purchase_documents`, `purchase_document_lines` (C12a)

`purchase_documents`: as §26.2 with `document_type` `Bill` / `Return`, `supplier_bill_no varchar(60)`, `due_date date`,
`tax_treatment varchar(20)`, `taxable, tax, round_off, total numeric(19,4)` (+ `cgst, sgst, utgst, igst, cess` = Σ lines), no tender or
component columns. `purchase_document_lines`: PK (`document_id`, `line_no`); `line_kind varchar(20)` (`Metal` / `Jewellery` / `Stone` /
`Service`), `description varchar(300)`, category / purity ids and codes, `metal_id uuid`, `purity_percent numeric(7,4)`, `hsn_code`,
`tax_code`, `tax_rate_percent`, weights, `amount, cgst, sgst, utgst, igst, cess numeric(19,4)`.

### 26.5 `sales_orders`, `sales_order_lines` (C12a)

`sales_orders`: PK `order_id`; `organization_id`, `unit_id`; `snapshot_version bigint` (newest wins – OP-R2); `order_number varchar(40)`,
`order_type varchar(20)`, `status varchar(20)`, `booking_date date`, `promised_date date`, `ready_at timestamptz NULL`,
`party_id uuid NULL`, `party_name varchar(200)`, `karigar_id uuid NULL`, `karigar_name varchar(200) NULL`,
`job_order_number varchar(40) NULL`, `job_order_status varchar(20) NULL`, `rate_option varchar(10)`,
`locked_rate_per_gram numeric(19,4) NULL`, `locked_purity_code varchar(30) NULL`, `locked_net_weight, invoiced_weight numeric(14,3) NULL`,
`tolerance_percent numeric(7,4) NULL`, `est_net_weight numeric(14,3)`, `est_total, advance_held numeric(19,4)`;
`ix_sales_orders_org_status_promised` (`organization_id`, `status`, `promised_date`). `sales_order_lines`: PK (`order_id`, `line_no`);
`description`, `category_code`, `purity_code`, `est_net_weight`, `invoiced boolean`.

### 26.6 `stock_movements` (C12b)

PK `movement_id` (Inventory's `stock_movements.id`); `organization_id`, `unit_id`, `document_id uuid`, `document_type varchar(30)`,
`document_number varchar(40)`, `line_no int`, `movement_type varchar(20)`, `business_date date`, `occurred_at timestamptz`,
`piece_id uuid NULL`, `tag_number varchar(40) NULL`, `lot_id uuid NULL`, `lot_number varchar(40) NULL`, `metal_id`, `category_id`,
`purity_id uuid`, `from_location_id`, `to_location_id uuid NULL`, `pieces smallint`, `gross_weight, net_weight, fine_weight numeric(14,3)`,
`cost_value numeric(19,4)`, `valuation_method varchar(10)` (`Specific` / `Average`). Immutable: insert `ON CONFLICT DO NOTHING`; a
rebuild may correct a row. Indexes `ix_stock_movements_org_date` (`organization_id`, `business_date`, `occurred_at`),
`ix_…_piece` (`piece_id`), `ix_…_lot` (`lot_id`), `ix_…_location` (`organization_id`, `to_location_id`), (`organization_id`,
`from_location_id`), `ix_…_pool` (`organization_id`, `metal_id`, `valuation_method`, `business_date`).
On-hand and value are computed from the movements at query time (§2.5 of the sprint file); no balance table in C12 (R18).

### 26.7 `karigar_metal_entries` (C12b)

PK `entry_id` (Purchasing's `karigar_metal_ledger` id); `organization_id`, `unit_id`, `party_id`, `metal_id uuid`, `entry_date date`,
`document_type varchar(30)`, `document_id uuid`, `document_number varchar(40)`, `debit_weight, credit_weight, owed_fine_change
numeric(14,3)`, `owed_value_change numeric(19,4)`, `created_at timestamptz`; `ix_karigar_metal_entries_party` (`organization_id`,
`party_id`, `metal_id`, `entry_date`). Immutable (insert `ON CONFLICT DO NOTHING`).

### 26.8 `board_rates` (C12b)

PK `rate_id`; `organization_id`, `metal_id`, `purity_id uuid`, `purity_code varchar(30)`, `rate_date date`, `effective_at timestamptz`,
`rate_per_gram numeric(19,4)`, `source varchar(10)`, `approved_by varchar(100) NULL`, `last_event_at timestamptz`;
`ix_board_rates_org_metal_date` (`organization_id`, `metal_id`, `rate_date`, `effective_at`).

### 26.9 Inventory reference: `inventory_metals`, `inventory_purities`, `inventory_categories`, `inventory_locations` (C12b)

Company-level copies (newest wins by `last_event_at` / re-read stamp, Phase 3 reference pattern): metals (`id`, `code`, `name`, `active`);
purities (`id`, `metal_id`, `code`, `name`, `purity_percent numeric(7,4)`, `is_basis boolean`, `sort_order int`, `active`); categories
(`id`, `code`, `name`, `kind`, `hsn_code`, `active`); locations (`id`, `unit_id`, `code`, `name`, `location_type varchar(20)`,
`party_id uuid NULL` for karigar locations, `active`). Tax-region names for the GST summary: `tax_regions` (`organization_id`,
`state_code` PK part, `name`).

### 26.10 Migrations

| Checkpoint | Migration | Content |
|---|---|---|
| C12a | `OperationalDocuments` | §26.1, §26.2–§26.5, `tax_regions`, widened checks |
| C12b | `OperationalStock` | §26.6–§26.9 (reference tables except `tax_regions`) |

### 26.11 As-built (C12a, 2026-12-25)

- Migration `20261225101607_OperationalDocuments` (no GRANT statements): nine tables (`sales_documents`, `sales_document_lines`, `sales_document_tenders`, `purchase_documents`, `purchase_document_lines`, `sales_orders`, `sales_order_lines`, `sales_order_rate_locks`, `tax_regions`), the operational columns of `reporting_companies` with `ck_reporting_companies_operational_status`, widened `ck_rebuild_runs_kind` and `ck_reconciliation_differences_kind`.
- Order rate locks are a child table `reporting.sales_order_rate_locks` (one row per purity: rate, locked net weight, invoiced weight, tolerance) instead of columns on `sales_orders`.
- One running run per company and family: `ux_rebuild_runs_running` is re-created for the ledger kinds (`InitialLoad`, `Manual`, `Upgrade`) and `ux_rebuild_runs_operational_running` is new for `OperationalLoad`, `OperationalRebuild`. Both are named with `HasDatabaseName`, so EF keeps them apart.

### 26.12 As-built (C12b, 2026-12-25)

- Migration `20261225141832_OperationalStock` (no GRANT statements): seven tables `stock_movements` (check `ck_stock_movements_valuation`), `karigar_metal_entries`, `board_rates`, `inventory_metals`, `inventory_purities`, `inventory_categories`, `inventory_locations`; `ck_reconciliation_differences_kind` re-created with `OperationalStock`, `KarigarMetal`, `BoardRate`.
- Named indexes: `ix_stock_movements_org_date`, `_document`, `_piece`, `_lot`, `_to_location`, `_from_location`, `_pool`; `ix_karigar_metal_entries_party`, `_document`; `ix_board_rates_org_metal_date`.
- `karigar_metal_entries` has no `owed_fine_change` column: owed fine is derived per branch (Σ max(−balance, 0)), as in Purchasing's balances.
- Every row carries `seen_run_id` / `applied_at`; the operational sweep covers the seven tables.

## 27. Other database changes in Sprint 23 (C12)

| Database | Change | Sub |
|---|---|---|
| `nexora_sales` / `sales` | `sales_orders.snapshot_version bigint NOT NULL DEFAULT 0` (raised by every change of a non-draft order, in the domain); migration `OrderSnapshotVersion`. `sales_invoices.place_of_supply varchar(2) NULL` (R22: recorded at posting, the customer's state, else the branch's GST registration state; frozen with the posted row by `guard_sales_invoice`; no back-fill, since posted rows are immutable – an older invoice keeps null and the Reporting snapshot falls back to `customer_state_code`); migration `InvoicePlaceOfSupply`. Feed queries over `sales_invoices`, `sales_invoice_lines`, `sales_invoice_tenders`, `sales_returns` (+ lines, tenders), `sales_orders` (+ lines, rate locks, advances) – paging by id, posted / non-draft only; indexes checked in S1 | a |
| `nexora_purchasing` / `purchasing` | No schema change. Feed queries over `purchase_bills` (+ lines), `purchase_returns` (+ lines) (a) and `karigar_metal_ledger`, `karigar_metal_balances` (b) | a / b |
| `nexora_inventory` / `inventory` | No schema change. Feed queries over `stock_movements` (+ `stock_pieces.tag_no`, `stock_lots.lot_no`, pool method), `board_rates` (active) and totals from the existing summary query | b |
| User Administration | Seed rows: menu items `reports.sales-register` (100), `reports.purchase-register` (110), `reports.gst-summary` (120), `reports.order-book` (130) – C12a; `reports.stock-summary` (140), `reports.stock-ledger` (150), `reports.karigar-metal` (160), `reports.board-rate-history` (170) – C12b; `ForeignMenuPermissions` entries for the new view keys (owner `nexora-reporting`) | a / b |
| Identity, Configuration, Workflow, Party, Engine, Accounting Configuration, PostgreSQL server | No schema change (Identity: service-client permission configuration only) | – |

---

© 2026 NEXORA. All rights reserved.
