# Phase 4 – Checkpoint C11 Execution Task Plan: Seeded Mapping Set "Jewellery retail (Ind AS)" and Operational Reconciliation

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 23, **C11** – sub-checkpoints **C11a** (mapping-set templates in Accounting Configuration, the seeded set `JEWELLERY-RETAIL-IND-AS` v1, preview and apply in one step, *Apply mapping set* on the Event mappings screen) and **C11b** (operational reconciliation in Reporting: documents ↔ journals, stock ↔ GL, karigar metal payable ↔ GL, open items ↔ control accounts, stock legs Pending / Failed, job-work accrual as information; read RPCs in Engine, Sales, Purchasing, Inventory, Accounting Configuration; *Reports → Operational reconciliation*), O1 |
| Status | **Approved at G1-C11 2026-12-24 (O1–O32 and E-C11-1..12 as proposed); C11a in development.** Gates: **G1-C11** (this plan with decisions O1–O32 and cross-service changes E-C11-1..12 in §3.2 / §7, **and** the sprint file `OperationalAccountingEvents.md` and `Phase4_Database_Design.md` §24–§25 written with it) → C11a implementation → **G3-C11a** → C11b implementation → **G3-C11b** |
| Specification | `docs/sprints/OperationalAccountingEvents.md` (new), `Phase4_Database_Design.md` §24–§25, plan §8.2 / §8.3 item 5 / §11 / §14 X4, X6, `AccountingEventMapping.md`, `ChartOfAccounts.md` §1.5, `ReportingProjections.md` (reconciliation runs), `ManagementDashboard.md` §2, `StockManagement.md`, `KarigarJobWork.md`, `ReceivablesPayables.md` |
| Depends on | C5–C10 (all 17 operational events and their documents; **G3-C10b approved 2026-12-24**); chart templates (2A); accounting events, simulate, posting reconciliation (2B); Reporting reconciliation runs and the dashboard (3) |
| Scope | **C11a:** template tables and loader, template file (25 accounts, 100 rules over 17 events), `GET mapping-sets`, `GET …/preview`, `POST …/apply` (atomic, idempotent, audited), permission `accounts.event.apply-template`, modal on *Event mappings*. **C11b:** `LedgerFeed.GetSourceEvents / GetAccountBalances / VerifyOpenItems` (Engine), `AccountingSourceLedger.ListEvents / ListStockLegs` (Sales, Purchasing, Inventory), `StockValuation.GetTotals` (Inventory), `JobWorkLedger.GetBalances` (Purchasing), `MappingResolver.ListTargets` (Accounting Configuration), Reporting runs (manual and scheduled), six checks (D, S, M, O, K; J information), run screen, permissions `reports.reconciliation.view|run`. **Not in C11:** dashboard tiles (C12, O25), operational reports (C12), new accounting events (O3), automatic repair (O23), Docker / IIS wiring (O30) |
| Closes | Plan §8.2 "seeded mapping set", §8.3 item 5 "reconciliation (extended)", the evidence for exit X6 (P4-EX-06 in C13 reuses RC-05); the C5 / C6 deferral *"seed mapping set in C11"*; `KarigarJobWork.md` §1.4 *"the accrual account is reconciled in C11"* (check J, information – O32); `SupplierBills.md` §1 *"Stock receipt pending (C11 reconciliation reports it)"* and §2 *"the C11 reconciliation lists returns with stock Failed"* (check K – O31); `StockManagement.md` *"the reconciliation with the GL (C11, exit X6) use this figure"* (check S) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-24, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Catalogue holds **19** v1 definitions; plan §8.2 names `SALES_INVOICE_POSTED v2`, `PURCHASE_BILL_POSTED v2`, `STOCK_TRANSFERRED_BETWEEN_ROLES`, which were built as other codes or not needed | No new event (O3); the set covers the 17 operational events (O4) |
| F2 | `accounting_event_mappings` has conditions branch / party category / payment method / item category, `Fixed` or `Role` sources; rules are created one at a time; no import, copy or template exists | Template tables + apply path that calls the existing rule validation for every rule (O11) |
| F3 | Roles are only `PartyControl` and `BankAccount`; IM-D2 / KJ-D4 / M12 replaced the planned roles | Set uses fixed accounts + the two roles (O5) |
| F4 | Chart templates `STANDARD-IFRS` and `STANDARD-IND-AS` are loaded from files into `coa_templates`; apply only on an empty chart; `company_chart_profiles` records the standard | Mapping-set templates follow the same pattern (O6); the set needs the Ind AS profile (O7) |
| F5 | `STANDARD-IND-AS` has no UTGST / cess, stock with job workers, metal payable, COGS, round-off, discount, melt loss, settlement gain / loss, price variance accounts | 14 new accounts created by the apply in free codes of the template's groups (O9) |
| F6 | Every operational runtime suite builds its company on `STANDARD-IFRS` with its own test mappings (e.g. 1141 Prepaid used as karigar stock) | Closed suites unaffected; RC suite uses fresh Ind AS companies; reconciliation of old RT companies would show drift (expected, never asserted) |
| F7 | Engine `PostingReconciliationJob` (2B) checks only the Engine's own consistency, logs warnings, stores nothing | Kept unchanged (O24); the operational checks are new |
| F8 | Reporting has persisted runs (`reconciliation_runs`), grace re-check, outage → Failed, audit, a runs screen – projection ↔ Engine only | Operational reconciliation hosted in Reporting with its own tables (O14) |
| F9 | Each operational service keeps one row per accounting event (`sales_accounting_events`, `purchase_accounting_events`, `stock_accounting_events`, PK `event_id` = Engine `SourceEventId`) with status and journal | Check D is keyed by source event id (O16); no schema change in the services |
| F10 | Engine journals carry `SourceModule / SourceDocumentType / SourceDocumentId / SourceEventId` (unique on event id); `processed_accounting_events` keeps outcome and journal; no RPC lists them or returns current balances | Three new `LedgerFeed` read RPCs (E-C11-3) |
| F11 | Inventory values pieces at cost, specific lots at open cost, average lots from one company-wide pool per metal; no valuation RPC; stock transfers and karigar location moves revalue nothing in the GL | Valuation totals RPC; stock compared as a company total (O17) |
| F12 | Purchasing `karigar_metal_balances.owed_value` is the carrying value on *Metal payable*, changed at document posting; job receipts accrue job-work charges that supplier bills clear without a link (C7) | Job-work balances RPC; owed value compared with the payable accounts (check M); unbilled job work as information (check J) |
| F12b | Sales and Purchasing documents keep a `stock_status` (`Pending` / `Failed` + message, *Retry stock*) for their Inventory leg; earlier sprint files promise that C11 lists stuck and failed stock legs | Stock-leg list RPC (check K) |
| F13 | Engine `GET open-items/verify` (2B, exit X5) compares party lines with open items per account; its party-account subquery has no explicit organisation filter | Reused through `VerifyOpenItems`; filter added (O27) |
| F14 | Reporting consumes no operational events and has no operational projections (C12); `SalesOrders.md` / C8 plan place the overdue-orders tile in C12, `SalesInvoices.md` says "C11 / C12" | Tiles move to C12 (O25) |
| F15 | Service client `nexora-reporting` holds `accounts.ledger.feed`, `accounts.coa.view`, `accounts.year.view`, `admin.organization.view` | Adds `accounts.event.resolve` and three new service-only keys (E-C11-8, O26) |
| F16 | Complete suite at G3-C10b: **742 tests, 742 passed** with outage tests | Baseline |

## 1. Deliverables

1. **Mapping-set templates** (`OperationalAccountingEvents.md` §2): tables, start-up loader, the template file, list / preview / apply, audit,
   events, application history (C11a).
2. **App (C11a)**: *Apply mapping set* modal on *Event mappings* (preview tables, apply, history), help.
3. **Read RPCs (C11b)**: Engine, Sales, Purchasing, Inventory, Accounting Configuration (§4.3 of the sprint file).
4. **Operational reconciliation (C11b)**: Reporting runs, scheduler, six checks (D, S, M, O, K; J information), endpoints, retention, audit.
5. **App (C11b)**: *Reports → Operational reconciliation* (status cards, runs, *Run now*, run drawer), help, menu.
6. **Tests**: `Phase4Recon.Tests.ps1` RC-00..RC-16 (RC-00..RC-05a at G3-C11a; RC-05b..RC-16 at G3-C11b), closed-suite updates (E-C11-11).
7. **Docs**: as-built notes, overview change log, `Local_Development_Setup.md` (new options, Identity restart), plan §19.

## 2. Design

### 2.1 Layers

| Service | Layer | Content |
|---|---|---|
| Accounting Configuration | Domain | `MappingSetTemplate` (+ accounts, rules), `MappingSetApplication`; error codes `mapping_set.chart_mismatch`, `mapping_set.chart_missing`, `mapping_set.conflicts`, `mapping_set.not_found` |
| | Application | `MappingSetTemplateRegistrar` (file → tables, as `ChartTemplateRegistrar`), `MappingSetPlanner` (one pure plan for preview and apply: accounts create / use / conflict, rules add / keep / conflict – MS-R2, MS-R3), `ApplyMappingSetHandler` (lock profile, plan, refuse on conflicts, create accounts through the chart domain, create rules through the existing mapping domain + `EnsureValidAsync`, application row, audit, outbox), queries; `ListTargetsHandler` (C11b) |
| | Infrastructure / Api | EF mappings §24, migration `MappingSetTemplates`, `MappingSets:TemplateFiles` option, `MappingSetsController` actions on `EventsController` route, gRPC `ListTargets` |
| Engine | Api / Infrastructure | `LedgerFeed.GetSourceEvents`, `GetAccountBalances`, `VerifyOpenItems` (read queries; service token `accounts.ledger.feed`) |
| Sales, Purchasing, Inventory | Api / Infrastructure | `AccountingSourceLedger.ListEvents` / `ListStockLegs` (one shared proto, one implementation per service over its own tables); Inventory `StockValuation.GetTotals`; Purchasing `JobWorkLedger.GetBalances`; service-only key per service |
| Reporting | Domain | `OperationalReconciliationRun`, `OperationalDifference`, outcomes / checks / kinds |
| | Application | `OperationalReconciliationRunner` (claim, read sets, pass 1, grace, pass 2, keep common differences, store, audit), six checkers (D, S, M, O, K, J) as separate classes, request / list / detail / status handlers, options validation |
| | Infrastructure / Api | EF mappings §25, migration `OperationalReconciliation`, gRPC clients (Sales, Purchasing, Inventory, `MappingResolver`), scheduler in the existing projection worker loop (own interval), retention, `OperationalReconciliationController` |

### 2.2 Apply (C11a)

1. `FOR UPDATE` on the company's `company_chart_profiles` row (missing → `mapping_set.chart_missing`; standard ≠ template's →
   `mapping_set.chart_mismatch`).
2. Plan: for each template account – code exists → check type / posting / active / not group (use or conflict); missing → group exists?
   (create or conflict). For each template rule – active company-wide rule for the slot → keep; else validate as a new rule (event active,
   component, side, role offered, account postable – the account may be one the plan creates) → add or conflict.
3. Conflicts → 409 with the plan's conflict list. Otherwise create accounts, then rules, then the application row; one `SaveChanges`;
   audit `accounts.mapping-set.applied`; outbox events as the existing commands publish them.
4. Response: counts + the plan (the preview shape).

### 2.3 Reconciliation run (C11b)

Sprint file §3.3. Checker details:

- **D**: page through `AccountingSourceLedger.ListEvents` of the three services and `LedgerFeed.GetSourceEvents` for modules `Sales`,
  `Purchasing`, `Inventory` in the window; join by event id; classify (`OperationalAccountingEvents.md` §3.1); source events younger than
  `PendingAgeSeconds` skipped; Failed + open exception → `open_exceptions`; duplicate journals from the Engine rows.
- **S**: `ListTargets(StockComponents)` → stock accounts; `StockValuation.GetTotals` → expected total (+ information rows per location type and
  item category); `GetAccountBalances(stock accounts)` → GL total (+ information rows per account); one `StockValue` row when they differ.
- **M**: `ListTargets(MetalPayableComponents)` → payable accounts; `JobWorkLedger.GetBalances` owed value vs `GetAccountBalances` (credit balance positive).
- **O**: `VerifyOpenItems` rows with a non-zero difference.
- **K**: `ListStockLegs(older_than = now − PendingAgeSeconds)` of Sales and Purchasing → `StockPending` / `StockFailed` rows.
- **J**: `GetBalances` (accrued − billed per karigar) and `GetAccountBalances(ListTargets(AccrualComponents))` → information rows only.

### 2.4 Permissions and gRPC

| Key | Holder | Use |
|---|---|---|
| `accounts.event.apply-template` | users (Accountant, System Administrator) | apply a mapping set |
| `reports.reconciliation.view`, `reports.reconciliation.run` | users | reconciliation screen / start a run |
| `sales.accounting.reconcile`, `purchasing.accounting.reconcile`, `inventory.accounting.reconcile` | **service-only** (`nexora-reporting`; the RPCs refuse user tokens) | read RPCs |
| `accounts.event.resolve` (exists) | + `nexora-reporting` | `ListTargets` |

### 2.5 Frontend

`App/src/domains/accounts/components/events/ApplyMappingSetModal.tsx` (template select, preview `Tabs` *Accounts* / *Rules* with status tags,
information alert, *Apply*; history list), button on `EventMappingsPage`; service calls in `eventService.ts`.
`App/src/domains/reports/pages/OperationalReconciliationPage.tsx` (status cards per check, open exceptions / pending events with links,
runs `DataTable`, *Run now* modal with from / to), `OperationalRunDrawer` (differences grouped by check, document and journal links), service,
models, hooks; help entries. Functions ≤ 30 lines, no new npm packages, `userLabel` names, amounts through `formatAmount`.

## 3. Code affected

### 3.1 Within C11
`Api/src/Services/AccountingConfig/*` (mapping sets, `ListTargets`), `Api/src/Services/Reporting/*` (operational reconciliation), the read RPC
implementations in Engine, Sales, Purchasing, Inventory, `App/src/domains/accounts/*` (modal), `App/src/domains/reports/*` (page), help
content, the new suite.

### 3.2 Changes outside C11 scope – **each needs its own approval** (§7)

| Item | Where | Change | Sub |
|---|---|---|---|
| **E-C11-1** | Contracts (protos) | New `operations/v1/accounting_source.proto` (`AccountingSourceLedger.ListEvents`), `inventory/v1/stock_valuation.proto` (`StockValuation.GetTotals`), `purchasing/v1/job_work_ledger.proto` (`JobWorkLedger.GetBalances`); `AccountingSourceLedger` also has `ListStockLegs`; `accounts/v1/ledger_feed.proto` + `GetSourceEvents`, `GetAccountBalances`, `VerifyOpenItems`; `accounts/v1/mapping_resolver.proto` + `ListTargets` – additive fields and RPCs only | b |
| **E-C11-2** | Accounting Configuration | Templates (§24), loader, template file, endpoints, permission `accounts.event.apply-template` (a); `ListTargets` (b) | a / b |
| **E-C11-3** | Accounting Engine | Three `LedgerFeed` read RPCs; **organisation filter added to the party-account subquery of `VerifyAsync`** (also used by `GET open-items/verify` – result unchanged for correct data, O27) | b |
| **E-C11-4** | Sales | `AccountingSourceLedger` implementation (events and stock legs), catalogue key `sales.accounting.reconcile` (service-only) | b |
| **E-C11-5** | Purchasing | `AccountingSourceLedger` (events and stock legs), `JobWorkLedger`, key `purchasing.accounting.reconcile` | b |
| **E-C11-6** | Inventory | `AccountingSourceLedger`, `StockValuation`, key `inventory.accounting.reconcile` | b |
| **E-C11-7** | Reporting | Operational reconciliation (§25), options `Reporting:OperationalReconciliation`, gRPC clients to Sales / Purchasing / Inventory / Accounting Configuration `MappingResolver`, keys `reports.reconciliation.view|run`, retention worker extended | b |
| **E-C11-8** | Identity (configuration) | `ServiceTokens:Clients:nexora-reporting:Permissions` + `accounts.event.resolve`, `sales.accounting.reconcile`, `purchasing.accounting.reconcile`, `inventory.accounting.reconcile` – **Identity restart** (the runner restarts it) | b |
| **E-C11-9** | User Administration | Menu item `reports.operational-reconciliation` (*Operational reconciliation*, `ReconciliationOutlined`) in group *Reports* after *Reporting status* | b |
| **E-C11-10** | App (outside the two domains) | Both `routes.json`, route config, menu icon map, help registry | a / b |
| **E-C11-11** | Closed suites | Suites counting permission keys (JR-02 and similar), menu items or catalogue keys updated to the new totals; `EventMapping` – no count change (no new event); `AutoPosting`, `Dashboard`, `ReportingRebuild` / `ReportingReferenceReconcile` unchanged (asserted green); runner: suite `Phase4Recon`, harness options (`Reporting:OperationalReconciliation:IntervalMinutes = 0`, `PendingAgeSeconds = 5`, `GraceSeconds = 3`) | a / b |
| **E-C11-12** | Wiring / docs | No new service or gateway route (`/api/v1/accounts/events/*` and `/api/v1/reports/*` exist in `ocelot.Development.json`); `Local_Development_Setup.md` (options, Identity restart); `Phase4_Overview.md` §1 status | a / b |

**User action expected:** none beyond the Identity restart that the runner performs; no new database, secret or service client.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C11a-*`; baseline build 0 / 0; complete-suite baseline 742/742 from G3-C10b | – |
| S1 | Accounting Configuration: migration `MappingSetTemplates`, domain, registrar, template file, planner, list / preview / apply, permission (E-C11-2 a); quick check: template loads, apply on a fresh Ind AS company leaves every event *Complete* | – |
| S2 | App modal, button, history, help (E-C11-10 a) | – |
| S3 | `Phase4Recon.Tests.ps1` RC-00 (a part) .. RC-05 (a part); closed suites (E-C11-11 a); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C11a** |
| S4 | Snapshot `YOA-pre-P4-C11b-*`; protos (E-C11-1); Engine RPCs + O27 (E-C11-3); Sales / Purchasing / Inventory RPCs and keys (E-C11-4..6); `ListTargets` (E-C11-2 b); Identity configuration (E-C11-8); GrpcProbe commands for the new RPCs | – |
| S5 | Reporting: migration `OperationalReconciliation`, runner, checkers, scheduler, retention, endpoints, keys, options (E-C11-7); menu (E-C11-9); App page and drawer, help (E-C11-10 b) | – |
| S6 | RC-05 (b part) .. RC-16, closed suites (E-C11-11 b); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C11b** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `Phase4Recon.Tests.ps1` | RC-00..RC-16 – `OperationalAccountingEvents.md` §6. Worked examples: **RC-04** the client invoice simulated on the applied set (₹1,83,664.66); **RC-05** a company mapped only by the set runs the full document chain and reconciles **Matched** in all four checks (X6) |
| closed suites | E-C11-11 |
| complete suite | every suite with `-IncludeOutageTests` at G3-C11a and G3-C11b |

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`; the suites above;
complete suite with outage tests (all green or each failure explained) at each G3. No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| O1 | Checkpoint size | **C11a (mapping set) and C11b (operational reconciliation)**, each with its own G3; one G1 | One checkpoint C11 |
| O2 | Suite | **`Phase4Recon.Tests.ps1` RC-00..RC-16** (plan §13 name) | Two suites |
| O3 | New accounting events | **None** – the 19 definitions cover every Phase 4 document; plan §8.2's `v2` / `STOCK_TRANSFERRED_BETWEEN_ROLES` names were replaced during C5–C10 | Add the plan names as aliases |
| O4 | Events in the set | **The 17 operational events**; the Phase 2B `SALES_INVOICE_POSTED` / `PURCHASE_INVOICE_POSTED` (Sample harness) stay out | Include them |
| O5 | Account roles | **Unchanged (`PartyControl`, `BankAccount`)**; inventory, payable, clearing as fixed accounts (IM-D2, KJ-D4, M12) | Add the plan's four roles |
| O6 | Form of the set | **File-defined, versioned template loaded at start-up into `mapping_set_templates` (pattern of the chart templates), applied on request** | Seeded automatically into every new company; a SQL seed script |
| O7 | Chart prerequisite | **Company chart profile `STANDARD-IND-AS`**; other or empty charts refused (409) | Map by account name; allow any chart |
| O8 | Template versions | **Code + version; a higher version is added beside the old one; applying a newer version adds only missing slots** | Replace the old version |
| O9 | Accounts and treatment | **Sprint file §2.2 / §2.3: 11 Ind AS accounts + 14 new ones (1116, 1166, 1167, 2137–2139, 4950, 4960, 5310, 7891–7894, 7896); trade discount against revenue 4100; settlement discount 7891; COGS 5310; job-work charges through 2117 – to be confirmed by the client's accountant before G3-C11a** (data only) | Other accounts / codes |
| O10 | Item categories | **One inventory account (1114) for every category**; category rules added later by the company | Separate accounts for bullion, stones, silver |
| O11 | Apply semantics | **Fill gaps: create missing accounts and rules for unmapped company-wide slots; keep existing rules (even with other targets); conditional rules untouched; idempotent** | Replace the company's rules; refuse when any rule exists |
| O12 | Conflicts | **Atomic: any conflict → 409 with the list, nothing written** | Apply what fits, report the rest |
| O13 | Permission | **New `accounts.event.apply-template`** (as `accounts.coa.apply-template`) | `accounts.event.configure` |
| O14 | Where the reconciliation runs | **Reporting**, new tables beside the Phase 3 runs (persisted runs, grace re-check, outage rule, audit and runs screen already exist; Reporting reads only) – **deviation from plan §8.3 item 5 "Phase 2B job, extended"** | Extend the Engine job (no persistence, no screen today; the Engine would call the operational services) |
| O15 | Which GL accounts are "stock" / "metal payable" | **The fixed accounts of the company's own rules (active and inactive) for configured components** (`Reporting:OperationalReconciliation:StockComponents` / `MetalPayableComponents`) via `MappingResolver.ListTargets` – no new account flag | An account flag / reconciliation account list per company on a new screen |
| O16 | Document ↔ journal key | **Accounting source event id** (each service's `*_accounting_events` row = one Engine `SourceEventId`), plus posted documents needing accounting without an event row | Document id + type |
| O17 | Granularity of S and M | **Company totals** (average pools revalue lots across locations and categories; branch transfers post no journal); per-account / location / category rows as information | Per account / per category comparison (false drift for average pools) |
| O18 | Time basis | **Current balances for S, M, O; document-date window for D** (manual default: current financial year start → today; scheduled: last 35 days) | As-of-date valuation from the movement ledger |
| O19 | In-flight work | **`PendingAgeSeconds` (900) + two passes `GraceSeconds` (60) apart; only differences in both passes count** | One pass; Pending excluded entirely |
| O20 | Permissions | **`reports.reconciliation.view`, `reports.reconciliation.run`; no `inventory.cost.view` needed (totals only, no piece cost)** | Reuse `reports.projection.view|rebuild` |
| O21 | Data scope | **Company-wide users only** (403 `data_scope.denied` otherwise) | Branch figures for branch users |
| O22 | Schedule | **Daily (`IntervalMinutes` 1440), one company per pass; harness 0** | Manual only |
| O23 | Repair / alerts | **Report only – no automatic repair, no notification in C11** | Notify holders of the view key on drift (Notifications service) |
| O24 | Engine posting reconciliation (2B) | **Unchanged** (Engine-internal consistency; the new check D covers the cross-service part) | Remove it |
| O25 | Dashboard tiles | **Move to C12** with the operational projections (dashboard figures come from projections, `ManagementDashboard.md` §2; C8 plan already puts the overdue tile in C12) | Build in C11b from new live summary endpoints (sprint file §5 alternative; deviation until C12) |
| O26 | Read RPC security | **Service-only keys per service, held only by `nexora-reporting`; user tokens refused** | Reuse view keys |
| O27 | `VerifyAsync` organisation filter | **Add it** (defence in depth; same results for correct data; Parties / Allocations / Phase2BExit suites assert it) | Leave as is |
| O28 | Screen and route | **`/reports/operational-reconciliation`, menu *Reports → Operational reconciliation*; *Apply mapping set* as a modal on *Event mappings*** | Tab on *Reporting status*; separate mapping-set page |
| O29 | Gateway | **No new route** (existing `accounts/events` and `reports` routes) | – |
| O30 | Deployment wiring | **Local Development only** (as N34) | Docker and production gateway now |
| O31 | Stock legs (promised by `SupplierBills.md` §1 / §2) | **Check K: posted Sales / Purchasing documents with stock leg `Failed`, or `Pending` longer than the pending age, listed with the reason; they make the run *Drift*** | A separate work list without a drift verdict |
| O32 | Job-work accrual (promised by `KarigarJobWork.md` §1.4) | **Check J as information only**: unbilled job work per karigar (accrued by receipts − billed service charges) beside the GL balance of the accrual accounts; no drift verdict, because the accrual account also holds other accruals and bills are not linked to receipts | Strict comparison with a dedicated *Job-work charges accrued* account in the set and an item-category rule for job-work categories |

## 8. Risks

| Risk | Mitigation |
|---|---|
| The client's accountant chooses other accounts or treatments | Template is data; a new version or company edits after the apply need no code; confirmation before G3-C11a (O9) |
| Apply interferes with a company's existing rules | Fill-gaps semantics, conditional rules untouched, preview first, atomic conflicts (O11, O12), RC-02 / RC-03 |
| False drift from timing | Pending age + two passes (O19); Failed-on-both-sides counted, not drift (OR-R4); RC-10 / RC-11 |
| False drift from valuation method | Company totals with exact pool allocation (O17); RC-05 Matched on a real chain |
| Companies set up before C11 (or the RT companies) show drift | Expected and explained in the sprint file; no test asserts old companies; scheduled runs audit only Drift / Failed |
| Large companies make runs slow | Paged RPCs, window on D, totals for S / M, one company per pass, `MaxDifferences` |
| Cross-service RPC changes touch closed services | Additive protos and read-only queries; full suite at each G3 |
| Opening stock entered without an opening-balance journal | Shows as `StockValue` drift until the opening journal is posted – documented as the intended signal |

## 9. Close-out

Stop for **G3-C11a** after S3 and for **G3-C11b** after S6 with results, deviations and remaining risks. C12 is not started without the user's
go-ahead.

---

© 2026 NEXORA. All rights reserved.
