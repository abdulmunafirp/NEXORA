This file defines **Organization Management** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 1.2 Organisation management (frontend part of 1.9) |
| Service | User Administration (`nexora_useradmin`, schema `useradmin`, 7121/7122) |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Depends on | `Phase1_Overview.md`, `AuditTrail.md` |
| Decisions | D2: organisation management lives inside User Administration as its own module boundary (extractable later) · D10: one base currency per company |
| Requirements | `BaseWorkflow.md` §2.1 (organisation and branch-level access), §7 (configurable hierarchy, organisation-level isolation); plan WP 1.2 |

---

## 1. Organization Management

### 1.1 Organisation unit types (configurable hierarchy)
The levels of the hierarchy are configuration, not code, so each customer can model its own structure (§7 "the actual hierarchy should be configurable").

#### Key Entities
- **OrganizationUnitType**: a level such as Enterprise, Legal Entity, Company, Business Unit, Branch, Department, Warehouse; defines which parent types are allowed and whether units of this type are *financial entities* (own a base currency and books).

#### Workflow / Process
1. Seed (all environments): Enterprise → Legal Entity → Company → Business Unit → Branch → Department / Warehouse with the parent rules below.
2. An administrator with `admin.organization.configure` can add types, rename them, change allowed parents, or deactivate unused types.

| Seeded type | Code | Allowed parent types | Financial entity |
|---|---|---|---|
| Enterprise | `ENTERPRISE` | none (root) | No |
| Legal Entity | `LEGAL_ENTITY` | Enterprise | No |
| Company | `COMPANY` | Legal Entity, Enterprise | **Yes** |
| Business Unit | `BUSINESS_UNIT` | Company | No |
| Branch | `BRANCH` | Company, Business Unit | No |
| Department | `DEPARTMENT` | Company, Business Unit, Branch | No |
| Warehouse | `WAREHOUSE` | Company, Business Unit, Branch | No |

#### Business Rules
- Type codes: letters (A–Z, a–z), digits, `-` and `_`, max 50; stored as typed (only trimmed), unique ignoring letter case, immutable after creation
- A type in use by any unit cannot be deactivated, and its *financial entity* flag cannot change.
- Exactly one type is the root type (no allowed parents).

#### Table Design

TableName :organization_unit_types

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| code | Stable type code, e.g. `COMPANY` | varchar(50) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| is_root | Root type of the hierarchy | boolean | Yes | false | |
| is_financial_entity | Units of this type hold a base currency and own accounting data | boolean | Yes | false | |
| sort_order | Display order | integer | Yes | 0 | |
| active | Whether the record is active (replaces the text `status`, next_step.md 2026-11-21) | boolean | Yes | true | |

TableName :organization_unit_type_parents

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| type_id | Child type | uuid | Yes | | organization_unit_types |
| parent_type_id | Allowed parent type | uuid | Yes | | organization_unit_types |

Primary key (`type_id`, `parent_type_id`). Not auditable (changes are audited through the type).

### 1.2 Organisation units (hierarchy)
#### Key Entities
- **OrganizationUnit**: one node of the hierarchy (an enterprise, a company, a branch, ...), with code, names, type, parent, status and, for financial entities, the base currency.
- **Currency**: ISO 4217 reference list (seeded) used to validate base currencies.

#### Workflow / Process
1. Create: choose type and parent → validate parent type rules → save as `Active` → publish `OrganizationCreatedV1` and `AuditRecordedV1` (`admin.organization.created`) in the same transaction.
2. Edit: names, legal name, tax/registration number, addresses (typed, see the address tables below), base currency (see rules) → `OrganizationUpdatedV1` + audit with previous/new values.
3. Deactivate / reactivate → `OrganizationStatusChangedV1` + audit.
4. Read: full tree (`GET /api/v1/organizations/tree`), single unit, children, search by code/name.
5. gRPC `OrganizationService` for other services: `GetOrganization`, `GetDescendants(unitId)` (used by data scopes), `IsUserAssigned(userId, organizationId)` (for other services; the organisation switch uses Identity's local copy of the assignments, `IdentityAndAuthentication.md` §1.12).

#### Business Rules
- Exactly one active root unit (Enterprise) per installation in Phase 1.
- `code` unique across the installation ignoring letter case; letters (A–Z, a–z), digits, `-` and `_`, max 50; stored exactly as typed (only trimmed, never upper- or lower-cased); immutable after creation
- A unit's type must allow the parent's type; the root has no parent.
- **Financial entities** (Company) must have a `base_currency_code`; other types must not.
- Base currency may change only while `currency_locked` is false. In Phase 1 nothing locks it; from Phase 2 Accounting locks it when the first journal is posted (event to be defined in the Phase 2 sprint files).
- **Deactivation** is blocked while the unit has active children (Q9) or active user assignments; no physical delete.
- **Re-parenting** is not supported in Phase 1 (Q9).
- `path` (materialised path of ids) and `depth` are maintained by the service for fast subtree queries.

#### Table Design

TableName :organization_units

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| type_id | Unit type | uuid | Yes | | organization_unit_types |
| parent_id | Parent unit (null for the root) | uuid | No | | organization_units |
| code | Unique unit code | varchar(50) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| legal_name | Registered legal name (financial entities and legal entities) | varchar(300) | No | | |
| registration_number | Company / tax registration number | varchar(100) | No | | |
| base_currency_code | ISO 4217 base currency (financial entities only) | char(3) | No | | currencies |
| currency_locked | Base currency can no longer change | boolean | Yes | false | |


| path | Materialised path `/rootId/.../id/` | varchar(1000) | Yes | | |
| depth | Level in the tree (root = 0) | integer | Yes | 0 | |
| active | Whether the record is active (replaces the text `status`, next_step.md 2026-11-21) | boolean | Yes | true | |

Indexes: unique (`lower(code)`), (`parent_id`), (`path` varchar_pattern_ops). The former free-text `address` column moved to the reusable address tables below

TableName :address_types

Reusable lookup of address purposes (next_step.md 2026-11-21). The same three address tables exist in every service that stores addresses (shared BuildingBlocks mapping `ApplyNexoraAddressModel`); owners link through their own table.

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| code | Primary key: `REGISTERED`, `BILLING`, `SHIPPING`, `CORRESPONDENCE` (seeded) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| applies_to | Owner kinds that may use the type, comma-separated (`Organization`, `Party`, `Customer`) | varchar(200) | Yes | | |
| sort_order | Display order | integer | Yes | | |
| active | Selectable for new addresses | boolean | Yes | true | |

TableName :addresses

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| line1 | Address line 1 | varchar(200) | Yes | | |
| line2 | Address line 2 | varchar(200) | No | | |
| city | City | varchar(100) | No | | |
| region | State / province / emirate | varchar(100) | No | | |
| postal_code | Postal code | varchar(20) | No | | |
| country_code | ISO 3166-1 alpha-2 country (stored upper-case) | char(2) | No | | |
| created_at, created_by, modified_at, modified_by | Audit fields | | | | |

TableName :organization_unit_addresses

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_unit_id | Owner unit (cascade delete) | uuid | Yes | | organization_units |
| address_type_code | Purpose of the address | varchar(30) | Yes | | address_types |
| address_id | The address row (one link per address) | uuid | Yes | | addresses |

Indexes: unique (`organization_unit_id`, `address_type_code`) – at most one address per type per unit; unique (`address_id`).

Rules:
- A unit has any number of addresses, at most one per address type; the type must be active and apply to `Organization` (a type the unit already uses stays allowed after it is deactivated).
- Create and update take `addresses[]` (`addressTypeCode`, `line1`, `line2`, `city`, `region`, `postalCode`, `countryCode`). On update, leaving `addresses` out keeps the current addresses; a list (also empty) replaces them: kept types are updated in place, new types added, the rows of removed types deleted.
- An address-only change still checks and bumps the unit's row version (stale → 409 `concurrency_conflict`) and is audited (`addresses` in previous/new values) with `OrganizationUpdatedV1` (`ChangedFields` contains `addresses`).
- `GET /api/v1/organizations/address-types` lists the types for organisation units in display order.
- Migration: every former non-blank free-text address became a `REGISTERED` address (first 200 characters in line 1, the rest in line 2).
TableName :currencies

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| code | ISO 4217 alphabetic code (primary key) | char(3) | Yes | | |
| name | Currency name | varchar(100) | Yes | | |
| minor_units | Decimal places (informational; money is stored as numeric(19,4), D10) | smallint | Yes | 2 | |
| active | Selectable for new companies | boolean | Yes | true | |

Seeded reference data; not auditable.

### 1.3 Development sample hierarchy
#### Workflow / Process
- In the `Development` environment only, the seeder creates: `NEXORA Group` (Enterprise) → `NEXORA Holdings` (Legal Entity) → `NEXORA Trading` (Company, base currency from `Seed:SampleBaseCurrency`) → branches `HQ` and `DXB`, department `FIN`, warehouse `WH1`.

#### Business Rules
- Never seeded outside Development. The seeder is idempotent (matches on `code`).
- The base currency of the sample company comes from configuration (`Seed:SampleBaseCurrency`), not code; if it is not set, the sample company is not seeded and a warning is logged.

#### Table Design
No additional tables.

### 1.4 Permissions, events and UI
#### Key Entities
| Permission | Use |
|---|---|
| `admin.organization.view` | Tree, details, search |
| `admin.organization.create` | Create units |
| `admin.organization.edit` | Edit units |
| `admin.organization.deactivate` | Deactivate / reactivate |
| `admin.organization.configure` | Manage unit types |

| Event | Payload (besides standard metadata) |
|---|---|
| `OrganizationCreatedV1` | `UnitId`, `ParentId`, `TypeCode`, `Code`, `Name`, `BaseCurrencyCode`, `IsFinancialEntity` |
| `OrganizationUpdatedV1` | `UnitId`, changed fields |
| `OrganizationStatusChangedV1` | `UnitId`, `Status` (`Active` / `Inactive` – V1 wire format; the table stores the boolean `active`) |

#### Workflow / Process
- UI `Administration → Organisations`: tree on the left (Ant Design `Tree`), detail form on the right; create child from a node; status tag; type management on a separate tab (`admin.organization.configure`).

#### Business Rules
- Menu entries and buttons follow effective permissions; the API enforces every check.

#### Table Design
None.

---

## 2. Acceptance criteria
- The seeded types enforce parent rules (e.g. a Branch cannot be created under a Department → 400).
- A Company without base currency → 400; a Branch with base currency → 400.
- Deactivating a unit with active children → 409; after deactivating the children it succeeds and emits `OrganizationStatusChangedV1`.
- Every create/edit/status change produces an audit record with previous and new values.
- `GetDescendants` returns the full subtree used by data scopes.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Keep organisation code in its own module folder inside User Administration (D2: extractable later); no other module reads its tables directly
- Never hardcode the hierarchy levels in business logic; use unit types and the `is_financial_entity` flag
