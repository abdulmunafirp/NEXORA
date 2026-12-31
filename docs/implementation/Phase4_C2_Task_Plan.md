# Phase 4 – Checkpoint C2 Execution Task Plan: Tax Configuration (GST)

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 17, **C2** |
| Status | **Drafted 2026-12-18 – awaiting G1-C2.** Gates: **G1-C2** (this plan: decisions T1–T14 and cross-service changes E-C2-1..7 in §7) → implementation → **G3-C2** (results review) |
| Specification | `docs/sprints/TaxConfiguration.md` (approved 2026-12-14), `Phase4_Database_Design.md` §5 (approved 2026-12-14), `Phase4_Overview.md` §4.4 |
| Depends on | C1 (G3-C1 approved 2026-12-18 with 555/555): tax regions, `TaxService.GetRegions`, `GstinValidator`, `accounts.tax.view`; Accounting Configuration organisation projection (2A); Configuration settings catalogue; Audit |
| Scope | Accounting Configuration: tax registrations, tax codes and rate versions, HSN / SAC codes, GST template, `TaxService` (`GetRegistration`, `GetCodes`, `Resolve`), REST, events, audit, cache; App *Tax codes* and *Tax registrations* screens; the two approved C1 follow-ups (R-C1, R-C2). **Not in C2:** item-category usage checks (Inventory, C3), Reporting tax projection (C12), Sales / Purchasing callers (C5 / C8) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-18, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | C1 built `acctcfg.tax_regions` (migration `TaxRegions`), `TaxRegionSeeder` (`Tax/gst-state-codes.json`), `TaxController` (`GET /api/v1/accounts/tax/regions`), `TaxGrpcService.GetRegions`, `tax_service.proto` (GetRegions only), key `accounts.tax.view` | C2 extends these files; regions unchanged |
| F2 | `GstinValidator` / `PanValidator` live in `Nexora.BuildingBlocks.Domain/Tax` (C1 K11) | Registrations reuse them (no copy) |
| F3 | The `acctcfg.organizations` projection holds **every** unit (companies and branches) with `ParentId` and a `Path` that can be null for units created before Accounting Configuration existed; missing units are read from User Administration **with the caller's token** | Nearest-ancestor lookup walks `ParentId` (T4); a service-token caller cannot trigger an on-demand read |
| F4 | Accounting Configuration has **no service client of its own** in Identity (`ServiceTokens:Clients`: engine, reporting, identity, notification, party) | No new outbound gRPC in C2 (T4) |
| F5 | Every service computes "today" in UTC (`DateOnly.FromDateTime(UtcNow)`); the organisation time zone is the Configuration setting `general.time-zone` (default `UTC`) | Rate-version immutability uses the company's local date from that setting (T1) |
| F6 | Audit pattern: `ChartAudit.Entry(...)` + `AuditChanges.Diff` through `IAuditRecorder`; events through the EF outbox (F5 of C1: every commit flushes) | Same pattern for tax changes |
| F7 | Accounting Configuration already uses Redis (`AddNexoraRedisCache`, permission cache) and the settings provider (`IChartSettings` over `ISettingsProvider`) | Tax cache and `tax.rounding.level` reuse both |
| F8 | App: `domains/accounts/pages` (Chart, Event mappings, Periods, …), services per screen; menu seed in User Administration `AuthorizationReferenceDataSeeder.cs` (`accounts.*` items) | Two new pages and two menu items |
| F9 | Reporting re-reads parties from the Engine (`LedgerFeed.GetParties`) when `PartyUpdatedV1` changes type / category (R-C1); the Party start-up migration job runs in the harness with a 2 s delay (`Invoke-RuntimeTests.ps1` line 82; 0 disables it) (R-C2) | Follow-ups FU-1 / FU-2 (§2.7) |

## 1. Deliverables

1. **Domain** (`Nexora.AccountingConfig.Domain/Tax`): `TaxRegistration`, `TaxCode` + `TaxRateVersion`, `HsnCode`, value rules
   (treatments, kinds, rate range), `TaxCalculator` (pure: components, document / line rounding, largest-remainder spread).
2. **Migration `TaxConfiguration`** (§5.3–§5.6 of the database design): tables, checks, `ex_tax_registrations_no_overlap`
   (`btree_gist`), partial unique indexes, `ux_tax_codes_code_ci`, `tax_rate_versions_guard` trigger.
3. **Template** `Tax/gst-template-in.json` (codes, rate versions with an effective-from date, HSN / SAC codes) – data, copied per
   company on request (T2).
4. **Application**: commands (registration create / update / close; code create / update / status; rate add / edit / remove;
   HSN create / update / status; apply template), queries (lists, get, GSTIN reveal, codes for gRPC), `ResolveTax`, validators,
   audit, events, cache invalidation.
5. **Api**: `TaxController` extended (`registrations`, `/gstin`, `codes`, `/rates`, `/apply-template`, `hsn`, `resolve-preview`);
   `TaxGrpcService` (`GetRegistration`, `GetCodes`, `Resolve`); OpenAPI samples.
6. **Contracts**: `tax_service.proto` extended (field numbers of `GetRegions` untouched); events `TaxCodeChangedV1`,
   `TaxRegistrationChangedV1` (`Nexora.Contracts.IntegrationEvents/Accounting/TaxEvents.cs`).
7. **Catalogues**: keys `accounts.tax.configure`, `accounts.tax.resolve`; setting `tax.rounding.level` (Enum `Document` / `Line`,
   default `Document`, scope Organisation).
8. **App**: `TaxCodesPage` (tabs Tax codes · HSN / SAC · States, test panel), `TaxRegistrationsPage`, `taxService.ts`, help,
   both `routes.json`.
9. **C1 follow-ups** FU-1 (R-C1) and FU-2 (R-C2), §2.7.
10. **Tests**: `tests/runtime/TaxConfiguration.Tests.ps1` TX-00..TX-12; GrpcProbe `tax-resolve`; catalogue / menu counts in the
    existing suites.
11. **Docs**: sprint file as-built notes, database design (deviations if any), overview change log, plan §19.

## 2. Design

### 2.1 Tax registrations

- `POST /tax/registrations` takes `unitId`, `gstin`, `registrationType`, `legalName`, `tradeName?`, `effectiveFrom`, `effectiveTo?`.
  The active company is the session's (existing `FinancialEntityGuard.RequireActiveCompanyAsync`); the unit must be the company
  or a unit below it (parent chain, T4) → otherwise 400 `tax.unit_invalid`.
- GSTIN: `GstinValidator` (pattern + check character) → 400 `tax.gstin_invalid`; region = the active region whose code equals
  GSTIN[1..2] → otherwise 400 `tax.state_inactive`.
- Overlap (same unit, active, overlapping dates) → 409 `tax.registration_overlap` (application check first, the exclusion
  constraint as the backstop through `UniqueViolations`); duplicate active GSTIN in the company → 409 `tax.gstin_duplicate`.
- `PUT` edits names, type and dates (GSTIN and unit are fixed; a new GSTIN means a new registration). Closing = setting
  `effectiveTo`. Deactivate = `active = false`. Never deleted.
- GSTIN masked (`••••` + last 4) in lists and audit; `GET /registrations/{id}/gstin` (`accounts.tax.configure`) reveals it and writes a
  `Security` audit record (same helper as Party's reveal).
- `TaxRegistrationChangedV1(RegistrationId, UnitId, Change, Active)` – no GSTIN in the event.

### 2.2 Tax codes, rate versions, HSN / SAC

- Code unique per company ignoring case (409 `tax.code_duplicate`); `Exempt` / `NilRated` / `NonGst` → every rate version must be 0
  (400 `tax.rate_not_zero`).
- Rate versions: `POST /codes/{id}/rates` (`effectiveFrom`, `ratePercent`, `cessPercent?`); `PUT` / `DELETE /codes/{id}/rates/{rateId}`
  only while `effectiveFrom` > the company's local today (T1) → else 409 `tax.rate_in_effect`; the trigger is the backstop (P0001 →
  same code). Duplicate date → 409 `tax.rate_duplicate`. A new code is created with its first rate version in the same request.
- Deactivating a code used by an active HSN / SAC code → 409 `tax.code_in_use` (item categories are checked from C3, T9).
- HSN / SAC: digits 4–8 (400 `tax.hsn_invalid`), unique per company (409 `tax.hsn_duplicate`), SAC starts with `99`, default tax code
  kind must match (400 `tax.hsn_kind_mismatch`), default code must be active.
- `TaxCodeChangedV1(TaxCodeId, Code, Change, RateVersionId?, EffectiveFrom?)`. Audit category `Configuration`, actions
  `accounts.tax.code.*`, `accounts.tax.rate.*`, `accounts.tax.hsn.*`, `accounts.tax.registration.*`, previous / new values.

### 2.3 Template (T2)

`POST /tax/codes/apply-template` (`accounts.tax.configure`) copies `Tax/gst-template-in.json` into the active company:
codes that already exist (same code, case ignored) are skipped and listed in the answer; HSN codes likewise. The template carries an
`effectiveFrom` per rate (file value `2017-07-01`, the GST start), so no date is hardcoded. Idempotent; audited once
(`accounts.tax.template-applied`, counts). The file path list is configuration (`Tax:TemplateFiles`, like `Tax:RegionFiles`).

### 2.4 Resolution (`TaxCalculator` + `ResolveTax`)

```
ResolveTax(org, sellerUnitId, documentDate, direction, counterpartyStateCode?, counterpartyRegistrationType?, lines[])
 1. company = org (active financial entity); seller unit in the company (parent chain)          → tax.unit_invalid
 2. registration = first active registration in force on documentDate on the chain unit → … → company → tax.registration_missing
 3. own state = registration.region; composition = Outward && Composition → no components, flag CompositionSeller
 4. interState = counterpartyRegistrationType == Overseas (→ flag ExportTreatmentReview)
                 || (counterpartyStateCode present && ≠ own state code); unknown state code          → tax.state_unknown
 5. per line: tax code (id, or HSN's default) active, rate version in force on documentDate           → tax.code_unknown / tax.hsn_unknown / tax.rate_missing
    non-Taxable treatment → no components
 6. components: intra = CGST rate/2 + (SGST | UTGST from the own region) rate/2; inter = IGST rate; Cess when cess_percent set
 7. rounding (setting tax.rounding.level): Document = sum taxable per tax code → amount per component rounded 2 dp AwayFromZero,
    then spread to the lines by largest remainder (Σ lines = document); Line = per line, document = Σ lines
 8. answer: interState, flags, registration (GSTIN, legal / trade name, state code), groups per tax code, lines, totals, rateVersionIds
```

`decimal` arithmetic only; taxable amounts `numeric(19,4)` scale, results 2 dp. Resolve writes nothing. gRPC errors:
`FailedPrecondition` with the code in the status detail / trailer `nexora-error-code` (same convention as `MappingResolver`);
REST preview: 422 with the same codes (business rule) and 400 for input validation.

### 2.5 Cache (T3)

Redis keys `tax:{org}:codes` (codes, rate versions, HSN) and `tax:{org}:reg` (registrations + the unit chain used) with TTL from
`Tax:CacheMinutes` (default 10). Every tax command removes the company's keys **after** the commit; Redis down → read the database
(no failure). Resolve with a warm cache makes no database round trip.

### 2.6 gRPC and permissions

| RPC | Caller | Permission |
|---|---|---|
| `GetRegions` (exists) | service or user | `accounts.tax.view` |
| `GetRegistration(org, unit, date)` | service or user | `accounts.tax.resolve` (service) / `accounts.tax.view` (user) |
| `GetCodes(org)` | service or user | as above |
| `Resolve(...)` | service or user | as above |

Service callers run with `IgnoreDataScope` (C1 F2 lesson); the organisation comes from the request and is checked against the
token's organisation for user callers. `accounts.tax.resolve` is declared as a service permission (granted to `nexora-sales`,
`nexora-purchasing` when those clients are added in C5 / C8; no client receives it in C2).

### 2.7 C1 follow-ups (approved at G3-C1, 2026-12-18)

| # | Change | Where |
|---|---|---|
| **FU-1** (R-C1) | After applying a `PartySnapshotV1` that changed the party's **type or category**, the Engine publishes `PartyUpdatedV1` (changed fields `partyType` / `category`, same `OrganizationId`) through its outbox in the same transaction. Reporting's existing handler then re-reads the parties when the Engine already has the new values. No Reporting change; a duplicate re-read is harmless (idempotent) | Engine `PartySnapshotHandler` |
| **FU-2** (R-C2) | The runtime harness starts the Party service with `Party__MigrationStartupDelaySeconds=0` (job off); suites that need a migration call the run endpoint (PM-12 / PM-13 already do). Default `15` elsewhere unchanged | `tests/runtime/Invoke-RuntimeTests.ps1` |

New runtime cases: PM-17 (type change of a Party-mode party reaches Reporting with the new type – FU-1). FU-2 is covered by the
complete run (no case depends on the start-up job; verified during S0).

### 2.8 Frontend

- `/accounts/tax-codes` (`accounts.tax.view`): tabs **Tax codes** (list, drawer with rate history, add future rate, edit / remove
  future rate, deactivate), **HSN / SAC** (list, drawer), **States** (read-only regions); empty state "Apply GST template"
  (`accounts.tax.configure`) with the "to be confirmed by your accountant" note; **Test panel** (branch, counterparty state or
  overseas, registration type, tax code or HSN, amount → components) calling `resolve-preview`. The App never calculates tax.
- `/accounts/tax-registrations` (`accounts.tax.view`): list per company / branch, masked GSTIN with reveal (`accounts.tax.configure`),
  drawer create / edit / close.
- Shared data table, names instead of ids, 403 / 409 / 422 / 503 handling and help per screen as on the existing accounts pages.

## 3. Code affected

### 3.1 Within C2

`Api/src/Services/AccountingConfig/*` (Domain/Tax, Application/Tax, Infrastructure/Tax, migration, Api controller and gRPC,
`Tax/gst-template-in.json`, catalogues), `App/src/domains/accounts/{pages,services,components}/tax*`, help content,
`tests/runtime/TaxConfiguration.Tests.ps1`.

### 3.2 Changes outside C2 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C2-1** | Contracts | `tax_service.proto` (new RPCs / messages, existing fields untouched); `TaxEvents.cs` (`TaxCodeChangedV1`, `TaxRegistrationChangedV1`) |
| **E-C2-2** | User Administration | Menu seed: `accounts.tax-codes` (*Tax codes*, `PercentageOutlined`, `/accounts/tax-codes`, `accounts.tax.view`) and `accounts.tax-registrations` (*Tax registrations*, `/accounts/tax-registrations`, `accounts.tax.view`) under Accounts; no role carry-over (new feature – administrators assign the keys; System Administrator has all) |
| **E-C2-3** | App routing | Both `routes.json` copies, accounts route registration |
| **E-C2-4** | Accounting Engine (FU-1) | `PartySnapshotHandler` publishes `PartyUpdatedV1` on a type / category change |
| **E-C2-5** | Runtime harness (FU-2) | `Invoke-RuntimeTests.ps1`: Party start-up job off; suite list gains `TaxConfiguration`; GrpcProbe `tax-resolve` |
| **E-C2-6** | Closed suites | Permission / setting catalogue counts and the Accounts menu assertions (`AccountingConfig.Tests.ps1` and any suite that counts keys); `PartyMaster.Tests.ps1` PM-17 |
| **E-C2-7** | Gateway | None expected: `/api/v1/accounts/tax/{everything}` reaches Accounting Configuration through the existing `/api/v1/accounts/…` route – verified in S1; a route is added only if it is not |

No user action is needed before S1 (no new database, role or secret).

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C2-*`; baseline build 0 / 0; FU-2 (harness) and FU-1 (Engine) with PM-17; PartyMaster + ReportingReferenceSync suites green | – |
| S1 | Domain (registration, code, rate version, HSN, `TaxCalculator`), migration `TaxConfiguration`, EF mappings, `UniqueViolations` / P0001 mapping | – |
| S2 | Application + REST: registrations (+ reveal), codes, rates, HSN, template, audit, events, catalogues, cache | – |
| S3 | `ResolveTax`, `resolve-preview`, gRPC `GetRegistration` / `GetCodes` / `Resolve`, GrpcProbe `tax-resolve` | – |
| S4 | User Administration menu (E-C2-2); App pages, service, help, routes (E-C2-3) | – |
| S5 | `TaxConfiguration.Tests.ps1` TX-00..TX-12; count / menu updates in closed suites (E-C2-6) | – |
| S6 | Builds (Release + Debug, non-incremental), frontend typecheck / lint / build / rule check, complete suite with outage tests, docs; stop | **G3-C2** |

## 5. Test matrix (`tests/runtime/TaxConfiguration.Tests.ps1`, runtime only – no unit tests, CLAUDE.md §8)

| Id | Case |
|---|---|
| TX-00 | Health; tables, checks, exclusion constraint, guard trigger present; keys and `tax.rounding.level` registered |
| TX-01 | Regions seeded idempotently (restart changes nothing, row versions unchanged); UTGST territories flagged (04, 26, 35, 38) |
| TX-02 | Registration: bad check character / inactive state → 400; unit outside the company → 400; overlap → 409; duplicate GSTIN → 409; nearest-ancestor resolution (branch without own registration gets the company's; branch with own gets its own); dates outside every registration → `tax.registration_missing` |
| TX-03 | Template: first apply creates the 7 codes and 7 HSN / SAC codes; second apply changes nothing; code unique ignoring case; SAC kind / default-code kind checks |
| TX-04 | Rate versions: in-effect version PUT / DELETE → 409 `tax.rate_in_effect`; direct SQL UPDATE refused by the trigger; future version editable and removable; Resolve picks the version by document date (before / on / after a future change) |
| TX-05 | Intra-state → CGST + SGST; own state 04 (UT) → CGST + UTGST; inter-state → IGST; overseas → IGST + `ExportTreatmentReview` |
| TX-06 | Walk-in / unregistered without state → intra-state |
| TX-07 | Composition seller, outward → no components, `CompositionSeller`; inward from a composition counterparty unaffected |
| TX-08 | Document rounding: three lines whose per-line rounding differs from the document total → Σ line components = document components; `Line` setting gives Σ of rounded lines |
| TX-09 | Exempt / nil / non-GST lines → no components; rate ≠ 0 on such a code → 400 |
| TX-10 | Client invoice: ₹1,78,315.20 GST3, own 32, walk-in → CGST ₹2,674.73 + SGST ₹2,674.73; customer in 29 → IGST ₹5,349.46 (REST preview and gRPC `Resolve` give the same answer) |
| TX-11 | Permissions on every endpoint and RPC (403 / PermissionDenied audited); GSTIN masked in list, audit and event; reveal audited (`Security`); a service token without `accounts.tax.resolve` → PermissionDenied |
| TX-12 (outage) | Accounting Configuration stopped → tax endpoints 503 through the gateway; Redis stopped → Resolve still answers from the database |
| PM-17 | FU-1: a Party-mode party changes type → Reporting's party row shows the new type without reconciliation |

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`;
`TaxConfiguration`, `PartyMaster`, `AccountingConfig` suites; complete suite with outage tests (all suites green or each failure
explained). No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| T1 | Whose "today" decides that a rate version is in effect? | **The company's local date** from the Configuration setting `general.time-zone` (default `UTC`); the database trigger (UTC) is the backstop, as the database design says | UTC date everywhere (simpler; a rate can be edited for up to 5½ hours after it took effect in India) |
| T2 | Template copy "on the first TaxService call" vs "Resolve writes nothing" (the sprint file says both) | **Explicit only:** `apply-template` (screen button when empty). Resolve stays read-only and answers `tax.code_unknown` for a company without codes | Copy implicitly on the first Resolve (a read that writes; the accountant has not confirmed the rates) |
| T3 | Cache | **Redis per company, invalidated after each commit, TTL 10 min, database fallback** (database design §7) | No cache in C2 (one indexed read per Resolve) |
| T4 | Nearest-ancestor lookup and units unknown to the projection | **Walk `ParentId` in the `acctcfg.organizations` projection** (no dependency on `Path`); a unit unknown to the projection is read from User Administration for user callers (existing resolver) and answers `tax.unit_invalid` for service callers | Give Accounting Configuration its own service client (`nexora-acctcfg`, `admin.organization.view`) for on-demand reads |
| T5 | Registration GSTIN change | **Fixed after creation** (close the old registration and add a new one) | Editable GSTIN |
| T6 | REST status codes | **400** input rules (GSTIN, HSN format, kind mismatch, non-zero exempt rate), **409** conflicts (duplicates, overlap, in effect, in use), **422** resolution errors in `resolve-preview` | 400 for all |
| T7 | Rounding | **`tax.rounding.level` = `Document` default**, largest-remainder spread to lines; `Line` supported | Line only |
| T8 | Overseas counterparty | `counterpartyRegistrationType = Overseas` (the Party value) → IGST + flag `ExportTreatmentReview` (spec §1.5) | Refuse overseas until exports are designed |
| T9 | Usage checks against item categories (`tax.code_in_use`, `tax.hsn_in_use`) | **C2 checks HSN → code usage only; category usage is added in C3** with the Inventory gRPC (recorded as deviation) | Stub the Inventory call now |
| T10 | Menu placement | **Two items under Accounts** (*Tax codes*, *Tax registrations*), as the sprint file routes them | A *Tax* group |
| T11 | Role carry-over | **None** (new keys; System Administrator holds every key) | Give `accounts.tax.configure` to roles holding `accounts.event.configure` |
| T12 | `accounts.tax.resolve` holders in C2 | **None**; tests use a user token with `accounts.tax.view` for `Resolve` and the Party service token for the negative case | Grant it to `nexora-party` for testing (refused – no test-only grants) |
| T13 | R-C1 fix (FU-1) | **Engine publishes `PartyUpdatedV1` after a type / category change from a snapshot** | Point Reporting's re-read at `PartyLookup` (Reporting needs a Party client and secret) |
| T14 | R-C2 fix (FU-2) | **Start-up job off in the runtime harness only** | Keep it on and make the suites tolerant |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Seeded rates / HSN codes differ from the client's practice | Template is data, applied on request, every code / rate editable (future versions); accountant confirmation before C2 closes (sprint file status) |
| Rounding differences between Sales print and GL | One calculator (`TaxService.Resolve`), document-level rounding with exact line spread (TX-08); callers store `rateVersionIds` |
| A rate change takes effect while documents are drafted | Versions in effect are immutable (T1 + trigger); posting compares `rateVersionIds` (C5 / C8) |
| Stale cache after a change | Invalidation after commit + short TTL (T3); TX-04 checks a change is visible at once |
| GSTIN leaking | Masked in lists, audit, events, logs; reveal audited (TX-11) |
| FU-1 sends Reporting a second `PartyUpdatedV1` | Reporting handler is idempotent (re-read), PM-17 + ReportingReferenceSync suite |

## 9. Close-out

Stop for **G3-C2** with results, deviations and remaining risks. C3 is not started without the user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
