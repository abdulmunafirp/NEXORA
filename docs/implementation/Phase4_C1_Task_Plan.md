# Phase 4 – Checkpoint C1 Execution Task Plan: Party Service and Party Migration

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 17, **C1** |
| Status | **Drafted 2026-12-14 – awaiting G1-C1.** Gates: **G1-C1** (this plan: decisions K1–K12 and cross-service changes E-C1-1..8 in §7) → implementation → **G3-C1** (results review) |
| Specification | `docs/sprints/PartyMaster.md` (approved 2026-12-14), `Phase4_Database_Design.md` §3–§4 (approved 2026-12-14), `Phase4_Overview.md` §4 |
| Depends on | Phase 2B parties, open items and allocations (Engine), service identity (P2B-Q17), Reporting party projection (Phase 3 C1), organisation events (User Administration) |
| Scope | New **Party** service (master, walk-in, KYC records, branch restriction, lookup, migration), Engine party projection and switch, **tax regions** brought forward from C2 (K1), App *Masters* screens, wiring, test-suite migration to the Party API. **Not in C1:** KYC copy upload (K3), the rest of tax configuration (C2), Sales / Purchasing usage checks (C5 / C8) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-14, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Latest service template: `Api/src/Services/Document` (Api / Application / Domain / Infrastructure, `Nexora.slnx`, settings catalogue, Wolverine rules from C7: public handler types, singletons for factory clients – D-C7-5) | Party is cloned from it |
| F2 | Engine party code: `PartiesController` (`/api/v1/accounts/parties`: list, export, form/control-accounts, address-types, get, tax-id, **create, update, deactivate, reactivate**, ledger, open-items) + `/api/v1/accounts/open-items` (list, verify); `Application/Parties/PartyCommands.cs` publishes `PartyCreatedV1 / UpdatedV1 / StatusChangedV1`; tables `parties`, `party_addresses`, `party_control_accounts`, `addresses` | Write endpoints get the 410 switch; read endpoints (ledger, open items, verify, form options used by vouchers / journals) stay |
| F3 | Engine party permissions `accounts.party.view|create|edit|deactivate|export` are held by existing roles | New Party keys must be granted to those roles once (K9, E-C1-5) |
| F4 | Engine `LedgerFeed.GetParties` returns only id, type, code, name, category, active | New `PartyMigration` gRPC needed (E-C1-2) |
| F5 | Reporting consumes the three party events (`ReferenceEventHandlers.cs`) and resyncs parties through `LedgerFeed.GetParties`; reference reconciliation (Phase 3 X13) compares parties with the Engine | Reporting needs **no code change**: Party publishes the same contracts with `OrganizationId`; the Engine projection stays a valid resync source |
| F6 | **14 runtime suites create or edit parties through the Engine API** (`Allocations`, `AutoPosting`, `ControlAccounts`, `Dashboard`, `FinancialReports`, `OpeningBalances`, `Parties`, `Phase2BExit`, `Registers`, `ReportingProjections`, `ReportingRebuild`, `ReportingReferenceReconcile`, `ReportingReferenceSync`, `Vouchers`) + `VoucherPartyLine.scenarios.mjs`. Their `RT-…` companies are created fresh, so after C1 they are in `PartyService` mode and the Engine write endpoints answer 410 | Suites move to the Party API through one shared helper (K8, E-C1-6) |
| F7 | Document service resolves attachment owners **only** through the Engine (`DocumentOwner` client to `EngineAddress`) | KYC copy upload needs owner routing in Document – deferred to C5 (K3) |
| F8 | `TaxService` (regions) is planned for C2, but Party validates the GSTIN state against the tax regions | Tax regions are brought forward into C1 (K1) |
| F9 | App: `domains/accounts/pages/PartiesPage.tsx`, `components/parties/{PartyDrawer, PartyTabs, AllocationDialog}.tsx`, `services/partyService.ts`, `hooks/usePartyData.ts`; menu seed `accounts.parties` in `AuthorizationReferenceDataSeeder.cs`; both `routes.json` copies; help in `ledgerReportsHelp`, `subledgerReportsHelp`, `vouchersHelp` | New `domains/masters`; ledger / open-items / allocation tabs reused from `accounts` |
| F10 | Identity `ServiceTokens:Clients` lists `nexora-engine`, `nexora-reporting`, `nexora-identity`, `nexora-notification` | Add `nexora-party` (E-C1-4) |
| F11 | Local wiring: `tools/local-dev/common.ps1` (database list, runtime roles `nexora_engine_app`, `nexora_audit_app`), `setup-postgres.ps1`, `configure-secrets.ps1`, `start-all.bat` / `stop-all.bat`; gateway `ocelot.json` / `ocelot.Development.json` / `ocelot.Docker.json`; runner `tests/runtime/Invoke-RuntimeTests.ps1` + `RuntimeTestKit.ps1` | All extended for Party (7211 / 7212, `nexora_party`, `nexora_party_app`) |

## 1. Deliverables

1. **Party service** (`Api/src/Services/Party`, 4 projects), migration `Initial`, seeders, permission + settings catalogues, REST, gRPC
   `PartyLookup`, organisation projection + back-fill, migration job.
2. **Contracts:** `Protos/parties/v1/party_lookup.proto`; `Protos/accounts/v1/party_migration.proto` (Engine `PartyMigration.Export / Switch`, `PartyUsage.Get`); `Protos/accounts/v1/tax_service.proto` (`GetRegions` only in C1); events `PartySnapshotV1` (new, `Nexora.Contracts.IntegrationEvents/Parties`); `PartyMigrationChecksum` (shared algorithm).
3. **BuildingBlocks:** `GstinValidator` / `PanValidator` (format + check character; reused by C2 registrations).
4. **Accounting Engine:** migration `PartyProjection`, `PartySnapshotV1` consumer, `party_master_modes` + guard, 410 switch on write endpoints, stop publishing party events in `PartyService` mode, gRPC `PartyMigration` + `PartyUsage`, key `accounts.party.migrate`, `OrganizationCreatedV1` → `PartyService` for new companies.
5. **Accounting Configuration:** `tax_regions` table + seed file `Tax/gst-state-codes.json`, `TaxService.GetRegions`, `GET /api/v1/accounts/tax/regions`, key `accounts.tax.view` (K1).
6. **User Administration:** menu group *Masters* + items, `administration.party-migration`, removal of `accounts.parties`, one-time role carry-over of the party keys (K9).
7. **App:** `domains/masters` (Customers, Suppliers and karigars, Party migration), redirect `/accounts/parties` → `/masters/customers`, help content, both `routes.json`.
8. **Wiring:** solution, gateway (3 profiles – the Docker profile is written but not verified, D7), local-dev scripts, Identity client, runner and kit.
9. **Tests:** `PartyMaster.Tests.ps1` PM-00..PM-16; the 14 suites + scenario switched to the shared helper; count updates.
10. **Docs:** sprint file §as-built notes, database design (deviation DB-4, K4), overview change log, `Local_Development_Setup.md`, plan §19.

## 2. Design

### 2.1 Party service layers

| Layer | Content |
|---|---|
| Domain | `Party` aggregate (tax columns, terms, control accounts, addresses, contacts, branch access; invariants of `PartyMaster.md` §1.1–§1.7), `PartyKyc`, `KycDocumentType`, `PartyMigration`; value objects `Gstin`, `Pan`, `PartyCode` |
| Application | Commands (create, update, deactivate / reactivate, create walk-in, add / replace / verify KYC, run migration), queries (list, get, tax-details reveal, KYC list / reveal / status, usage, migration status, form options), validators (FluentValidation), ports (`IChartLookup` → `AccountLookup.GetChart / GetAccounts`, `ITaxRegions` → `TaxService.GetRegions` with Redis cache, `IPartyUsage` → Engine, `IPartyMigrationSource` → Engine), `PartySnapshotFactory` |
| Infrastructure | `PartyDbContext` (schema `party`, runtime role `nexora_party_app`, owner connection for migrations), repositories, `party_code_sequences` allocator, `UniqueViolations` mappings, Wolverine outbox / inbox, organisation projection consumers + `OrganizationService` back-fill, gRPC clients with service token |
| Api | `PartiesController` (`/api/v1/parties`), `PartyKycController`, `PartyMigrationController`, `PartyLookupGrpcService`, health, OpenAPI with samples |

### 2.2 Events and their order (one transaction per command)

Create / update / status: `party` rows → outbox `PartySnapshotV1 { Version = snapshot_version }`, `PartyCreatedV1` /
`PartyUpdatedV1` (changed field names) / `PartyStatusChangedV1`, `AuditRecordedV1`. Every event carries `OrganizationId`
(Reporting resolves the company from it, F5). Tax ids never appear in events, logs or audit values (masked).

### 2.3 Migration and switch (refines `PartyMaster.md` §1.8 – deviation DB-4)

The approved design switched the Engine when the first snapshot with `MigrationCompleted` arrived. That leaves a window in which a
user could still edit a party in the Engine after the import read it, and that edit would be lost. C1 closes the window with a
synchronous switch:

```
Party job (per company, advisory lock)                       Engine
 1. page PartyMigration.Export (500 / page) ───────────────▶ reads parties + addresses + control accounts (service token)
 2. upsert parties with the same ids (idempotent)
 3. checksum C over the imported rows (PartyMigrationChecksum)
 4. PartyMigration.Switch(org, C) ─────────────────────────▶ one transaction: lock party_master_modes row (insert if missing),
                                                              recompute checksum over engine.parties; equal → mode PartyService,
                                                              switched_at; answer Switched. Different → answer Mismatch (+ ids)
 5. Switched → state Migrated, publish PartySnapshotV1 for every party (Engine applies them: version 0 → n)
    Mismatch → state Failed (differences), rerun later (the Engine stays in Engine mode, 2B screens keep working)
```

Writes on the Engine side check the mode inside their own transaction (`SELECT … FOR SHARE` on the mode row), so no write can slip
between the checksum and the switch. `PartySnapshotV1.MigrationCompleted` is dropped (not needed). New companies: Engine and Party
both mark them from `OrganizationCreatedV1` (financial entities) – Engine mode `PartyService`, Party migration state `Migrated`.

### 2.4 Engine projection consumer

`PartySnapshotHandler` (processed-event store + version guard, `Phase4_Database_Design.md` §4.1 SQL): upsert the party when the
snapshot version is higher, then replace `party_control_accounts`. Tax id, email, phone and addresses are not projected (DB-3,
frozen). A violation of the Engine's existing checks → DLQ (contract defect, never silently ignored). Posting exceptions with
`party.unknown` for that party are re-queued after the upsert (existing reprocess rule).

### 2.5 Code generation (K4)

`parties.code.mode` = `Auto` (default): the code is **optional**; when blank, it is generated from
`numbering.party.customer.format` / `…supplier.format` (`Both` uses the customer format) through `party_code_sequences`; a typed
code is accepted when unique. `Manual`: code required. This keeps every existing suite (which sends codes) working.

### 2.6 Frontend

`domains/masters`: `CustomersPage`, `SuppliersPage` (one shared `PartyListPage` with a type prop), `PartyMasterDrawer` (tabs
Details · Tax · Addresses & contacts · Terms & accounts · KYC), `PartyMigrationPage`; `services/partyMasterService.ts`
(all calls behind the shared HTTP client). Ledger, open items and allocation tabs reuse `accounts/components/parties/PartyTabs`
and `AllocationDialog` (Engine API, shown only with `accounts.party.view`). GSTIN input fills state and PAN; tax-id and KYC reveal
buttons by permission. `/accounts/parties` redirects to `/masters/customers`. The old `PartyDrawer` stays only for companies still in
`Engine` mode (the page asks `GET /api/v1/parties/migration/mode` and shows a banner while a company is not migrated).

## 3. Code affected

### 3.1 Within C1

`Api/src/Services/Party/*`, `Api/src/Contracts/*` (new files only), `Api/src/BuildingBlocks/Nexora.BuildingBlocks.Domain/Tax/*`
(validators), `App/src/domains/masters/*`, `tests/runtime/PartyMaster.Tests.ps1`.

### 3.2 Changes outside C1 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C1-1** | Accounting Engine | Migration `PartyProjection`; `PartySnapshotHandler`; mode check + 410 `party.moved` on create / update / deactivate / reactivate / tax-id; no party events in `PartyService` mode; `OrganizationCreatedV1` → `PartyService` for new companies; key `accounts.party.migrate` (catalogue count tests updated) |
| **E-C1-2** | Accounting Engine + Contracts | gRPC `PartyMigration.Export / Switch`, `PartyUsage.Get` (service token; `accounts.party.migrate`, `accounts.party.view`) |
| **E-C1-3** | Accounting Configuration + Contracts | `tax_regions` (migration `TaxRegions`), seed file, `TaxService.GetRegions`, REST `GET /accounts/tax/regions`, key `accounts.tax.view` (K1) |
| **E-C1-4** | Identity (configuration) | Client `nexora-party`: `accounts.coa.view`, `accounts.party.migrate`, `accounts.party.view`, `accounts.tax.view`, `admin.organization.view`, `config.setting.view`; `nexora-reporting` unchanged |
| **E-C1-5** | User Administration | Menu group `masters` (*Masters*, `TeamOutlined`, order 45) with `masters.customers`, `masters.suppliers`; `administration.party-migration`; seed removes `accounts.parties`; **one-time carry-over** (`MoveReportScreens` pattern): roles holding `accounts.party.view|create|edit|deactivate|export` receive `parties.customer.*` + `parties.supplier.*` of the same action, `accounts.party.edit` also gives `parties.taxid.reveal` (2B: edit revealed the tax id) |
| **E-C1-6** | Runtime tests (closed suites) | Shared helpers `New-RtParty` / `Set-RtParty` in `RuntimeTestKit.ps1` (Party API, then wait until the Engine projection shows the party / version – max 15 s); the 14 suites + `VoucherPartyLine.scenarios.mjs` use them. `Parties.Tests.ps1` write cases (PT create / edit / tax-id / deactivate) and `ControlAccounts.Tests.ps1` party-form cases move to `PartyMaster.Tests.ps1`; their remaining cases (ledger, open items, control-account rule on journals, verify) stay. `AccountingConfig.Tests.ps1` menu assertion updated |
| **E-C1-7** | App (closed screens) | `/accounts/parties` menu item and route → redirect; help entries that point to the old screen updated; voucher / journal party pickers unchanged (they read Engine form options, which the projection keeps current) |
| **E-C1-8** | Wiring | `Nexora.slnx`, gateway routes + Swagger (3 profiles), `common.ps1` (`nexora_party`, `nexora_party_app`), `setup-postgres.ps1`, `configure-secrets.ps1` (connection strings, runtime password, `PartyServiceClientSecret`), `start-all.bat` / `stop-all.bat`, runner (health, outage list), `Local_Development_Setup.md` |

**User action before S1 runs:** `setup-postgres.ps1` (creates `nexora_party` and `nexora_party_app`) and `configure-secrets.ps1`.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C1-*`, baseline build 0 / 0, baseline complete suite result recorded | – |
| S1 | Party skeleton from the template, wiring (E-C1-8), Identity client (E-C1-4), migration `Initial`, seeders, catalogues, organisation projection + back-fill, health | – |
| S2 | Tax regions in Accounting Configuration (E-C1-3); `GstinValidator` / `PanValidator` | – |
| S3 | Party domain + application + REST: create / update / status, tax details + reveal, addresses, contacts, terms, control accounts (`AccountLookup`), branch restriction, walk-in, KYC records, lists / export, audit, events | – |
| S4 | `PartyLookup` gRPC; Engine `PartyUsage` (E-C1-2) and the code / type lock | – |
| S5 | Engine projection consumer, `party_master_modes`, 410 switch, `PartyMigration.Export / Switch` (E-C1-1, E-C1-2); Party migration job + status / run endpoints | – |
| S6 | User Administration menu and carry-over (E-C1-5); App `domains/masters`, redirect, help (E-C1-7) | – |
| S7 | Runtime helpers + suite migration (E-C1-6); `PartyMaster.Tests.ps1` | – |
| S8 | Builds (Release + Debug non-incremental), frontend typecheck / lint / build / rule check, complete suite with outage tests, docs; stop | **G3-C1** |

## 5. Test matrix (`tests/runtime/PartyMaster.Tests.ps1`, runtime only – no unit tests, CLAUDE.md §8)

| Id | Case |
|---|---|
| PM-00 | Health; tables, raw indexes and `party_kyc_guard` present; permissions and settings registered; `nexora_party_app` has no TRUNCATE / no DELETE on `parties` |
| PM-01 | Create Customer / Supplier (JobWorker) / Both with tax, addresses, contacts, terms, control accounts → 201; `PartySnapshotV1` applied by the Engine (version 1); Reporting party row appears (same contracts) |
| PM-02 | GSTIN: bad check character, unknown / inactive state code, PAN ≠ GSTIN[3..12], state ≠ GSTIN prefix → 400 with the documented codes; valid GSTIN fills state / PAN |
| PM-03 | Duplicate code (case-insensitive), duplicate active GSTIN → 409; same GSTIN allowed after the first party is deactivated |
| PM-04 | Control accounts: wrong kind 400, duplicate 400, 21st 400; Accounting Configuration stopped → 503 and nothing saved (outage) |
| PM-05 | Code generation: `Auto` with blank code → `C-00001`, `S-00001`; typed code accepted; `Manual` with blank code → 400 |
| PM-06 | Used party (journal line posted through the Engine): code change 409 `party.code_locked`; type change removing the used side 409; Engine stopped → 503 (outage) |
| PM-07 | Walk-in: create company-wide and branch walk-in; second one 409; deactivate / credit / GSTIN / KYC refused |
| PM-08 | KYC: pattern check; Aadhaar stores last 4 only (database value checked); one active per type, replacement keeps history; verify (independent-verification setting); DELETE / illegal UPDATE by SQL as the runtime role refused (`record_immutable`) |
| PM-09 | Masking: lists, export and audit show `••••` + last 4; reveal endpoints need the permission and write a `Security` audit record |
| PM-10 | Branch restriction: user scoped to branch A cannot list, get or look up a party restricted to branch B (404) |
| PM-11 | `PartyLookup` (gRPC probe): Get / GetMany / Search with user and service tokens; inactive flag; scope applied |
| PM-12 | Migration of an Engine-mode company (test company created with the Engine forced to `Engine` mode through a Development-only seed hook): import with the same ids, checksum equal, `Switch` → `PartyService`, 2B writes 410, rerun changes nothing; tax id split into GSTIN / other tax id; open items, allocations, party ledger unchanged (X11) |
| PM-13 | Switch race: an Engine-side edit between export and switch → `Mismatch`, state `Failed`, Engine still accepts 2B writes; rerun → `Migrated` |
| PM-14 | Projection: duplicate and out-of-order `PartySnapshotV1` never lower the Engine version; control-account change reaches the Engine and voucher party lines use the new default |
| PM-15 | Permissions on every endpoint (403 audited); role carry-over gave the new keys to a role that held `accounts.party.*` |
| PM-16 (outage) | Party stopped: Engine journals / vouchers with existing parties still post; Party endpoints 503 through the gateway; messages queued and applied after restart |

The development-only hook in PM-12 / PM-13 is `POST /api/v1/accounts/parties/test/engine-mode` in the Engine, registered only when
`Harness:Enabled` = true and the environment is Development (the P2B-Q13 harness rule). It is the only way to recreate a 2B-mode
company after C1.

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`;
`PartyMaster` suite; the 14 migrated suites; complete suite with outage tests (all suites green or each failure explained). No
browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| K1 | GSTIN state validation needs tax regions, planned for C2 | **Bring tax regions (`TaxConfiguration.md` §1.1, table + seed + `GetRegions`) forward into C1**; C2 builds the rest | Format-only state check in C1, full check added in C2 |
| K2 | Switch mechanism | **Synchronous `PartyMigration.Switch` with a checksum under a row lock** (§2.3, deviation DB-4) | Switch on the first snapshot (approved design; leaves a lost-edit window) |
| K3 | KYC copy upload (needs owner routing in the Document service) | **Deferred to C5** with scanned supplier bills (owner routing built once for both); C1 stores KYC numbers and verification; `document_id` stays empty | Build Document owner routing in C1 |
| K4 | Code in `Auto` mode | **Optional; generated when blank, typed code accepted** (§2.5) | Always generated (breaks existing suites and imports) |
| K5 | Engine tables after the switch | **Keep 2B party write endpoints in code for `Engine`-mode companies** until every company is migrated; clean-up later (DB-3) | Remove them in C1 (no fallback) |
| K6 | Migration run | **Automatic at Party start-up for `Pending` companies, plus manual rerun** on the migration screen | Manual only |
| K7 | 2B Engine party read endpoints | **Kept** (ledger, open items, verify, form options); the Masters screens use them for the ledger tabs | Proxy them through Party |
| K8 | Existing suites | **Shared `New-RtParty` helper + move 2B write cases into `PartyMaster`** (E-C1-6) | Keep 2B write tests through the Development engine-mode hook for every suite |
| K9 | Existing roles | **One-time carry-over** of `accounts.party.*` to the matching `parties.*` keys (E-C1-5) | Administrators assign the new keys by hand |
| K10 | Menu | **New *Masters* group** (Customers, Suppliers and karigars) under order 45; migration screen under Administration | Keep under Accounts |
| K11 | Validators' location | **`Nexora.BuildingBlocks.Domain/Tax`** (Party now, Accounting Configuration registrations in C2) | Copy in each service |
| K12 | Address types for Party | Party's own `address_types` seeded `BILLING`, `SHIPPING`, `REGISTERED`; migrated 2B addresses keep their type codes (codes outside the seed are added as active types during import) | Map 2B types to the three seeds |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Lost or changed party data during migration | Same ids, idempotent import, checksum + synchronous switch under a lock (K2), Engine stays in 2B mode on any mismatch, snapshot before S0 |
| Engine projection lags behind Party (new party used immediately on a voucher) | `New-RtParty` waits for the projection; the screen shows the party only after `PartyLookup`; Engine posting answers `party.unknown`, and the line is re-checked when the snapshot arrives (posting exceptions reprocess) |
| Reporting reads stale data when it resyncs from the Engine before the projection catches up | Reporting reference reconciliation (Phase 3 X13) compares with the Engine on its schedule and resyncs; no Reporting change |
| Many closed suites change at once | One helper; suites change only how parties are created; full complete-suite run before G3 |
| Permission regressions for existing users | Carry-over (K9) + PM-15 |
| Tax ids leaking | Masked everywhere, reveal audited, never in events / logs (PM-09) |

## 9. Close-out

Stop for **G3-C1** with results, deviations (DB-4 and any found during the work) and remaining risks. C2 is not started without the
user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
