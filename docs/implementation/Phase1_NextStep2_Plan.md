# Phase 1 – next_step.md (2026-11-21): data-model standardisation – execution plan

Source: `docs/requirements/next_step.md` (four requests). Procedure per checkpoint (context.md §2): zip snapshot →
change → full non-incremental build (0 errors / 0 warnings) → frontend tsc/lint/build/rule check → complete runtime
suite with `-IncludeOutageTests` → checkpoint log entry → **wait for the user's review**. No unit tests (CLAUDE.md).

---

## 1. Findings (current state)

### 1.1 Activation fields (request 1)

| Service / table | Column today | Values | Change |
|---|---|---|---|
| useradmin.users | `status` varchar | Active / Inactive | → `active boolean` |
| useradmin.organization_units | `status` varchar | Active / Inactive | → `active boolean` |
| useradmin.organization_unit_types | `status` varchar | Active / Inactive | → `active boolean` |
| useradmin.roles | `status` varchar | Active / Inactive | → `active boolean` |
| useradmin.permissions | `is_active` | bool | → `active` |
| useradmin.menu_items | `is_active` | bool | → `active` |
| useradmin.currencies | `is_active` | bool | → `active` |
| identity.identity_users | `is_active` | bool | → `active` |
| config.setting_definitions | `is_active` | bool | → `active` |
| config.organization_states | `is_active` | bool | → `active` |

**Not changed (unrelated status fields):** `useradmin.users.identity_status` (Pending / Provisioned – provisioning
state), `sample.sample_items.status` (Created / Acknowledged – lifecycle), `wolverine.*.status` (framework tables),
session "active" (computed from expiry, not a column), audit records already written (immutable – old records keep
`status` in their previous/new values; new records use `active`).

### 1.2 `is_system_bootstrap` (request 2)
`useradmin.users.is_system_bootstrap` → `system_defined`; C# `IsSystemBootstrap` → `SystemDefined`; DTO/API
`isSystemBootstrap` → `systemDefined`; frontend user model and drawer/columns.

### 1.3 Code fields (request 3)

| Code field | Rule today | Normalisation today |
|---|---|---|
| Menu item code (`MenuItem`, `MENU_CODE_PATTERN`) | `^[a-z][a-z0-9.-]{1,99}$` – **uppercase rejected** | none |
| Organisation unit code, unit type code | `^[A-Z0-9_-]{1,50}$` | forced to UPPERCASE (backend + form `normalize`) |
| Role code | `^[A-Z][A-Z0-9_-]{1,49}$` | forced to UPPERCASE (backend + form `normalize`) |
| Currency code | ISO 4217 reference data, not user-entered | – (unchanged) |
| Permission keys, setting keys | lowercase dotted *keys* defined in code, not Code fields | – (unchanged) |

### 1.4 Address (request 4)
`useradmin.organization_units.address varchar(500)` free text; used by the organisation DTO, create/update
commands + validators, audit snapshot, `OrganizationFields.tsx`. No Party or Customer module exists yet.

---

## 2. Decisions (confirmed by the user 2026-11-21: all ★ defaults accepted – final)

| # | Topic | Options |
|---|---|---|
| NS2-1 | Code casing | ★ **All user-entered Code fields** (menu, organisation unit, unit type, role) accept A–Z, a–z, 0–9 and their existing punctuation, are **stored exactly as typed** (no upper- or lower-casing anywhere), uniqueness **case-insensitive** (`lower(code)` unique index). / Only the menu code changes; the others keep forcing uppercase. |
| NS2-2 | Address placement | ★ Reusable **Address building block** (domain entity + EF mapping + validator + DTO in BuildingBlocks); each service gets its own `addresses` table in its own database, linked to owners through **per-owner link tables with real foreign keys** (`organization_unit_addresses` now; `party_addresses` / `customer_addresses` added later in their own services). Keeps database-per-service. / One central `useradmin.addresses` table with `owner_type` + `owner_id` (no real foreign key; other services would have to call User Administration). |
| NS2-3 | Contracts | ★ REST APIs and the internal gRPC `organization.proto` switch to `active` (bool). Integration events keep their **V1** shape (`OrganizationStatusChangedV1.Status`, `UserIdentityProvisionedV1.IsBootstrap`) – changing them needs V2 events per the event-versioning rule. / Also introduce V2 events now. |
| NS2-4 | Address shape | ★ Several addresses per owner, each with an **address type** from a lookup table `address_types` (seed: REGISTERED, BILLING, SHIPPING, CORRESPONDENCE; `applies_to` for future owners), at most one address per type per owner. Fields: line 1 (required), line 2, city, state/region, postal code, country (ISO 3166-1 alpha-2, optional). Existing free text migrates to a REGISTERED address (line 1; longer text split into line 2). |

---

## 3. Checkpoints

### C1 – Activation field → `active` (request 1)
- Domain: `Status` string / `IsActive` → `bool Active` on User, OrganizationUnit, OrganizationUnitType, Role,
  Permission, MenuItem, Currency, IdentityUser, SettingDefinition, KnownOrganization; remove `UserStatus`,
  `OrganizationStatus`, `RoleStatus` constants (keep the activate/deactivate methods and their rules).
- EF: mappings + one migration per service (UserAdmin, Identity, Configuration) that **converts data**
  (`active = status = 'Active'`, rename `is_active` → `active`), indexes / filters that used `status` rebuilt.
- Application/API: DTOs `status` / `isActive` → `active`; list filters `status=Active` → `active=true`
  (Users, Roles, unit types, organisations, currencies `activeOnly` stays), sort keys, export columns, audit
  previous/new values, gRPC `OrganizationInfo.active` (NS2-3).
- Frontend: models, columns, status tags/filters, drawers, unit tree, role actions, menu config, settings.
- Runtime tests: every suite that reads `status` / `isActive` (≈130 references) updated to `active`.

### C2 – `is_system_bootstrap` → `system_defined` (request 2)
Column rename migration (data preserved), domain/repository/DTO/API/frontend rename; event field unchanged (NS2-3).

### C3 – Code fields (request 3)
Backend regexes and normalisers per NS2-1, case-insensitive unique indexes (migration), lookups by code made
case-insensitive (e.g. `typeCode` search), frontend patterns and removal of the `normalize` upper-casing,
runtime tests for mixed-case codes and case-insensitive duplicates.

### C4 – Address (request 4)
BuildingBlocks address model; UserAdmin migration: `address_types`, `addresses`, `organization_unit_addresses`
(FKs, unique owner + type), data migration of the free-text column, then drop `organization_units.address`;
organisation DTO `addresses[]`, create/update commands with validation, audit snapshot; frontend address list
editor in the organisation detail panel / create dialog; `GET /api/v1/address-types`; runtime tests.

### C5 – Close-out
Docs (`context.md`, `docs/phase1_chk.md` new section, sprint specs where field names changed), final full build
and runtime suite.

---

## 4. Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| C1 | 2026-11-21 | **Done, awaiting review.** Snapshot `YOA-pre-NS2-C1-20261121-070750.zip`. Full non-incremental build 0 errors / 0 warnings; frontend tsc, lint (0 warnings), build and rule check (0 violations) clean. Migrations `StandardizeActiveFlag` in UserAdmin (data converted: `active = status = 'Active'`), Identity and Configuration (renames). Shared frontend `ActiveTag` + `activeColumn` (filter values `true`/`false`, API filter/sort key `active`). gRPC `OrganizationReply.status` (8) reserved → `bool active = 11`; event `OrganizationStatusChangedV1.Status` unchanged (`OrganizationStatusValues.From`). Runtime: full run 128/149, then the affected suites re-run after the test fixes: Users 10/10, DataTable 7/7, Authorization 14/15, Regression 14/15, Organization 1/12. Remaining failures are all environmental: OR-01..12 (known – audit trail wiped by `clean-test-data.ps1`, OR-01 aborts before its setup values are set, so later OR tests cascade), R4 + AZ-15 (Redis outage tests: the running Garnet process, PID 14816 started 2026-11-20, could not be stopped by the test kit – likely started elevated or from another session). Audit records written before C1 keep `status` in previous/new values (immutable). |
| C2 | 2026-11-21 | **Done, awaiting review.** Snapshot `YOA-pre-NS2-C2-20261121-074922.zip`. `useradmin.users.is_system_bootstrap` → `system_defined` by migration `RenameSystemDefined` (column rename, data kept); `User.SystemDefined`, `UserDto.systemDefined`, bootstrap audit value `systemDefined`, frontend `UserDetail.systemDefined`, runtime tests and `docs/sprints/UserManagement.md` updated; event field `UserIdentityProvisionedV1.IsBootstrap` unchanged (NS2-3). Full non-incremental build 0/0; frontend tsc, lint, build, rule check clean. Runtime full run **136/149** – the 13 failures are the environmental ones recorded at C1 (OR-01..12 audit trail wiped; R4 + AZ-15 Garnet cannot be stopped by the test kit); no other failures. |
| C3 | 2026-11-21 | **Done, awaiting review.** Snapshot `YOA-pre-NS2-C3-20261121-080816.zip`. Menu, organisation unit, unit type and role codes accept A–Z and a–z and are stored as typed (only trimmed; `NormaliseCode` no longer upper-cases; regexes `^[A-Za-z]…`); repository lookups by code compare `lower(code)`; migration `CaseInsensitiveCodes` replaces the four exact unique indexes with unique expression indexes `ux_<table>_code_ci` on `lower(code)` (existing codes unchanged); frontend patterns/messages updated and the forced `toUpperCase()` removed from the unit, unit-type and role forms. Currency codes (ISO 4217), permission and setting keys unchanged (not user-entered Code fields). Tests: AZ-04 (mixed-case role code kept, duplicate in another case → 409), AZ-08 (upper-case menu code kept, duplicate in another case → 409) pass; OR-04 extended the same way but cannot run on the current databases (OR-01 cascade). Verified in the database: the four `ux_*_code_ci` indexes exist and units created in this run kept lower-case letters (e.g. `RT-a92674-CO2`). Full build 0/0; frontend checks clean. Runtime **136/149** – only the environmental OR-01..12, R4, AZ-15. |
| C4 | 2026-11-21 | **Done, awaiting review.** Snapshot `YOA-pre-NS2-C4-20261121-083217.zip`. BuildingBlocks: `Domain/Addresses` (`Address` entity with validation, `AddressType` lookup + `AddressTypeCodes`/`AddressOwnerKinds`, standard types), `Application/Addresses` (`AddressInput`, `AddressDto`, `AddressTypeDto`, `AddressInputValidator`, `AddressListRules`), `Infrastructure/Persistence/AddressModel` (`ApplyNexoraAddressModel()`: `address_types` seeded + `addresses` in the calling service's schema). User Administration: link entity `OrganizationUnitAddress` (table `organization_unit_addresses`, FKs to unit (cascade), address (cascade from the address) and `address_types.code` (restrict); unique (unit, type) and (address)); `OrganizationUnit.ReplaceAddresses` (update in place / add / remove, removed rows deleted); create/update take `addresses[]` (update: omitted = unchanged, list = replace), audit value `addresses`, address-only changes bump the unit row version (`MarkChanged`, so stale versions → 409); `GET /api/v1/organizations/address-types`; DTO `addresses[]` ordered by type. Migration `AddReusableAddresses` moves every non-blank free-text address to a REGISTERED address (line 1 / overflow line 2; > 400 characters stops the migration) and drops `organization_units.address`; Down restores the text. Verified the move SQL in a rolled-back transaction (trim, 250 chars → 200 + 50). Frontend: `AddressListField` (form list, one entry per type, types from the API) replaces the address textarea in the create dialog and the detail form. New runtime suite **DataModel DM-01..DM-04** (active flag, system_defined, codes, addresses) 4/4. Full build 0/0; frontend checks clean. Runtime **140/153** – only the environmental OR-01..12, R4, AZ-15. |
| Review C1–C4 | 2026-11-21 | Full diff review against the pre-C1 snapshot plus an independent review. **Fixed:** (1) null entry in `addresses[]` → 500 (now 400 `address.required`); (2) `active` mapped with DB default true but CLR default false – an explicit `false` on insert would have been replaced by `true` (`HasSentinel(true)` on all nine mappings; no model/migration change); (3) `tools/local-dev/clean-test-data.ps1` still used `is_system_bootstrap` and left orphan address rows; (4) `AddressListField` disabled the wrong types when an entry had no type yet; (5) an address edit that only moved a value between fields (e.g. line 2 → city) was not saved – the change check used the one-line audit summary (now field-exact JSON); (6) menu codes were not trimmed like other codes; (7) seeders compared codes case-sensitively (could insert a case variant and fail startup on the `lower(code)` index); (8) country codes with surrounding spaces rejected; (9) a unit holding an address of a later-deactivated type could not be edited. Tests added to DM-03/DM-04. Full build 0/0, frontend checks clean, `has-pending-model-changes` clean for all three services; runtime **140/153** – only the environmental OR-01..12, R4, AZ-15. **Not fixed (pre-existing, unchanged behaviour):** two simultaneous creates with codes differing only in case → the second gets 500 from the unique index instead of 409 (no unique-violation → 409 mapping exists anywhere; same as before for exact duplicates). |
| Fixes after review | 2026-11-21 | Snapshot `YOA-pre-NS2-fixes-20261121-100517.zip`. **Duplicate keys:** `BuildingBlocks.Infrastructure/Persistence/UniqueViolations` turns a PostgreSQL unique violation (23505) into `ConflictException` (409) inside `EfOutboxUnitOfWork`, with per-service constraint → code maps (User Administration: username, email, role code/name, unit/unit-type/menu codes, address type per unit; Sample: item name) so a concurrent duplicate answers exactly like the handler's own check; `GlobalExceptionHandler` maps any other unique violation to 409 `duplicate` (constraint names never exposed). New test DM-05 (8 simultaneous creates of one code in different letter cases → one 201, seven 409 `organization.code_duplicate`, no 500; the log shows one rejection came from the database index). **Redis outage tests (R4, AZ-15):** root cause was a missing `garnet.pid` – `stop-redis.ps1` deleted it even when stale and `start-redis.ps1` did not rewrite it for an already running Garnet, so the tests could never stop Redis; `start-redis.ps1` now always records the PID and `stop-redis.ps1` falls back to the port owner only if it is garnet-server started with NEXORA's own `garnet.conf` (isolation rule kept). **OR-01..12:** shared ids moved out of OR-01 into the suite setup (one failed assertion no longer cascades); OR-01's bootstrap-audit check expects exactly one record when the audit trail (by `recorded_at`) reaches back to the bootstrap creation, otherwise zero (trail reset by `clean-test-data.ps1` or retention) – never two. Full build 0/0; runtime **154/154 incl. outage tests**. |
| C5 | 2026-11-21 | **Done – round complete, awaiting the user's final review.** Snapshot `YOA-pre-NS2-C5-20261121-112858.zip`. Sprint specs updated: `UserManagement.md` (`active`, `system_defined`, `active` filter), `OrganizationManagement.md` (`active` on units and types, code rules, unique `lower(code)`, new tables `address_types` / `addresses` / `organization_unit_addresses` with rules, address migration, event wire format), `RolePermissionManagement.md` (`active` on roles, permissions, menu items; role and menu code rules), `IdentityAndAuthentication.md` and `ConfigurationSettings.md` (`active`); `Phase1_Configuration_Service.md` and `Local_Development_Setup.md` (Redis PID handling). `docs/phase1_chk.md`: new section **14 Data-model standardisation** (14.1–14.12), clean-up renumbered to 15 with the new test objects (146 checkboxes). Final full non-incremental build 0/0; frontend tsc, lint, build, rule check clean; runtime **154/154 incl. outage tests**. |
