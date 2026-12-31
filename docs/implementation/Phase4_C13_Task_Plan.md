# Phase 4 – Checkpoint C13 Execution Task Plan: Phase 4 Exit and Close-out

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 24, **C13** – exit suite, service documentation, local-development consolidation, close-out (one checkpoint, no sub-checkpoints) |
| Status | **G1-C13 approved 2026-12-25; code complete 2026-12-26; G3-C13 approved 2026-12-26 – closed** (results and deviations D-C13-1..6 in plan §19). Gates: **G1-C13** (this plan with decisions Z1–Z18 and cross-service changes E-C13-1..6 in §3.2 / §7) → implementation → **G3-C13** (Phase 4 exit) |
| Specification | Plan §13 (C13 row), §14 (exit criteria X1–X11 → P4-EX-01..11); `Phase4_Overview.md` §5; the sprint files named per criterion in §5 below; `Phase2BExit.Tests.ps1` and `Phase2B_Accounting_Services.md` (precedent) |
| Depends on | C1–C12 closed (**G3-C12b approved 2026-12-25**); complete suite at G3-C12b: 784 tests with outage tests, all green after the OR-11 / OR-15 test fixes |
| Scope | `tests/runtime/Phase4Exit.Tests.ps1` (P4-EX-00 set-up + one test per exit criterion P4-EX-01..11); `docs/implementation/Phase4_Operational_Services.md` (new); `Local_Development_Setup.md` consolidated for Party, Inventory, Purchasing and Sales (ports, databases, runtime roles, service clients and secrets, gateway routes, start / stop scripts, runner); close-out of the plan, overview and master plan; open-items register; decision on C14 (P4-Q20). **Not in C13:** new features, Docker / Compose / CI / IIS wiring (D7), filing files, old-gold exchange (C14) |
| Closes | Plan §13 C13, §14 (evidence filled), WP 4.13; Phase 4 |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-25, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Each exit criterion is already proven in depth by a checkpoint suite: X1 `SalesOrders` SO-01, `SalesInvoices` SI-01, `Phase4Recon` RC-04; X2 SO-03, SI-10; X3 SI-02, SI-11, `JobWork` JW-06, `Stock` ST-03 / ST-05, SI-08; X4 SI-08, `AutoPosting` AP-02 pattern; X5 AP-12, RC-05; X6 RC-05b, RC-07..RC-09; X7 `JobWork` JW-03, `MetalSettlement` MS-05, AP-15; X8 SO-08, SI-14; X9 SO-06, SI-07, ST-11, ST-12, MS-06; X10 SI-06, `CustomerReceipts` CR-09, `BoardRates` BR-05; X11 `PartyMaster` PM-12 / PM-13 | The exit suite repeats the **minimal** assertion per criterion on its own data (the `Phase2BExit` pattern) and names the deep test in each case title |
| F2 | `Phase2BExit.Tests.ps1` stands alone: own company, own chart, own users (V3 hash by SQL, passwords never printed), one `Invoke-TestCase` per criterion, order chosen so that later tests do not disturb earlier ones | Same structure for `Phase4Exit` |
| F3 | Every operational service has a Development harness that re-sends a contract with a chosen event id (SI-08 uses `$siHarness` for `SalesTaxInvoicePostedV1` and `SalesTaxInvoiceAccountingPostedV1`) | Triple delivery (X4) needs no harness change |
| F4 | The mapping-set template `JEWELLERY-RETAIL-IND-AS` v1 (C11a) creates 14 accounts and 100 rules on an Ind AS company; RC-05 / RC-05b post a whole document chain on a company mapped only by the set and reconcile it (C11b) | The exit company is mapped by the template (Z3); X6 uses the C11b reconciliation (Z8) |
| F5 | Phase 3 **C12** (`Phase3Exit.Tests.ps1`, `Phase3_Reporting_Services.md`) was never written; plan §2 required it to be done or explicitly deferred before Phase 4 C1, and the log records neither | Decision Z10 |
| F6 | `Local_Development_Setup.md` already lists the Phase 4 ports (7211–7242) and has one paragraph per checkpoint; the runner prerequisite line (§6a) names ports only up to 7201 / 7202 | Consolidation, not a rewrite (Z12) |
| F7 | Open items carried in the log: O9 and P4-Q8 / Q13 / Q15 / Q18 (client accountant's confirmation); TC-C10b-7 (manual browser checklist); R-C3-a..e; open risks of C1–C3 (party re-read on type change, start-up migration job, rate guard date, `accounts.tax.resolve` caller); C12b: `ReconciliationRunner` catches only `DependencyUnavailableException`, so another error leaves a run `Running` until restart | Open-items register (Z16); the runner defect is E-C13-3 |
| F8 | Gateway routes for the Phase 4 services exist in `ocelot.Development.json` only (D-C3-3, D10); Docker and IIS wiring deferred with D7 | Stays deferred; recorded in the register (Z13) |

## 1. Deliverables

1. **`tests/runtime/Phase4Exit.Tests.ps1`** – P4-EX-00 (set-up) and P4-EX-01..11, one per exit criterion; registered in the runner as suite
   `Phase4Exit`.
2. **`docs/implementation/Phase4_Operational_Services.md`** – what Phase 4 adds per service: endpoints, gRPC services, events, accounting
   events and mapping roles, permissions, settings, databases and runtime roles, App screens, tests (outline §2.3).
3. **`Local_Development_Setup.md`** – one consolidated Phase 4 description (outline §2.4); the per-checkpoint paragraphs kept as history.
4. **Close-out** – plan §14 evidence column filled with the test ids, §19 close row, §20 next steps; `Phase4_Overview.md` status *Closed*;
   `NEXORA_Implementation_Plan.md` Phase 4 status; open-items register; the C14 decision recorded.
5. **E-C13-3** (if approved) – `ReconciliationRunner` failure handling.

## 2. Design

### 2.1 Exit suite structure

- Dot-sourced by `Invoke-RuntimeTests.ps1` like every suite; uses only `RuntimeTestKit.ps1` and `InventoryTestKit.ps1`; its helpers are
  local functions with the prefix `P4x` (no helper moved out of a closed suite – Z4).
- **Company A** (Ind AS, place of business Kerala): branches **B1** (Kerala) and **B2**; FY of the current date; mapping-set template applied
  (Z3); metal gold with 24K basis and 22K, categories with HUID required, locations; today's board rates (22K 13,260.00 – the SI-CALC-01 input –
  and the 24K basis); customer C (Kerala, B2C), registered customer K (Karnataka, B2B), supplier S, karigar G; bank and cash
  accounts; users created by the suite (§2.2).
- **Company U** – minimal company **without** the mapping set, used only for the missing-mapping half of X4 (Z7).
- Documents are dated today in the open period; board rates are entered for today (the UTC-midnight caveat R-C3-d applies and is noted in
  the header).
- Order: 00 → 01 → 02 → 03 → 08 → 05 → 07 → 04 → 06 → 09 → 10 → 11. X6 runs after every money and stock document of company A exists;
  X10 after X6 so that its refused SQL cannot hide a reconciliation difference; X11 last (it migrates a separate Engine-mode company).
- Each case title names the criterion and the deep test (e.g. `P4-EX-03 X3 (deep: SI-02, SI-11, JW-06, SI-08): …`).

### 2.2 Users

| User | Permissions | Use |
|---|---|---|
| clerk | the Phase 4 operating keys of Party, Inventory, Purchasing, Sales and `reports.*` for company A, all branches | documents, reports |
| b2 | the same keys, data scope branch B2 only | X9 branch scope |
| nocost | clerk without `inventory.cost.view` and without the GSTIN / tax-id reveal keys | X9 masking |
| outsider | member of company A, **no** permission | X9 endpoint sweep |

Sign-in through the V3 hash written by SQL (Phase 2B pattern); passwords stay in variables.

### 2.3 `Phase4_Operational_Services.md` outline

1. What Phase 4 adds (one paragraph per service: Party, Inventory, Purchasing, Sales; changed: Accounting Configuration, Accounting Engine,
   Reporting, User Administration, Identity, Gateway, App).
2. Services, ports, databases, runtime roles (from plan §3, as built).
3. HTTP endpoints through the gateway, per service (path, method, permission) – generated from the services' OpenAPI documents and
   checked by hand against the permission catalogues.
4. gRPC services and keys (`RateService`, `CategoryLookup`, `ReportingFeed` kinds, `TaxService`, `MappingResolver`, `PartyLookup`, …),
   service clients and their keys.
5. Integration events (published / consumed) and accounting events with components and mapping roles; the mapping-set template.
6. Settings (keys, defaults, owner) and number formats.
7. App screens (routes, menu, help) and reports.
8. Data protection: masking, sensitive fields, immutability guards.
9. Tests: suites and their ids; the exit suite.
10. Known limits and open items (link to the register, §9).

No secret, password or connection string with credentials appears in the document.

### 2.4 `Local_Development_Setup.md` consolidation

| Section | Change |
|---|---|
| §2 Port map | Verified against each service's `launchSettings.json` / `appsettings*.json` and `start-all.bat`; corrections only |
| §4 First-time setup | One ordered Phase 4 block: `setup-postgres.ps1` (databases `nexora_party`, `nexora_inventory`, `nexora_purchasing`, `nexora_sales` and their `*_app` roles), `configure-secrets.ps1` (service clients `nexora-party`, `nexora-inventory`, `nexora-purchasing`, `nexora-sales` and the keys added to `nexora-reporting`), Identity restart, mapping-set template note |
| §5 Daily use | Start / stop order including the four services; gateway routes (Development profile only, D-C3-3) |
| §6a Runtime test suite | Port prerequisite line extended to 7211–7242; suite list with `Phase4Exit`; outage-test note |
| §9 Troubleshooting | Phase 4 entries collected from the checkpoint paragraphs (Identity restart after key changes, `max_connections` 200, UTF-8 console R-C3-e, UTC-midnight R-C3-d) |
| new §10 Change history | The existing per-checkpoint paragraphs moved here unchanged (nothing deleted) |

## 3. Code affected

### 3.1 Within C13
`tests/runtime/Phase4Exit.Tests.ps1` (new), the runner registration, the documents above.

### 3.2 Changes outside C13 scope – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C13-1** | Runner | Suite `Phase4Exit` registered after every Phase 4 suite; description; no change to other suites |
| **E-C13-2** | Docs | `Local_Development_Setup.md` (§2.4), plan §14 / §19 / §20, `Phase4_Overview.md` status and change log, `NEXORA_Implementation_Plan.md` Phase 4 status, deferral notes in the sprint files marked closed where C12 / C13 closed them |
| **E-C13-3** | Reporting (closed Phase 3 / C11b part) | `ReconciliationRunner`: any exception of a run (not only `DependencyUnavailableException`) ends the run `Failed` with a reason code and is logged without data values; the scheduler continues. Evidence: a case added to `ReportingReferenceReconcile` or `OperationalReports` that forces a failure through the existing Development seam – **only if Z16 = fix** |
| **E-C13-4** | Any service | **No planned product change.** A defect found by the exit suite is fixed in its owner as F-C13-n, re-tested by its deep suite and reported at G3 – never worked around in the test |
| **E-C13-5** | Closed suites | **None expected.** If one must change (e.g. a shared count), it is reported at G3 |
| **E-C13-6** | Identity, User Administration, Accounting Configuration, Engine, Party, Inventory, Purchasing, Sales, Workflow, Audit, App | **No change** (no new key, menu item, route or configuration) |

**User action expected:** none (no new database, secret, service client or restart).

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C13-*`; baseline builds 0 / 0; complete-suite baseline 784 from G3-C12b; read-only checks: runtime role names of the four services, harness contracts used by X4, OpenAPI documents reachable for the X9 sweep, port / database / client names in the docs vs configuration | – |
| S1 | `Phase4Exit.Tests.ps1`: helpers, P4-EX-00, P4-EX-01, -02, -03, -08, -05, -07; run the suite alone until green | – |
| S2 | P4-EX-04, -06, -09, -10, -11; runner registration (E-C13-1); suite alone green; E-C13-3 if approved | – |
| S3 | `Phase4_Operational_Services.md`; `Local_Development_Setup.md` consolidation (E-C13-2) | – |
| S4 | Non-incremental Release + Debug builds; frontend typecheck / lint / build / `Check-FrontendRules.ps1` (no App change expected – run as proof); **complete suite with `-IncludeOutageTests`**; close-out documents (§9); stop | **G3-C13** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Test | Criterion | Assertions on the suite's own data | Deep tests |
|---|---|---|---|
| P4-EX-00 | – | Company A (B1, B2) and U; FY; template applied to A (all 17 events Complete); masters, rates, parties, accounts, users §2.2 | RC-02 |
| P4-EX-01 | X1 | SI-CALC-01 for customer C at B1: preview = posted invoice = **1,83,664.66** (metal 1,64,424.00, wastage 8,221.20, making 5,580.00, hallmarking 90.00, CGST 2,674.73, SGST 2,674.73); the same line for K (Karnataka) → IGST 5,349.46, no CGST / SGST; revenue journal of the posted invoice balances with the template accounts | SO-01, SI-01, RC-04 |
| P4-EX-02 | X2 | Rate-fixed order confirmed at 22K 13,260 (lock); board rate raised; invoice uses the locked rate for the locked weight and the board rate for the excess beyond tolerance; an unfixed order invoiced the same day uses the new rate | SO-03, SI-10 |
| P4-EX-03 | X3 | Tag on draft 1 → the same tag on draft 2 refused (409); posting a HUID-required piece without HUID refused; after the sale one COGS journal for the piece; the `SalesTaxInvoicePostedV1` redelivered → still one Sale stock document and one COGS journal | SI-02, SI-11, ST-03, SI-08 |
| P4-EX-08 | X8 | Booking advance on an order (receipt journal, Advance open item); invoice adjusts it; the advance open item is Settled (open 0), the invoice open item reduced by the advance | SO-08, SI-14 |
| P4-EX-05 | X5 | Two supplier bills of S; one payment allocating both with an early discount → both bill open items Settled, discount on the mapped account in the payment's journal; a payment allocating more than open refused (409), nothing posted | AP-12, RC-05 |
| P4-EX-07 | X7 | Metal issue to G; receipt (net fine received + allowed wastage); karigar metal balance = issued − (net fine + allowed wastage) in fine grams; settlement in fine gold reduces it by the settled weight and posts the gain / loss line | JW-03, MS-05, AP-15 |
| P4-EX-04 | X4 | For one document per accounting source (sales invoice, supplier bill, supplier payment, job-work receipt, metal settlement, stock melt) the accounting event re-sent twice with the **same** event id through the owner's harness → exactly one journal each; every posted document of company A has exactly one journal per accounting event (SQL count by source document); company U: a supplier bill → posting exception `mapping.missing`; template applied → reprocess → journal, exception `Reprocessed` | SI-08, AP-02, P2B-EX-02 |
| P4-EX-06 | X6 | *Reconcile now* (C11b) for company A → StockValue, MetalPayable and OpenItems **Matched**; independently: Inventory summary value per category role = Engine balance of the mapped inventory accounts; Purchasing karigar owed value = metal payable account; party open items = control accounts | RC-05b, RC-07..RC-09 |
| P4-EX-09 | X9 | Endpoint sweep (Z5): every operation of the Party, Inventory, Purchasing and Sales OpenAPI documents and the Reporting operational endpoints called by *outsider* → 403 (named exceptions only); *b2* sees no B1 piece, document or report row (404 / empty); *nocost*: cost fields `null` in stock lists, details and stock reports, GSTIN / tax ids masked in party, invoice and bill answers and exports | SO-06, SI-07, ST-11, ST-12, MS-06 |
| P4-EX-10 | X10 | As each runtime role (`SET ROLE nexora_<service>_app` in a psql session): UPDATE and DELETE of a posted sales invoice and its lines, sales return, customer receipt, supplier bill, supplier payment, job-work receipt, metal settlement, stock document, stock movement and an active board rate are refused (guard trigger or missing grant); rows unchanged | SI-06, CR-09, BR-05 |
| P4-EX-11 | X11 | An Engine-mode company with 2B parties and open items migrated to the Party master → same party ids, checksum equal; Reporting ageing and party statement of a migrated party equal its open items; the complete-suite result (Phase 2B / 3 suites green) recorded in the G3 log | PM-12, PM-13 |

Complete suite with `-IncludeOutageTests` at G3-C13 (all green or each failure explained). No outage case in the exit suite: outages are
proven by the checkpoint suites.

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend checks; `Phase4Exit` alone; complete suite with outage tests. No
browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| Z1 | Checkpoint size | **One checkpoint C13 with one G3** (tests + documents) | C13a tests / C13b documents |
| Z2 | Suite shape | **Standalone suite, own companies and users, one test per criterion, minimal re-assertion on its own data, deep test named in each title** (`Phase2BExit` pattern) | Exit suite that only checks that the deep tests passed (no own data) |
| Z3 | Mappings of company A | **Applied from the `JEWELLERY-RETAIL-IND-AS` template** (proves the template is enough for every Phase 4 document) | Rules created one by one by the suite |
| Z4 | Helpers | **Local `P4x` functions in the suite; no helper moved out of closed suites** | New shared `Phase4TestKit.ps1` extracted from the closed suites (changes them) |
| Z5 | "Every endpoint enforces its permission" | **OpenAPI-driven sweep** of the four services and the Reporting operational endpoints with the outsider token, expecting 403; the exception list (health, anonymous, membership-only lookups) written in the suite and in `Phase4_Operational_Services.md` | A hand-written list of representative endpoints |
| Z6 | Immutability "even by direct SQL from the app role" | **`SET ROLE` to each service's runtime role inside the test's psql session** (no password needed, nothing stored) | Run as the owner (proves the triggers but not the role's grants) |
| Z7 | X4 coverage | **Triple delivery for one document per accounting source + a one-journal-per-event count over every document of company A; missing mapping on company U** | Triple delivery for all 17 events |
| Z8 | X6 evidence | **C11b reconciliation Matched + independent sums** | Reconciliation only |
| Z9 | X11 "Phase 2B / 3 suites still pass" | **Recorded from the complete-suite run at G3**; the exit test proves ids and ageing / statement on its own migrated company | Run those suites from inside the exit suite |
| Z10 | Phase 3 C12 (never written, F5) | **Explicit deferral recorded now** (plan §2 asks for this); proposed as a separate small checkpoint after Phase 4, with Phase 3 X7 (background exports) marked backlog as C10 | Add it to C13 as C13b (`Phase3Exit.Tests.ps1` with X7 not applicable, `Phase3_Reporting_Services.md`) |
| Z11 | Services document | **One `Phase4_Operational_Services.md` for all Phase 4 services and changes** (`Phase2B_Accounting_Services.md` structure) | One document per service |
| Z12 | Local setup | **Consolidate into the existing sections; per-checkpoint paragraphs moved to a change-history section unchanged** | Leave the paragraphs in place and only add a summary |
| Z13 | Deployment wiring (Docker, `ocelot.json` / `ocelot.Docker.json`, IIS) | **Stays deferred (D7, D-C3-3, D10)**; listed in the register | Wire it in C13 |
| Z14 | Close-out documents | **Plan §14 evidence, §19, §20; overview status *Closed*; master plan Phase 4 status; open-items register in `Phase4_Operational_Services.md` §10 and plan §20** | Separate close-out report |
| Z15 | C14 old-gold exchange (P4-Q20) | **Decided by the user at G3-C13**: include → write `OldGoldExchange.md` and a C14 plan after G3-C13; otherwise backlog. No C14 work before that | Decide now |
| Z16 | Open items F7 | **Fix only the `ReconciliationRunner` defect in C13 (E-C13-3); list every other item in the register with owner and proposal** | Fix nothing in C13 (register only) |
| Z17 | Order of cases | **§2.1 order (X6 after all documents, X10 after X6, X11 last)** | Numeric order with separate companies per test |
| Z18 | Test data dates | **Today in the open period; rates for today; R-C3-d noted in the header** | Fixed past dates (needs back-dated rates and periods) |

## 8. Risks

| Risk | Mitigation |
|---|---|
| The endpoint sweep meets endpoints that legitimately answer without a permission (lookups, health) | Explicit exception list reviewed at G3; every exception documented with its reason |
| The exit suite finds a product defect late in the phase | Fixed in its owner (E-C13-4), deep suite re-run, reported as F-C13-n at G3 |
| A long suite run crosses UTC midnight (R-C3-d) | Run again; documented in the header |
| Shared state with other suites (Live Reporting companies, broker queues) | Own companies; waits on projection status, not fixed sleeps |
| Documents drift from the code | Endpoint and key lists taken from OpenAPI and the catalogues at S3, not from memory |
| `SET ROLE` needs a superuser session | The runner already connects as the local PostgreSQL administrator; the password is entered by the user at the prompt and never written |

## 9. Close-out

At S4: plan §14 evidence column = P4-EX ids, §19 row *"C13 code complete – awaiting G3-C13"*, §20 next steps (C14 decision, Phase 3 C12,
open-items register, Docker work D7, client accountant's confirmation O9); `Phase4_Overview.md` change log. After **G3-C13**: Phase 4
status *Closed* in the overview and the master plan. Nothing is committed unless the user asks.

Stop for **G1-C13** now; implementation starts only after the user's approval. Stop for **G3-C13** after S4 with results, deviations and
remaining risks.

---

© 2026 NEXORA. All rights reserved.
