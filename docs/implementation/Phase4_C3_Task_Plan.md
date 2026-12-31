# Phase 4 – Checkpoint C3 Execution Task Plan: Inventory Service, Masters and Board Rates

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 18, **C3** |
| Status | **G1-C3 approved 2026-12-18.** Gates: **G1-C3** (this plan with decisions V1–V15 and cross-service changes E-C3-1..10 in §7, **and** the sprint files `InventoryMasters.md` / `BoardRates.md` and `Phase4_Database_Design.md` §8–§9 written with it) → implementation → **G3-C3** (results review) |
| Specification | `docs/sprints/InventoryMasters.md`, `docs/sprints/BoardRates.md` (written 2026-12-18, awaiting review), `Phase4_Database_Design.md` §8–§9, `Phase4_Overview.md` §4 |
| Depends on | C1 (Party service: `PartyLookup`, job-worker parties; it is also the service template), C2 (G3-C2 approved 2026-12-18 with 569/569): tax codes, HSN / SAC, `TaxService.GetCodes`, `general.time-zone` handling; Workflow approvals (2A); Configuration settings; Audit |
| Scope | New **Inventory** service (skeleton, wiring, catalogues); metals, purities, item categories, designs, warehouses / locations, template; board rates (entry, derivation, approval option, history), rate locks, `RateService` and `CategoryLookup` gRPC; Accounting Configuration tax-usage projection; the approved G3-C2 follow-up **R-C2-a**; App *Inventory* menu with four screens. **Not in C3:** stock (C4), design photos (C5, V9), Sales / Purchasing callers (C5 / C8), Reporting projections (C12), Docker / IIS (deferred, D7) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-18, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Latest service template is **Party** (`Api/src/Services/Party`: Api / Application / Domain / Infrastructure; catalogues in `PartyCatalogs.cs`, ports in `PartyPorts.cs`, organisation projection + back-fill, migrations / seeders at start-up, runtime role) | Inventory is cloned from it |
| F2 | Identity `ServiceTokens:Clients`: `nexora-engine`, `nexora-reporting`, `nexora-identity`, `nexora-notification`, `nexora-party` | Add `nexora-inventory` (E-C3-2) |
| F3 | `PartyLookup` requires the service permission `parties.party.lookup` for service tokens | Granted to `nexora-inventory` for karigar locations |
| F4 | `TaxService.GetCodes` answers service tokens holding `accounts.tax.resolve` (C2 T12); no client holds it yet (open risk R-C2-b) | `nexora-inventory` becomes the first holder (V6); service-token reads get tested |
| F5 | Workflow contracts `ApprovalRequestedV1` / `ApprovalCompletedV1` / `ApprovalRejectedV1`; `Workflow:TransactionTypes` lists only `accounts.*`; the Engine ignores types that are not its own (`JournalApprovalTypes.IsEngineType`) | `inventory.board-rate` added by configuration (E-C3-6); no Engine change |
| F6 | No service maps a guard-trigger error (`P0001`) to an HTTP answer; `GlobalExceptionHandler` maps only `23505`. A trigger reached through the API is a **500** (R-C2-a) | Shared mapping + business date passed to the trigger (V12, E-C3-4) |
| F7 | Document owner routing goes only to the Engine (`Documents:EngineAddress`); C1 K3 deferred owner routing to C5 | Design photos follow in C5 (V9) |
| F8 | Code formats with `{SEQ:n}` are rendered in `Party.Application/Parties/PartyRules.cs` with a `party_code_sequences` row lock; the Engine's gapless document formatter is separate | Design codes need the same renderer → moved to BuildingBlocks (V13, E-C3-10) |
| F9 | Accounting Configuration computes the company's local date from `general.time-zone` (C2 T1) | Inventory uses the same rule for `rate_date` (`BoardRates.md` §1.1) |
| F10 | Ports 7221 / 7222 and `nexora_inventory` are reserved by P4-Q24; local wiring lives in `tools/local-dev/*`, gateway `ocelot*.json`, runner `Invoke-RuntimeTests.ps1` + `RuntimeTestKit.ps1` | Extended as in C1 (E-C3-7); port check in S1 |

## 1. Deliverables

1. **Inventory service** (`Api/src/Services/Inventory`, 4 projects), migration `Initial` (§8 of the database design), catalogues
   (permissions `inventory.master.view|configure`, `inventory.rate.view|configure|approve|lock`; settings
   `numbering.design.format`, `inventory.rate.rounding`, `inventory.rate.approval-required`), organisation projection + back-fill,
   health, OpenAPI with samples.
2. **Masters** (`InventoryMasters.md`): metals, purities, categories, designs, warehouses / locations, `apply-template`
   (`Inventory/inventory-template-in.json`), exports, form options, audit, `ItemCategoryChangedV1`.
3. **Board rates** (`BoardRates.md`): entry with derivation, preview, today grid, history, approval through Workflow, rate locks,
   Redis cache, `BoardRateChangedV1`.
4. **gRPC** `RateService` (`GetRate`, `GetRates`, `LockRate`, `GetLock`) and `CategoryLookup.GetCategories`
   (`Protos/inventory/v1/*.proto`).
5. **Accounting Configuration**: `tax_code_usages` projection (migration `TaxCodeUsages`), `ItemCategoryChangedV1` consumer,
   `tax.code_in_use` / `tax.hsn_in_use` checks extended to categories.
6. **R-C2-a fix** (V12): business date passed to guard triggers; shared `P0001` → 409 mapping.
7. **App**: menu *Inventory*; pages Metals and purities, Item categories, Designs, Warehouses and locations, Board rates;
   `inventoryService.ts`, `boardRateService.ts`; help; both `routes.json`.
8. **Tests**: `InventoryMasters.Tests.ps1` IM-00..IM-08, `BoardRates.Tests.ps1` BR-00..BR-10, TX-13 (R-C2-a); GrpcProbe commands
   `rates` and `categories`; count / menu updates in closed suites.
9. **Docs**: sprint files' as-built notes, database design deviations (if any), overview change log, `Local_Development_Setup.md`,
   plan §19.

## 2. Design

### 2.1 Service layers

| Layer | Content |
|---|---|
| Domain | `Metal`, `Purity`, `ItemCategory`, `Design`, `Warehouse`, `Location`, `BoardRate`, `RateLock`; `RateDerivation` (pure: basis × purity / basis purity, rounding step, `AwayFromZero`); rule constants and error codes |
| Application | Commands (create / update / status per master, apply template, enter rates, apply approval answer, lock rate), queries (lists, exports, form options, today grid, history, rate at time, lock), validators (FluentValidation), ports `ITaxCatalog` (→ `TaxService.GetCodes`, cached briefly), `IPartyFacts` (→ `PartyLookup.Get`), `IBusinessClock` (company local date from `general.time-zone`), `IRateCache` |
| Infrastructure | `InventoryDbContext` (schema `inventory`, runtime role, owner connection for migrations), repositories, `design_code_sequences` allocator (no EF composition, C1 F4), `UniqueViolations` mappings, Wolverine outbox / inbox, Workflow answer consumers (filter `inventory.*` types), organisation consumers + back-fill, gRPC clients with the service token |
| Api | `InventoryMastersController` (metals, purities, categories, designs, warehouses, locations, template, form), `BoardRatesController` (board-rates, preview, today, rate, rate-locks), `RateGrpcService`, `CategoryLookupGrpcService` |

### 2.2 Rate entry (one transaction + outbox)

```
EnterRates(metal, effectiveAt?, entries[], note?)
 1. now = clock; effectiveAt = effectiveAt ?? now; rateDate = local date (general.time-zone) of effectiveAt
    effectiveAt < now − tolerance, or local date of effectiveAt ≠ local date of now        → 400 rate.effective_invalid
 2. purities active and of the metal; rates > 0, ≤ 4 decimals                             → 400 rate.purity_invalid / rate.invalid
 3. rows = entries as Manual
 4. basis entered → for each active Derived-mode purity ≠ basis without a Manual row in this entry or earlier today (any status
    except Rejected): Derived row = round(basis × p% / basis%, step), basis_rate_id = basis row
 5. status = approval-required ? PendingApproval : Active; entry_id shared
 6. Active → BoardRateChangedV1 per row, audit inventory.rate.entered (one record, rows listed), cache key removed after commit
    Pending → ApprovalRequestedV1 (inventory.board-rate, TransactionId = entry_id, Amount = basis rate, summary "XAU 24K 18 Dec")
```

`ApprovalCompletedV1` (type `inventory.board-rate`, inbox): rows of the entry → `Active`, `approved_by` / `approved_at`, events,
audit `inventory.rate.approved`. If the entry's rate date has passed when the approval arrives, the rows still become `Active`
(history), but they serve only their own day. `ApprovalRejectedV1` → `Rejected`, audit.

### 2.3 Rate at a time and locks

`GetRate(org, purity, at)`: local date of `at` → cache `rates:{org}:{date}` (all Active rows of the day, ordered) → row with the
latest `effective_at ≤ at`; none → `rate.missing` (REST 422, gRPC `FailedPrecondition` `"rate.missing: …"`, the C2 AB-4
convention). `LockRate`: `at` ≤ now + tolerance; reads the rate as above; inserts `rate_locks` or returns the existing lock for
(owner type, owner id, purity) (`ux_rate_locks_owner`, race → re-read). Locks never read the cache for the insert decision.

### 2.4 Category tax validation and usage (V5, V6)

Save of a category with an HSN / SAC code or a tax code → `ITaxCatalog.GetCodesAsync(org)` (gRPC, service token, 30 s in-process
cache per company) → checks of `InventoryMasters.md` §1.3; unavailable → 503 `dependency_unavailable`, nothing saved. Every committed
change publishes `ItemCategoryChangedV1(CategoryId, OrganizationId, Code, Kind, HsnCode, TaxCodeId, Active, Change, OccurredAt)`.
Accounting Configuration upserts `tax_code_usages` when `OccurredAt` is newer, and its deactivation commands for tax codes and HSN
codes add a usage check against the active rows.

### 2.5 R-C2-a (V12)

1. The unit of work of Accounting Configuration sets `SET LOCAL nexora.business_date = '<company local date>'` in transactions that
   change rate versions (the date the application rule already used). Migration `RateGuardBusinessDate` changes
   `acctcfg.guard_tax_rate_version()` to compare with `coalesce(nullif(current_setting('nexora.business_date', true), '')::date,
   current_date)`. Application rule and trigger now agree; direct SQL keeps the UTC backstop.
2. BuildingBlocks `GlobalExceptionHandler`: a `P0001` whose message starts with `"<code>: "` (lower-case dotted code) answers
   **409** with that code and the message; other `P0001` answer 409 `record_immutable`. Applies to every service (Inventory guards
   included). No change of existing 4xx answers (they never reached the database).

### 2.6 Permissions and gRPC

| Endpoint / RPC | Permission |
|---|---|
| Masters REST reads, form options, exports | `inventory.master.view` |
| Masters REST writes, `apply-template` | `inventory.master.configure` |
| Board rates reads, preview, rate at time, lock read | `inventory.rate.view` |
| Rate entry | `inventory.rate.configure` |
| Approval of `inventory.board-rate` (Workflow rule) | `inventory.rate.approve` |
| `RateService.GetRate / GetRates / GetLock` | `inventory.rate.view` (service or user token) |
| `RateService.LockRate` | `inventory.rate.lock` (**service token only**; no holder until Sales in C8; tests use the negative case + a Development harness client, see V10) |
| `CategoryLookup.GetCategories` | `inventory.master.view` (service or user token) |

Service callers run with `IgnoreDataScope`; the organisation in the request must equal the token's organisation for user tokens.
Warehouses and locations are `IUnitScoped` (branch scope).

### 2.7 Frontend

`domains/inventory`: `MetalsPage` (metals list + purities table per metal, template button), `CategoriesPage` (drawer with kind-driven
fields; HSN / SAC picker fed by `GET /api/v1/accounts/tax/hsn` when the user holds `accounts.tax.view`, otherwise a code input
validated by the server), `DesignsPage`, `LocationsPage` (warehouses per branch, locations, karigar picker from the Party lookup),
`BoardRatesPage` (Today grid, *Enter rates* drawer with server preview, History tab with chart and export). Shared `DataTable`,
names instead of ids, 403 / 409 / 422 / 503 handling, help per screen, permission-driven actions. The App never derives a rate.

## 3. Code affected

### 3.1 Within C3

`Api/src/Services/Inventory/*` (new), `Api/src/Contracts/*` (new files only), `App/src/domains/inventory/*`, help content,
`tests/runtime/InventoryMasters.Tests.ps1`, `tests/runtime/BoardRates.Tests.ps1`, GrpcProbe commands.

### 3.2 Changes outside C3 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C3-1** | Contracts | `Protos/inventory/v1/rate_service.proto`, `category_lookup.proto`; `Nexora.Contracts.IntegrationEvents/Inventory/InventoryEvents.cs` (`ItemCategoryChangedV1`, `BoardRateChangedV1`) |
| **E-C3-2** | Identity (configuration) | Client `nexora-inventory`: `accounts.tax.resolve`, `parties.party.lookup`, `admin.organization.view`, `config.setting.view` |
| **E-C3-3** | Accounting Configuration | Migration `TaxCodeUsages`, `ItemCategoryChangedV1` consumer, usage checks in tax-code / HSN deactivation |
| **E-C3-4** | BuildingBlocks + Accounting Configuration (R-C2-a) | `GlobalExceptionHandler` `P0001` mapping; `SET LOCAL nexora.business_date` in rate-version commands; migration `RateGuardBusinessDate` |
| **E-C3-5** | User Administration | Menu group `inventory` (*Inventory*, `GoldOutlined`, order after *Masters*) with `inventory.board-rates`, `inventory.metals`, `inventory.categories`, `inventory.designs`, `inventory.locations`; no role carry-over (V15) |
| **E-C3-6** | Workflow (configuration) | `Workflow:TransactionTypes` gains `"inventory.board-rate": "Board rate"` |
| **E-C3-7** | Wiring | `Nexora.slnx`, gateway routes + Swagger (`ocelot.json`, `ocelot.Development.json`, `ocelot.Docker.json` – Docker written, not verified, D7), `common.ps1` (`nexora_inventory`, `nexora_inventory_app`), `setup-postgres.ps1`, `configure-secrets.ps1` (connection strings, runtime password, `InventoryServiceClientSecret`), `start-all.bat` / `stop-all.bat`, runner (health, suite list, outage list) and kit, `Local_Development_Setup.md` |
| **E-C3-8** | App routing | Both `routes.json` copies, route config, menu icons |
| **E-C3-9** | Closed suites | Menu / catalogue assertions that count items or keys (`AccountingConfig.Tests.ps1` AC-22 and any suite counting keys or menu groups); `TaxConfiguration.Tests.ps1` TX-13 |
| **E-C3-10** | BuildingBlocks + Party | Code-format renderer (`{SEQ:n}`, `{YYYY}`, `{MM}`, `{FY}`) moved from `PartyRules` to `Nexora.BuildingBlocks.Application` (behaviour unchanged; Party calls the shared one) |

**User action before S1 runs:** `tools/local-dev/setup-postgres.ps1` (creates `nexora_inventory` and `nexora_inventory_app`; the
postgres admin password is entered by you at the prompt, never written to files or chat) and `configure-secrets.ps1`.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C3-*`; baseline build 0 / 0; R-C2-a fix (E-C3-4) + TX-13; `TaxConfiguration` suite green | – |
| S1 | Inventory skeleton from Party, wiring (E-C3-7), Identity client (E-C3-2), migration `Initial`, catalogues, organisation projection, health; **pause for the user's `setup-postgres.ps1` / `configure-secrets.ps1` run** | user action |
| S2 | Masters: domain, application, REST, template, audit, `ItemCategoryChangedV1`, `CategoryLookup` gRPC; shared code renderer (E-C3-10) | – |
| S3 | Accounting Configuration usage projection and checks (E-C3-3) | – |
| S4 | Board rates: entry, derivation, preview, today / history, approval (E-C3-6), locks, cache, `RateService`, `BoardRateChangedV1` | – |
| S5 | User Administration menu (E-C3-5); App pages, services, help, routes (E-C3-8) | – |
| S6 | `InventoryMasters.Tests.ps1`, `BoardRates.Tests.ps1`, GrpcProbe `rates` / `categories`, closed-suite updates (E-C3-9) | – |
| S7 | Builds (Release + Debug, non-incremental), frontend typecheck / lint / build / rule check, complete suite with outage tests, docs; stop | **G3-C3** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `InventoryMasters.Tests.ps1` | IM-00..IM-08 as in `InventoryMasters.md` §1.8 (IM-03 and IM-08 include outage cases) |
| `BoardRates.Tests.ps1` | BR-00..BR-10 as in `BoardRates.md` §1.4 (BR-09 outage: Redis stopped) |
| `TaxConfiguration.Tests.ps1` | **TX-13** (R-C2-a): company zone `Etc/GMT+12`; a rate version dated the **UTC** date is edited through the API. The test computes the expected answer from the current UTC time: when the company date is the day before, the edit succeeds (it failed with 500 before the fix); otherwise 409 `tax.rate_in_effect`. Never 500. A direct SQL update as the runtime role is still refused |

`LockRate` positive cases (BR-07) need a service token holding `inventory.rate.lock`. No client holds it in C3 (V10), so the GrpcProbe
calls `LockRate` with a **user token** first (PermissionDenied expected), and the positive cases run through the Development-only
harness endpoint `POST /api/v1/inventory/test/rate-locks` (`Harness:Enabled` + Development, the P2B-Q13 rule), which calls the same
application command. Sales (C8) adds the real caller and its suite repeats BR-07 through gRPC.

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`;
`InventoryMasters`, `BoardRates`, `TaxConfiguration`, `AccountingConfig` suites; complete suite with outage tests (all green or
each failure explained). No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| V1 | Metals and purities: global or per company? | **Per company, copied from a template on request** (`apply-template`, like the GST template, C2 T2); each company may hold 22K as 91.6 or 91.67 | Global seeded reference data (one value for everyone) |
| V2 | Derived karat rates | **Stored as `Derived` rows at entry time** (history shows exactly what applied; one indexed read per lookup) | Computed at every read (history must recompute; a purity change would alter history) |
| V3 | No rate entered today | **`rate.missing`** – rates serve only their own day (plan §5.2) | Carry the last rate forward (risk of selling on yesterday's rate) |
| V4 | Rate approval (P4-Q4 option) | **Built in C3 behind `inventory.rate.approval-required` (default off)** through Workflow | Defer approval to C4 with the adjustments |
| V5 | Tax-code / HSN usage by categories (`tax.code_in_use`, `tax.hsn_in_use`) | **Usage projection in Accounting Configuration fed by `ItemCategoryChangedV1`** (no call from Accounting Configuration to Inventory) | Accounting Configuration calls Inventory gRPC (needs a new `nexora-acctcfg` client; deactivation fails when Inventory is down) |
| V6 | Inventory's permission for `TaxService.GetCodes` | **`accounts.tax.resolve`** (the documented service key; first holder, so service-token reads are tested – part of R-C2-b) | Accept `accounts.tax.view` for service tokens too |
| V7 | HUID rule | **Per-category flag `huid_required` (Jewellery only)** instead of the setting list `inventory.huid.required-categories` (deviation IM-D1) | Setting list of category codes (as the overview) |
| V8 | Inventory account role on the category | **None** – the event mapping uses the category as its dimension (deviation IM-D2) | Store an account-role key per category |
| V9 | Design photos | **Deferred to C5** with Document owner routing (as C1 K3 for KYC copies); the photo area is shown disabled | Build Document owner routing in C3 |
| V10 | `inventory.rate.lock` holders in C3 | **None**; positive lock cases through the Development harness endpoint (§5), negative cases through gRPC | Grant it to a test client (refused – no test-only grants, C2 T12) |
| V11 | Menu | **New top-level *Inventory* group** with five items; adds route `/inventory/metals` (plan §12 lists categories, designs, locations, board rates) | Metals and purities as a tab of the categories page |
| V12 | R-C2-a fix (approved for C3 at G3-C2) | **Both:** pass the company business date to the trigger (`SET LOCAL`) and map `P0001` to 409 in the building blocks | Map `P0001` to 409 only (application and trigger still disagree around midnight) |
| V13 | Design code format | **Shared renderer moved to BuildingBlocks** (E-C3-10) + `design_code_sequences` (gaps harmless, as party codes DB-2) | Copy the Party renderer into Inventory |
| V14 | Karigar locations | **Created on this screen or by Purchasing (C7)**, validated with `PartyLookup` (job-worker party) | Only automatically by Purchasing |
| V15 | Roles | **No carry-over and no seed roles in C3** (new keys; System Administrator holds all; suggested roles are data for administrators) | Create the suggested *Inventory Controller* role now |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Template values (purity %, making, wastage, hallmark) differ from the client's practice | Data applied on request, every value editable; client confirmation before C5 / C8 use them |
| Wrong rate at the counter | Daily rates only (V3), append-only history, optional approval (V4), audit; preview before saving |
| Usage projection lags (category saved, event not yet applied) and a tax code is deactivated in that window | Window is the outbox delay (sub-second); Sales / Purchasing refuse a deactivated code at save (`tax.code_unknown`), so no wrong tax is posted |
| A new service stretches local setup | Same wiring as Party (C1), one user action (`setup-postgres.ps1`, `configure-secrets.ps1`) before S1 |
| Time-zone edge cases in `rate_date` | One `IBusinessClock`, BR-10 with `Asia/Kolkata`; TX-13 for the tax trigger |
| Building-block `P0001` mapping changes answers in other services | Before C3 a `P0001` reaching the API was a 500 everywhere (F6); the complete suite shows no other change |

## 9. Close-out

Stop for **G3-C3** with results, deviations and remaining risks. C4 is not started without the user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
