# Phase 4 – Checkpoint C12 Execution Task Plan: Operational Reports and Dashboard Tiles

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 23, **C12** – sub-checkpoints **C12a** (operational document projections fed by new snapshot events and feed RPCs of Sales and Purchasing; *Sales register*, *Purchase register*, *GST summary*, *Order book*; operational load, rebuild and reconciliation foundation) and **C12b** (stock-movement, karigar-metal, board-rate and inventory-reference projections; *Stock summary*, *Stock ledger*, *Karigar metal balances*, *Board-rate history*; the five dashboard tiles), R1 |
| Status | **Approved at G1-C12 2026-12-25 (R1–R36 and E-C12-1..14 as proposed); C12a approved at G3-C12a 2026-12-25; C12b approved at G3-C12b 2026-12-25 – C12 closed.** Gates: **G1-C12** (this plan with decisions R1–R36 and cross-service changes E-C12-1..14 in §3.2 / §7, **and** the sprint file `OperationalReports.md` and `Phase4_Database_Design.md` §26–§27 written with it) → C12a implementation → **G3-C12a** → C12b implementation → **G3-C12b** |
| Specification | `docs/sprints/OperationalReports.md` (new), `Phase4_Database_Design.md` §26–§27, plan §11 / §12 / §14 X6, X9, `ReportingProjections.md`, `FinancialReports.md` §1.2 / §1.7, `ManagementDashboard.md` §2, `SalesInvoices.md`, `SalesReturnsAndReceipts.md`, `SalesOrders.md`, `SupplierBills.md`, `KarigarJobWork.md`, `StockManagement.md`, `BoardRates.md` |
| Depends on | C3–C11 (all operational documents; **G3-C11b approved 2026-12-25**); Reporting store, load, rebuild, reconciliation, report viewer, dashboard (Phase 3) |
| Scope | **C12a:** contracts `SalesDocumentRecordedV1`, `SalesOrderSnapshotV1`, `PurchaseDocumentRecordedV1`; feed protos `SalesReportingFeed` / `PurchasingReportingFeed` (`ListDocuments`, `ListOrders`, `GetTotals`); Sales `snapshot_version`; Reporting operational status, load / rebuild runs, consumers, tables §26.1–§26.5, reports sales register / purchase register / GST summary / order book, permissions `reports.sales|purchases|gst.*`, reconciliation kinds `OperationalDocument` / `OperationalOrder`, status card, four screens. **C12b:** `StockMovementRecordedV1` additive fields, `KarigarMetalEntriesRecordedV1`, `InventoryReportingFeed` (`ListMovements`, `ListBoardRates`, `GetTotals`), `PurchasingReportingFeed.ListKarigarEntries`, inventory reference re-read, tables §26.6–§26.9, reports stock summary / stock ledger / karigar metal / board-rate history, `reports.stock.*`, reconciliation kinds `OperationalStock` / `KarigarMetal` / `BoardRate`, five dashboard widgets, four screens. **Not in C12:** filing files (GSTR-1 / 3B), margin reports, customer analysis, background exports, Docker / IIS wiring (R35) |
| Closes | Plan §11 (all reports and tiles), §12 report routes, WP 4.12; the deferrals *"karigar metal balances report (C12)"* (`KarigarJobWork.md`, C7 J25), *"order book report and overdue-orders tile (C12)"* (`SalesOrders.md`), *"sales register, GST summary, dashboard tiles (C11 / C12)"* (`SalesInvoices.md`), *"credit-note register (C12)"* (`SalesReturnsAndReceipts.md`), *"purchase register and GST summary (C12)"* (`SupplierBills.md`), *"`StockMovementRecordedV1` for Reporting (C12)"* (`StockManagement.md`), *"`ItemCategoryChangedV1` … Reporting C12"* (`InventoryMasters.md`), *"Reporting projection in C12"* of the tax events (`TaxConfiguration.md` – re-read, R21), C11 O25 (dashboard tiles) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-25, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Reporting consumes no Sales, Purchasing or Inventory event and has no operational projection; its only operational link is the C11b reconciliation (read RPCs, stores runs only) | New projections, consumers, load and rebuild (R2) |
| F2 | The operational events are request / answer messages: `SalesTaxInvoicePostedV1` / `SalesReturnPostedV1` carry piece ids and tags; `PurchaseBillPostedV1` stock lines only (no tax, HSN, service lines); `SalesOrderConfirmedV1` only for karigar orders; payments, receipts, standalone job orders, order ready / invoiced publish no operational event; contracts state "no customer data / no GSTIN" | New snapshot events with the register data (R3); the existing events stay as they are |
| F3 | The accounting-source events carry money components per category and tax totals per head, but no weights, HSN, tax by rate, party state or registration type | Not usable for the registers or the GST summary (R3) |
| F4 | `StockMovementRecordedV1` is published for every posted stock document (receipt, tagging, transfer dispatch / receive, adjustment, melt, purchase receipt / return, karigar issue / return / receipt, settlement, sale, sales return) with weights, cost, locations, category and purity; it has no movement id, metal id, tag / lot number or valuation method; it has no subscriber | Additive fields, consumed by Reporting (R14) |
| F5 | `BoardRateChangedV1` is published when a rate becomes active (entry without approval, derivation, approval); no subscriber | Consumed as is (R20) |
| F6 | Sales stores per-line HSN, tax code, rate and one tax figure, the CGST / SGST / UTGST / IGST / cess split only on the header; Purchasing stores the split per line; both copy party GSTIN, state and registration type onto the document at posting | Line split allocated by the Sales feed (R12); state and registration type sent, GSTIN never (R11) |
| F7 | `sales_orders` has `promised_date` (NOT NULL), statuses Draft / Confirmed / InProduction / Ready / CancelPending / Cancelled / PartlyInvoiced / Invoiced, `advance_held`, rate locks; no version column; no overdue flag anywhere | `snapshot_version` added (R9); overdue computed by the report (R16) |
| F8 | Inventory *Stock → Summary* (`GET stock/summary`) gives pieces / gross / net / fine / value per branch × location × category × purity (current only); `stock_movements` is append-only with weights and cost; no stock-ledger-by-date endpoint; values are `null` without `inventory.cost.view` | Stock summary as of a date from movements, equal to the Inventory summary today (R17, R18); cost rule reused (R19) |
| F9 | Purchasing `karigar_metal_ledger` / `karigar_metal_balances` (fine balance, owed fine, owed value) per branch × karigar × metal; no `MetalAccount` gRPC (C7 J25 named it) | New event + feed entries (R15); J25's "Party screen metal balance" stays out (R34) |
| F10 | Inventory `CategoryLookup` accepts service tokens with `inventory.master.view`; `TaxService.GetRegions` accepts service tokens with `accounts.tax.view`; metals, purities and locations publish no change event | Inventory reference re-read (R21); two keys for `nexora-reporting` (E-C12-9) |
| F11 | No paged list-documents RPC exists in Sales, Purchasing or Inventory | Three feed services (R4) |
| F12 | Report foundation: `ReportGate`, `ReportScope`, `meta`, 413 / 503 filters, `ReportFamilies` + `ReportFormPermissions`, client CSV / PDF through `export-log`, App `ReportShell` / `ReportViewer` / `usePagedReportScreen` / `useScreenExport` | Reused unchanged |
| F13 | Dashboard: `DashboardDto` with nullable widgets and `hiddenWidgets`; widget keys evaluated in the controller; App `KpiTiles` returns null for hidden widgets; ApexCharts 4.7.0 (`ApexChart`, `chartTheme`); `Dashboard.Tests.ps1` DB-05 asserts the exact `hiddenWidgets` list | Five widgets added (R26); DB-05 list extended (E-C12-12) |
| F14 | Reporting permission catalogue 22 keys (RP-01 asserts the sorted list); menu group *Reports* items up to sort 95 | +9 keys (a), +3 keys (b); 8 menu items 100–170 (R30) |
| F15 | Phase 3 reconciliation (scheduled every 30 min, harness 600) compares projections with their sources and requests re-reads on reference drift | Extended with operational kinds (R24) |
| F16 | ~1 090 Live Reporting companies exist in the development database (runtime suites) | Operational load per company and lazy (R7) |
| F17 | Complete suite at G3-C11b: **761 tests, 761 passed** with outage tests | Baseline |

## 1. Deliverables

1. **Contracts (C12a / C12b)**: snapshot events and feed protos (`OperationalReports.md` §1.1–§1.4).
2. **Owner changes**: Sales (documents, orders, `snapshot_version`, feed), Purchasing (documents, karigar entries, feed), Inventory
   (movement event fields, feed) – each publishing in the posting transaction through the existing outbox.
3. **Reporting (C12a)**: operational status, load / rebuild runs, consumers, document and order projections, four reports, permissions,
   reconciliation kinds, status card and *Rebuild operational data*.
4. **Reporting (C12b)**: stock, karigar, board-rate and reference projections, four reports, `reports.stock.*`, reconciliation kinds,
   five dashboard widgets.
5. **App**: eight report screens (shared viewer), dashboard *Operations* tile row, status card, help, menu.
6. **Tests**: `OperationalReports.Tests.ps1` OR-00..OR-17 (OR-00..OR-10 a parts at G3-C12a; b parts and OR-11..OR-17 at G3-C12b), closed-suite
   updates (E-C12-12).
7. **Docs**: as-built notes, overview change log, `Local_Development_Setup.md` (new options, Identity restart, suite), plan §19.

## 2. Design

### 2.1 Layers

| Service | Layer | Content |
|---|---|---|
| Contracts | IntegrationEvents / Protos | `Sales/SalesReportingEvents.cs` (`SalesDocumentRecordedV1`, `SalesOrderSnapshotV1`), `Purchasing/PurchasingReportingEvents.cs` (`PurchaseDocumentRecordedV1`, `KarigarMetalEntriesRecordedV1`), `StockMovementLine` additive fields; protos `sales/v1/sales_reporting_feed.proto`, `purchasing/v1/purchasing_reporting_feed.proto`, `inventory/v1/inventory_reporting_feed.proto` (records shaped like the events) |
| Sales | Domain / Application / Infrastructure / Api | `SalesOrder.snapshot_version` raised in the aggregate on every non-draft change; `SalesReportingSnapshots` (builds both events from the aggregates, line tax split R12) called by the posting use cases and every order use case; feed queries (EF, read-only, `IgnoreDataScope` with the service caller's company); `SalesReportingFeedGrpcService` (service-only key `sales.reporting.feed`); migration `OrderSnapshotVersion` |
| Purchasing | Application / Infrastructure / Api | `PurchaseReportingSnapshots` (bill / return posting), karigar entries event where `karigar_metal_ledger` rows are written (one event per document); feed queries; `PurchasingReportingFeedGrpcService` (`purchasing.reporting.feed`) |
| Inventory | Application / Infrastructure / Api | `StockPostingCore` fills the new movement fields; feed queries (`stock_movements` + tag / lot numbers, active `board_rates`, totals from the existing summary query); `InventoryReportingFeedGrpcService` (`inventory.reporting.feed`) |
| Reporting | Domain | `ProjectedSalesDocument` (+ lines, tenders), `ProjectedPurchaseDocument` (+ lines), `ProjectedSalesOrder` (+ lines), `ProjectedStockMovement`, `ProjectedKarigarEntry`, `ProjectedBoardRate`, inventory reference rows, `OperationalStatus` on the company, run kinds, difference kinds |
| | Application | `OperationalEventHandlers` (one per event, inbox + operational lock, upsert / newest wins, unknown reference → re-read request), `OperationalLoader` (load and rebuild: feeds → upsert with run mark → sweep), `OperationalResync` (record-kind re-reads), report queries (`SalesRegister`, `PurchaseRegister`, `GstSummary`, `OrderBook`, `StockSummary`, `StockLedger`, `KarigarMetal`, `BoardRateHistory`), dashboard extension, reconciliation extension (`OperationalReconciler`), catalogues |
| | Infrastructure / Api | EF mappings §26, migrations `OperationalDocuments` / `OperationalStock`, gRPC feed clients (named, registered when the address is configured – C11b pattern), `OperationalProjectionWriter` (advisory lock `hashtext('op:' || org)`), SQL readers, `OperationalReportsController`, status / rebuild actions on `ProjectionsController` |

### 2.2 Event and load flow

1. Owner posts / changes the record → snapshot event in the same transaction (outbox) → Reporting queue `nexora-reporting.<event>`.
2. Handler: processed? → skip. Company unknown or operational `NotLoaded` → register, request `OperationalLoad`, **store the record
   anyway** (it will be confirmed by the load). Otherwise take the shared operational lock, upsert (document: replace header + lines;
   order: only if `snapshot_version` higher; movement / entry: insert or ignore; rate: newest `last_event_at`), mark processed, set
   `operational_last_event_at`, commit.
3. `ProjectionRunWorker` claims `OperationalLoad` / `OperationalRebuild` runs (existing claim pattern): exclusive operational lock per
   page batch, feeds paged by id → upsert with `seen_run_id`; at the end, in one transaction under the exclusive lock, rows of the company
   with another `seen_run_id` are deleted (sweep), company `Live`, run completed. Owner unavailable → run `Failed`, company stays
   `Loading` (retried after `LoadRetrySeconds`) or back to `Live` (rebuild); nothing swept.
4. Reconciliation (Phase 3 runner): for operational `Live` companies, `GetTotals` of each owner vs the same aggregates of the projection
   → grace re-check → differences of the new kinds → `operational_resync_requested` for the record kinds → the sync worker re-reads them
   (upsert only).

### 2.3 Report queries

Plain SQL in `SqlOperationalReportReader` inside the report snapshot (`REPEATABLE READ`, read-only), branch scope always applied
(`unit_id = ANY(@units)` unless company-wide), totals computed over the full filtered set, paging after ordering. Stock summary and ledger:
on-hand / running sums with window functions over `stock_movements` (`+` for movements into a location, `−` out of one); pool rate as of
the date from the `Average` movements per metal. Karigar ageing: FIFO in SQL (cumulative debits vs cumulative credits per karigar and
metal). GST summary: grouping sets over the line tables with the B2B / inter-state flags of the header.

### 2.4 Permissions and gRPC

| Key | Holder | Use |
|---|---|---|
| `reports.sales.view|export|print`, `reports.purchases.*`, `reports.gst.*` (a), `reports.stock.*` (b) | users (System Administrator automatically) | reports, export, print, dashboard widgets |
| `inventory.cost.view` (exists) | users | value columns of the stock reports and the stock tile |
| `sales.reporting.feed`, `purchasing.reporting.feed`, `inventory.reporting.feed` | **service-only** (`nexora-reporting`; user tokens refused) | feed RPCs |
| `inventory.master.view`, `accounts.tax.view` (exist) | + `nexora-reporting` | `CategoryLookup`, `TaxService.GetRegions` |

### 2.5 Frontend

`App/src/domains/reports/pages/{SalesRegister,PurchaseRegister,GstSummary,OrderBook,StockSummary,StockLedger,KarigarMetal,BoardRateHistory}Page.tsx`
on the `JournalRegisterPage` pattern (`SPEC`, `Fields`, `usePagedReportScreen`, `useScreenExport`, `ReportViewer`, `ExportMenu`), tables in
`components/operational/*`, `BoardRateHistoryChart` (ApexCharts line, one series per purity, ≤ 4 series directly labelled + legend, 2 px
lines, crosshair tooltip, table fallback – dataviz rules), `KarigarEntriesDrawer`; `reportModels.ts` keys / families / titles;
`operationalReportService.ts`; dashboard `OperationsTiles.tsx` (five tile functions returning null when hidden); status page
*Operational data* card and *Rebuild operational data* modal; help entries. Functions ≤ 30 lines, no new npm packages.

## 3. Code affected

### 3.1 Within C12
`Api/src/Services/Reporting/*`, the feed services and snapshot publishers in Sales / Purchasing / Inventory, contracts, `App/src/domains/reports/*`,
`App/src/domains/dashboard/*` (tiles), help content, the new suite.

### 3.2 Changes outside C12 scope – **each needs its own approval** (§7)

| Item | Where | Change | Sub |
|---|---|---|---|
| **E-C12-1** | Contracts | New events `SalesDocumentRecordedV1`, `SalesOrderSnapshotV1`, `PurchaseDocumentRecordedV1` (a), `KarigarMetalEntriesRecordedV1` (b); **additive fields** on `StockMovementLine` (`MovementId`, `MetalId`, `TagNumber`, `LotNumber`, `ValuationMethod`) (b); three new feed protos – additive only, no existing field changed | a / b |
| **E-C12-2** | Sales | `sales_orders.snapshot_version` + migration `OrderSnapshotVersion`; snapshot events published in the posting / order transactions (every non-draft order change); feed service + key `sales.reporting.feed`; line tax split for the feed and the event (R12) | a |
| **E-C12-3** | Purchasing | Document snapshot event at bill / return posting (a); karigar entries event wherever `karigar_metal_ledger` rows are written (b); feed service + key `purchasing.reporting.feed` | a / b |
| **E-C12-4** | Inventory | `StockPostingCore` fills the new movement fields; feed service + key `inventory.reporting.feed` | b |
| **E-C12-5** | Reporting | Operational projections §26, consumers, load / rebuild runs (kinds), reports, keys, dashboard widgets, reconciliation kinds, options `Reporting:Operational` | a / b |
| **E-C12-6** | Reporting (closed Phase 3 parts) | `rebuild_runs.kind` and `reconciliation_differences.kind` check constraints widened; `ProjectionStatusDto` gains an `operational` block; `ReconciliationRunner` calls the operational reconciler for operational `Live` companies (ledger and reference comparison unchanged); `DashboardDto` gains five nullable widgets | a / b |
| **E-C12-7** | User Administration | Menu items §27 (eight, sorts 100–170) and `ForeignMenuPermissions` entries | a / b |
| **E-C12-8** | App (outside the reports domain) | Both `routes.json`, route config, menu icon map, help registry; dashboard *Operations* row | a / b |
| **E-C12-9** | Identity (configuration) | `nexora-reporting` + `sales.reporting.feed`, `purchasing.reporting.feed` (a), `inventory.reporting.feed`, `inventory.master.view` (b), `accounts.tax.view` (a) – **Identity restart** (the runner restarts it) | a / b |
| **E-C12-10** | GrpcProbe | Commands for the three feeds (paging, totals, user-token refusal) | a / b |
| **E-C12-11** | Runner / harness | Suite `OperationalReports`; harness options `Reporting:Operational:LoadRetrySeconds = 5`; a development-only test seam `Reporting:Testing:OperationalLoadPauseSeconds` (0; refused outside Development) to observe 503 during a load (OR-01) | a |
| **E-C12-12** | Closed suites | `ReportingProjections` RP-01 permission list (+9 a, +3 b); `Dashboard` DB-05 `hiddenWidgets` list (+`boardRates`, `metalWithKarigars`, `overdueOrders`, `sales`, `stockByKarat`) (b); suites that count Sales / Purchasing / Inventory permission keys (e.g. `InventoryTestKit` 23 → 24) updated; `ReportingRebuild`, `ReportingReferenceReconcile`, `Phase4Recon`, `StockManagement` asserted green unchanged | a / b |
| **E-C12-13** | Wiring / docs | No new service or gateway route (`/api/v1/reports/*` exists; feeds are gRPC on the existing ports); `Local_Development_Setup.md`; `Phase4_Overview.md` §1 status; `StockManagement.md` / `KarigarJobWork.md` / `SalesOrders.md` deferral notes marked closed | a / b |
| **E-C12-14** | Accounting Engine, Accounting Configuration, Party, Workflow, Audit | **No change** | – |

**User action expected:** none beyond the Identity restart that the runner performs; no new database, secret or service client.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C12a-*`; baseline build 0 / 0; complete-suite baseline 761/761 from G3-C11b; confirm the closed-suite assertions of E-C12-12 by grep | – |
| S1 | Contracts (E-C12-1 a); Sales `snapshot_version`, snapshot events, feed (E-C12-2); Purchasing document event and feed (E-C12-3 a); Identity configuration (E-C12-9 a); GrpcProbe (E-C12-10 a); quick check: a posted invoice / bill / confirmed order reaches a probe consumer and the feeds page | – |
| S2 | Reporting: migration `OperationalDocuments`, status, runs, consumers, loader, sweep, resync, reconciliation kinds (E-C12-5 / -6 a); reports sales register, purchase register, GST summary, order book; keys; export families | – |
| S3 | App: four screens, status card and rebuild modal, help, menu (E-C12-7 / -8 a) | – |
| S4 | `OperationalReports.Tests.ps1` OR-00..OR-10 (a parts); closed suites (E-C12-12 a); runner (E-C12-11); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C12a** |
| S5 | Snapshot `YOA-pre-P4-C12b-*`; contracts (E-C12-1 b); Inventory movement fields and feed (E-C12-4); Purchasing karigar event and feed (E-C12-3 b); Identity (E-C12-9 b); GrpcProbe (b) | – |
| S6 | Reporting: migration `OperationalStock`, consumers, reference re-read, reports stock summary / ledger / karigar / board-rate history, `reports.stock.*`, reconciliation kinds, dashboard widgets (E-C12-5 / -6 b); App four screens, tile row, help, menu (E-C12-7 / -8 b) | – |
| S7 | OR-00..OR-17 (b parts); closed suites (E-C12-12 b); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C12b** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `OperationalReports.Tests.ps1` | OR-00..OR-17 – `OperationalReports.md` §5. Worked examples: **OR-02** the client invoice (SI-CALC-01, total ₹1,83,664.66, CGST / SGST ₹2,674.73 each) in the sales register and the GST summary (3 % row, intra-state, B2C); **OR-12** stock summary = Inventory summary row by row with an average pool |
| closed suites | E-C12-12 |
| complete suite | every suite with `-IncludeOutageTests` at G3-C12a and G3-C12b |

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`; the suites above;
complete suite with outage tests (all green or each failure explained) at each G3. No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| R1 | Checkpoint size | **C12a (documents: sales / purchase registers, GST summary, order book + the foundation) and C12b (stock, karigar, rates, dashboard tiles)**, each with its own G3; one G1 | One checkpoint C12 |
| R2 | Where the reports run | **Reporting projections** (plan §11, `BaseWorkflow.md` §2.3, dashboard rule X11) | Live report endpoints in each owning service (no projections; dashboard and cross-service reports would call three services per request) |
| R3 | How projections learn changes | **New snapshot events with the full record, published in the owner's posting / change transaction (outbox) – the Phase 3 ledger pattern** | Reporting polls the feeds every N seconds (no event change; lag, more load); enrich the existing request / answer events (changes closed contracts that other services consume) |
| R4 | Load and rebuild source | **One service-only feed gRPC per owner, paged by id (`after_id`), plus `GetTotals` for the reconciliation** | Replay the owners' outboxes (not kept); direct database reads (refused by the architecture) |
| R5 | Contract style | **New contracts beside the existing events; `StockMovementRecordedV1` extended additively** (versioned contracts rule) | `V2` copies of the existing events |
| R6 | Record identity | **Document / order / movement / entry / rate id of the owner** (retries republish with a new event id – consumers key on the record id) | Event id |
| R7 | Operational load | **Lazy per company** (first operational event, report request or dashboard request); status `operational_status`; 503 until `Live` | Load every Live company at start-up (~1 090 development companies, three feeds each) |
| R8 | Rebuild | **In-place re-read with mark (`seen_run_id`) and sweep under an exclusive operational advisory lock; runs in `rebuild_runs` (kinds `OperationalLoad` / `OperationalRebuild`); permission `reports.projection.rebuild`; audited** | Shadow tables and swap (the ledger pattern – more tables for a smaller benefit: operational rows are replaced whole) |
| R9 | Order versions | **`sales_orders.snapshot_version` raised on every non-draft change (newest wins)** | Event time (`OccurredAt`) – clock-dependent, two changes in one millisecond tie |
| R10 | Which orders | **From confirmation on (drafts never sent)**; cancelled / invoiced kept (book filters by status) | Drafts too |
| R11 | Sensitive data | **No GSTIN, PAN, mobile or KYC value in events, feeds or Reporting; registration type, state and a `b2b` flag instead; walk-in display name without the mobile** | GSTIN masked in Reporting (still a copy of sensitive data in another database) |
| R12 | Sales line tax split | **The Sales feed / event allocates the header CGST / SGST / UTGST / IGST / cess to lines in proportion to line tax (largest remainder) – Σ lines = header** | Store the split per line in Sales (schema change, migration of posted rows – posted documents are immutable); compute in Reporting (tax logic outside its owner) |
| R13 | Line cost in the sales register | **Not sent** (margin is out of scope; cost is protected by `inventory.cost.view`) | Send cost and show margin with the cost permission |
| R14 | Stock ledger source | **`StockMovementRecordedV1` with the additive fields; projection keyed by movement id** | New `StockMovementSnapshotV1` |
| R15 | Karigar metal source | **New `KarigarMetalEntriesRecordedV1` from the transaction that writes `karigar_metal_ledger`** (the issue / receipt events are stock requests that can be refused and republished) | Derive from `JobWorkMetalPostedV1` / `JobWorkReceiptPostedV1` / `MetalSettlementPostedV1` |
| R16 | Overdue order | **Open status (Confirmed, InProduction, Ready, PartlyInvoiced, CancelPending) and promised date < as-of date** (Ready orders not collected count as overdue) | Exclude Ready |
| R17 | Stock summary time basis | **As of a date (default today), computed from movements**; equal to Inventory's summary today | Current only (copy of Inventory's summary) |
| R18 | Stock balances | **Computed at query time from `stock_movements` (indexed); no balance table in C12** | Maintained balance table (faster at large volume; more write paths) – revisit with production volumes |
| R19 | Stock value permission | **Inventory's `inventory.cost.view` (one cost permission system-wide)**; values `null` without it | New `reports.stock.cost` key |
| R20 | Board-rate history | **Active rates only (`BoardRateChangedV1`); end-of-day rate per purity, carried days flagged** | Include pending / rejected rates |
| R21 | Inventory reference and tax regions | **Re-read through `CategoryLookup` / `TaxService.GetRegions` on unknown ids, on `ItemCategoryChangedV1` and in each reconciliation** (no change events exist for metals, purities, locations; tax events carry no names) | New change events in Inventory |
| R22 | Place of supply | **Party state recorded on the document at posting; branch state when the party has none (walk-in)** | Party's current state (changes history) |
| R23 | GST summary content | **Output / input per rate, HSN + rate, state + rate; B2B / B2C; intra / inter; notes separate; net per head as information** | GSTR-1 table layout (B2B invoice-wise, B2CL, B2CS, HSN) – later, with filing (plan §1.3) |
| R24 | Projection reconciliation | **Extend the Phase 3 reconciliation (scheduled + *Reconcile now*) with operational kinds against `GetTotals`; drift requests a record-kind re-read; rebuild for rows only in Reporting** | Add check `P` to the C11b operational reconciliation (changes the closed C11b status list and suite RC-12) |
| R25 | Permission families | **Four families × view / export / print: `sales` (sales register, order book), `purchases` (purchase register, karigar metal), `gst`, `stock` (stock summary, stock ledger, board-rate history)** – 12 keys | One family per report (8 × 3 = 24 keys); one `reports.operations.*` family |
| R26 | Dashboard tiles | **Five widgets in `GET reports/dashboard`, each equal to its report and hidden without its key: `sales` (dashboard range), `boardRates` (at `to`), `overdueOrders` (current), `stockByKarat` (as of `to`), `metalWithKarigars` (as of `to`)** | Separate tiles endpoint |
| R27 | Tiles before the operational load | **Tiles `null` with `meta.operationalDataPending`; financial widgets unaffected; the request starts the load** | Dashboard 503 until loaded |
| R28 | "Today's sales" | **Sales tile follows the dashboard range (preset *Today* = today's sales; equals the sales register for the same dates)** | Always today, whatever the range |
| R29 | Metal with karigars | **From the karigar metal balances (Dr fine balance per metal), equal to the karigar report** | Stock at karigar locations (Inventory view; differs by consumed / owed metal) |
| R30 | Menu | **Eight items in group *Reports*, sorts 100–170 after *Operational reconciliation*** | New group *Operational reports* |
| R31 | Routes | **`/reports/sales-register`, `/purchase-register`, `/gst-summary`, `/order-book`, `/stock-summary`, `/stock-ledger`, `/karigar-metal`, `/board-rate-history`** (plan §12 names, `stock-*` split) | – |
| R32 | Export | **Client CSV / PDF through `export-log` with the family keys; PDF limit `reports.pdf.max-rows`** (Phase 3) | Server-side files |
| R33 | Paging and size | **Paging max 100; row cap `InteractiveMaxRows` (413); totals over the full filtered set** | – |
| R34 | Karigar metal balance on the Party screen (C7 J25) | **Not in C12** – the report and Purchasing's *Karigar metal* screen cover it; the Party screen would need Party → Reporting calls | Add a Party screen panel reading the report |
| R35 | Deployment wiring | **Local Development only** (as O30) | Docker and production gateway now |
| R36 | Tests | **`OperationalReports.Tests.ps1` OR-00..OR-17**; outage cases OR-10 | Two suites |

## 8. Risks

| Risk | Mitigation |
|---|---|
| An order change path forgets the snapshot | One builder called by every order use case; `OperationalOrder` reconciliation compares Σ `snapshot_version` and counts per status; OR-06 walks every state |
| Large stock histories make query-time balances slow | Indexes §26.6; row cap; R18 revisit with production volume (balance table) |
| GST figures differ from the documents by paise | Header amounts authoritative; largest-remainder line split (R12); OR-02 / OR-04 assert Σ lines = header and summary = registers |
| Sensitive data leaks into Reporting | Contracts without GSTIN / PAN / mobile fields (R11); OR-08 pattern scan of every projection table and answer |
| Load of many companies at once | Lazy loading per company, one run at a time per company, `LoadRetrySeconds` |
| Cross-service changes touch closed services | Additive contracts and read-only feeds; one new column in Sales; full suite at each G3 |
| Events published before Reporting knew the company | Stored and confirmed by the load (§2.2); reconciliation proves equality |

## 9. Close-out

Stop for **G3-C12a** after S4 and for **G3-C12b** after S7 with results, deviations and remaining risks. C13 is not started without the
user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
