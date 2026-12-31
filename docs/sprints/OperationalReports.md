This file defines the **Operational Reports and dashboard tiles** requirements for this project (work package 4.12).
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C12 (Sprint 23), sub-checkpoints **C12a** (document projections: sales register, purchase register, GST summary, order book) and **C12b** (stock, karigar metal and board-rate projections: stock summary, stock ledger, karigar metal balances, board-rate history; dashboard tiles; projection reconciliation of the operational data) – `Phase4_C12_Task_Plan.md` R1 |
| Services | **Reporting** (projections, loads, consumers, reports, dashboard tiles, reconciliation); **Sales**, **Purchasing**, **Inventory** (new snapshot events published in the posting transaction and service-only feed RPCs for loads and rebuilds – additive); configuration changes in Identity (service-client keys) and User Administration (menu) |
| Depends on | `Phase4_Overview.md` §4, `ReportingProjections.md` (store, load, sync, rebuild, reconciliation, freshness), `FinancialReports.md` §1.2 / §1.7 (report gate, snapshot, branch scope, `meta`, row cap, viewer, export-log), `ManagementDashboard.md` (dashboard API, widget rule X11), `SalesInvoices.md`, `SalesReturnsAndReceipts.md`, `SalesOrders.md`, `SupplierBills.md`, `SupplierPayments.md` §returns, `KarigarJobWork.md`, `StockManagement.md`, `BoardRates.md`, `TaxConfiguration.md`, `OperationalAccountingEvents.md` (C11b reconciliation) |
| Client screens | None. All screens follow the Phase 3 shared report viewer; the board-rate chart follows `BasisRateChart` on *Board rates* |
| Decisions | Plan §11, §12, §14 X6 / X9; P3-Q9 (report permission families × view / export / print), P3-Q18 as changed by D-C11-10 (ApexCharts); C12 decisions R1–R36 in `Phase4_C12_Task_Plan.md` §7 |
| Status | **Written 2026-12-25, approved at G1-C12 (2026-12-25).** Physical design: `Phase4_Database_Design.md` §26–§27 |
| Not in this file | GSTR-1 / GSTR-3B filing files, e-invoicing, e-way bills (plan §1.3); margin / profitability by piece; customer-wise sales analysis; background exports (Phase 3 backlog); Docker / IIS wiring (R35) |

---

## 1. Concepts

### 1.1 Where the data comes from

Reporting never reads another service's database (`BaseWorkflow.md` §2.3). Today it consumes no Sales, Purchasing or Inventory event:
the operational events are request / answer messages between services and carry ids and weights only (no values, tax, HSN or party
facts), and the rich data lives in each service's own tables. C12 therefore follows the Phase 3 ledger pattern exactly:

| Need | Live changes | Load and rebuild |
|---|---|---|
| Phase 3 ledger (existing) | `LedgerEntriesPostedV1` (full lines) | `LedgerFeed.GetEntries` (paged by id) |
| **C12 operational data** | **One snapshot event per changed record, published by the owning service in the same transaction as the change (outbox)** | **One service-only feed RPC per record kind, paged by id** |

| Record (projection) | Owner | Snapshot event (new unless stated) | Feed RPC (new) | Sub |
|---|---|---|---|---|
| Sales document (posted invoice, posted sales return / credit note) | Sales | `SalesDocumentRecordedV1` | `SalesReportingFeed.ListDocuments` | a |
| Sales order (from confirmation; every later change) | Sales | `SalesOrderSnapshotV1` | `SalesReportingFeed.ListOrders` | a |
| Purchase document (posted supplier bill, posted purchase return / debit note) | Purchasing | `PurchaseDocumentRecordedV1` | `PurchasingReportingFeed.ListDocuments` | a |
| Karigar metal ledger entry | Purchasing | `KarigarMetalEntriesRecordedV1` | `PurchasingReportingFeed.ListKarigarEntries` | b |
| Stock movement | Inventory | `StockMovementRecordedV1` (**exists**; additive fields, §1.4) | `InventoryReportingFeed.ListMovements` | b |
| Board rate (active rows) | Inventory | `BoardRateChangedV1` (**exists**, unchanged) | `InventoryReportingFeed.ListBoardRates` | b |
| Inventory reference (metals, purities, categories, locations) | Inventory | `ItemCategoryChangedV1` (exists); others re-read | `CategoryLookup.GetCategories / GetPurities / GetLocations` (exist; service token with `inventory.master.view`) | b |
| Parties (names, type) | Party / Engine | existing `Party*` events (Reporting already consumes them) | existing `LedgerFeed.GetParties` | – |
| Source totals for the reconciliation | each owner | – | `*ReportingFeed.GetTotals` | a / b |

Rules (OP-R1..OP-R12):

- **OP-R1** A snapshot event carries the complete record (header, lines, tenders) as committed; the consumer replaces the projected record.
  Posted documents are immutable, so a document snapshot is written once (a retry republishes the same content with a new event id –
  the consumer keys on the document id, never on the event id).
- **OP-R2** Mutable records (sales orders) carry the owner's `snapshotVersion` (a counter on the order raised by every change); the
  projection keeps the highest version (newest wins). Load rows are stamped with the version read, so an event that arrives during a load
  wins when it is newer.
- **OP-R3** Feed RPCs page by record id (`after_id`, `limit` ≤ `Reporting:FeedPageSize`) over a read-only snapshot and return records in
  id order. A load is a full scan: a record committed behind the cursor after its page was read arrives by its event (same transaction),
  so nothing is lost (as the Phase 3 load, `ReportingProjections.md` §1.1 item 8).
- **OP-R4** **No GSTIN, PAN, mobile number or KYC value** is sent to or stored in Reporting. Documents carry the party id, the display
  name (walk-in: the name typed on the invoice, never the mobile), the registration type, the state code and a `b2b` flag (the party
  had a GSTIN at posting). The GSTIN stays on the document screens (masked, audited reveal).
- **OP-R5** Tax per line: the owner sends the CGST / SGST / UTGST / IGST / cess split per line. Purchasing stores it per line already;
  Sales stores the split only on the header, so the Sales feed allocates the header amounts to the lines in proportion to the line tax
  (largest remainder, two decimals) – Σ lines = header exactly (R12).
- **OP-R6** Consumers are idempotent (Wolverine inbox + processed-event store), apply one company's operational records under the
  company's **operational advisory lock** (shared; the rebuild takes it exclusive – §1.5), and never call other services. An unknown
  inventory reference id (category, purity, location, metal) is stored and requests the inventory-reference re-read (Phase 3 pattern).
- **OP-R7** Operational loading is **per company and lazy**: the first operational event of a company, the first operational report
  request, the first form request of an operational report (opening its screen; the form answers `operationalStatus`) or the first
  dashboard request with an operational tile starts the company's operational load. Company status
  `operational_status` = `NotLoaded` / `Loading` / `Live` / `Rebuilding` / `Faulted` (beside the ledger status). Operational reports
  answer **503 `dependency_unavailable`** while it is not `Live` / `Rebuilding` (as the ledger reports); the dashboard returns the
  operational tiles as `null` with `meta.operationalDataPending = true` and keeps the financial widgets (R27).
- **OP-R8** Amounts `numeric(19,4)` in base currency; weights `numeric(14,3)` grams (stored as the owner rounds them, never recomputed).
- **OP-R9** Reporting reads only; it never writes documents, stock, rates or GL (as OR-R9 of C11).
- **OP-R10** Each projection table carries `organization_id` and, where the owner has one, `unit_id` (branch scope, `IUnitScoped`).
  Board rates and inventory reference rows are company-level (as in Inventory).
- **OP-R11** Viewing is not audited; export and print are audited through `export-log` (`FinancialReports.md` §1.7).
- **OP-R12** Every report and tile equals its source screen for the same filters (X9 / X11 evidence): the sales register = Sales
  invoice / return lists, the purchase register = bill / return lists, the stock summary = Inventory *Stock → Summary*, the stock ledger
  = piece / lot history, the karigar balances = Purchasing *Karigar metal*, the board-rate history = Inventory rate history.

### 1.2 Sales and purchase documents (C12a)

Sales document snapshot (`SalesDocumentRecordedV1`, published by Sales in the posting transaction of an invoice or a sales return):
document id, type `Invoice` / `Return`, number, date, branch, posted at, customer party id, display name, walk-in flag, registration type,
state code, `b2b`, inter-state flag, order number (invoice from an order), original invoice id / number (return), metal value, value
addition, making, discount, stones, hallmarking, service charges, taxable, CGST, SGST, UTGST, IGST, cess, round-off, total; lines (line
no, kind, tag no, category id / code, purity id / code, HSN, tax code, rate %, pieces, gross / stone / net / fine weight, rate per gram,
metal value, value addition, making, stones, hallmarking, service charge, discount, taxable, CGST, SGST, UTGST, IGST, cess, line value);
tenders (mode, amount, bank account name, advance number, due date). **Not sent:** line cost (margin is out of scope), GSTIN, mobile.

Purchase document snapshot (`PurchaseDocumentRecordedV1`, published by Purchasing in the posting transaction of a supplier bill or a
purchase return): document id, type `Bill` / `Return`, number, supplier bill no. (bill), original bill id / number (return), date, due
date, branch, posted at, party id, display name, registration type, state code, `b2b`, inter-state flag, tax treatment, taxable, tax,
round-off, total; lines (line no, kind Metal / Jewellery / Stone / Service, description, category id / code, metal, purity id / code /
%, HSN, tax code, rate %, gross / stone / net / fine weight, amount (taxable), CGST, SGST, UTGST, IGST, cess).

### 1.3 Sales orders (C12a)

Sales adds a `snapshot_version` counter to `sales_orders` (raised by every change of a non-draft order; `Phase4_Database_Design.md` §27).
Order snapshot (`SalesOrderSnapshotV1`, published by Sales in the transaction of every change of an order that is no longer a draft –
confirmation, schedule change, advance received / adjusted / refunded, job-order status, *Mark ready*, partly invoiced, invoiced, cancel
requested / approved / rejected): order id, `snapshotVersion`, number, type, status, branch, booking date, promised date, ready at,
customer party id and display name, karigar party id and name, job-order number and status, rate option, locked rate per gram, locked
purity, locked net weight and invoiced weight (rate-fixed orders), tolerance %, estimated net weight, estimated total, advance held
(received − adjusted − refunded), lines (line no, description, category code, purity code, estimated net weight, invoiced flag).
Drafts are never sent (the order book lists confirmed orders only).

### 1.4 Stock movements, karigar metal, board rates (C12b)

- `StockMovementRecordedV1` (exists, published for every posted stock document – `StockManagement.md` §1) gains, additively per
  movement line: `MovementId` (the `stock_movements` id – the projection key), `MetalId`, `TagNumber`, `LotNumber`, `ValuationMethod`
  (`Specific` / `Average`) and, per event, `OccurredAt` of the document (already in the base event). Existing consumers ignore the new
  fields.
- `KarigarMetalEntriesRecordedV1` (new, Purchasing, in the transaction that writes `karigar_metal_ledger` rows): entry id, branch,
  karigar party id, metal id, entry date, document type / id / number, debit weight, credit weight, owed fine change, owed value change.
- `BoardRateChangedV1` (exists, published when a rate becomes active – entered without approval, derived, or approved) is consumed as it
  is. A rate waiting for approval is not in the history (it is not in force).

### 1.5 Rebuild and reconciliation of the operational data

- **Operational rebuild** (`POST /api/v1/reports/projections/operational-rebuild { reason }`, `reports.projection.rebuild`,
  company-wide scope, reason 10–500, 202 with the run id, 409 `reporting.rebuild_running`): a run of kind `OperationalRebuild` in the
  existing `rebuild_runs` table. Under the company's **exclusive operational lock** the run re-reads every feed into the live tables
  (upsert by key, stamped with the run id) and then deletes the rows the run did not see (mark and sweep). Reports keep answering
  during the run; consumers wait for the lock. Audit `reports.projection.operational-rebuilt` / `-rebuild-failed` (category `Report`).
  The operational load is the same run with kind `OperationalLoad` (not audited).
- **Reconciliation** – the Phase 3 projection reconciliation (`ReportingProjections.md` §1.5; scheduled and *Reconcile now*) also
  compares, for companies whose operational status is `Live`, the projection with `*ReportingFeed.GetTotals` of each owner:

| Kind (new) | Compared |
|---|---|
| `OperationalDocument` | per document type and branch: count, Σ taxable, Σ tax, Σ total (sales and purchase documents) |
| `OperationalOrder` | per status and branch: count, Σ advance held, Σ `snapshotVersion` |
| `OperationalStock` | per branch, location, category and purity: on-hand pieces, gross, net, fine weight and value (= Inventory *Stock → Summary*); movement count |
| `KarigarMetal` | per branch, karigar and metal: fine balance, owed fine, owed value (= `karigar_metal_balances`) |
| `BoardRate` | count and Σ rate of active rates per purity |

  Differences pass the existing grace re-check; persistent ones are stored as differences of the run (detail: record kind, key, field)
  and request the **operational re-read** of the affected record kind (a re-read of that feed, upsert only – the reference re-read
  pattern of X13 Plan 1); the next reconciliation confirms the repair; rows present only in Reporting stay reported until an operational
  rebuild removes them. An owner outage fails the run without claiming drift.
- **Status screen** (*Reporting data status*) gains an *Operational data* card (status, last load / rebuild, last operational event time)
  and the **Rebuild operational data** action (reason dialog) beside **Rebuild**.

## 2. Reports

All reports: the report gate (active company, operational status, branch scope, one read-only snapshot), `meta` (as the ledger reports,
plus `operationalDataAsOf` = newest applied operational event time), `unitIds` filter, paging `pageNumber` / `pageSize` (max 100),
row cap `Reporting:InteractiveMaxRows` (413 `report.too_large`), fixed server order, client CSV / PDF through `export-log`. Routes
under `/api/v1/reports/…` (existing gateway route).

### 2.1 Sales register (C12a) – `GET sales-register`

Parameters: `from`, `to` (document date, required, `from ≤ to`), `unitIds`, `types` (`Invoice`, `Return`; default both), `customerId`,
`mainCategoryIds`, `categoryIds` (§2.9), `level` = `document` (default) / `line`. Rows: date, number (link), type, branch, customer, `b2b`, net / fine weight,
metal value, value addition, making, stones, hallmarking, discount, taxable, CGST, SGST, UTGST, IGST, cess, round-off, total, tender
summary (mode: amount); line level adds the line fields of §1.2. Returns are shown with negative signs. Totals row for the whole range
(not only the page). Order: date, number. Equals the Sales invoice and return lists for the same filters (count, Σ taxable, Σ tax,
Σ total).

### 2.2 Purchase register (C12a) – `GET purchase-register`

As §2.1 for bills and purchase returns: supplier, supplier bill no., line kinds, weights, taxable, tax split, round-off, total; due date.
Parameters `from`, `to`, `unitIds`, `types` (`Bill`, `Return`), `partyId`, `kinds` (line kinds), `mainCategoryIds`, `categoryIds`
(§2.9; kind and category must hold on the same line), `level`.

### 2.3 GST summary (C12a) – `GET gst-summary`

Preparation for GSTR-1 / 3B (no filing file). Parameters `from`, `to`, `unitIds`, `groupBy` = `rate` (default) / `hsn` / `state`.

| Section | Content |
|---|---|
| Output tax | posted sales invoices − sales returns: per group key (rate %; HSN + rate; place-of-supply state + rate) and split **B2B / B2C** and **intra / inter-state**: taxable, CGST, SGST, UTGST, IGST, cess, document count |
| Input tax | posted supplier bills − purchase returns, same groups and splits (B2B = registered supplier) |
| Credit / debit notes | sales returns and purchase returns also listed separately (count, taxable, tax) |
| Net | output tax − input tax per tax head (information; no set-off rules) |

Rules: place of supply = the party state recorded at posting (`customer_state_code` / `party_state_code`), branch state when the party has
none (walk-in); state names from Accounting Configuration's tax regions (`TaxService.GetRegions`, read with the company's operational
load and in each reconciliation – the tax-region re-read, C12a); Σ output tax = Σ tax of the sales register for the same filters; Σ input tax = Σ tax of the purchase
register. A branch filter selects the documents of those branches (GST registrations are per branch / state).

### 2.4 Order book (C12a) – `GET order-book`

Parameters `asOf` (default today), `unitIds`, `statuses` (default the open ones: `Confirmed`, `InProduction`, `Ready`, `PartlyInvoiced`,
`CancelPending`), `karigarId`, `customerId`, `mainCategoryIds`, `categoryIds` (§2.9; orders with a line of the category), `overdueOnly`. Rows: number (link), type, status, customer, karigar, job-order number /
status, booking date, promised date, **days to promise / days overdue** (overdue = open and promised date < `asOf`), rate option,
locked rate and purity, locked weight / invoiced weight, estimated net weight, estimated total, advance held. Totals: orders, overdue
orders, Σ advance held, Σ estimated total. Order: promised date, number. Equals the Sales order list filtered to the same statuses.

### 2.5 Stock summary (C12b) – `GET stock-summary`

Parameters `asOf` (default today), `unitIds`, `locationIds`, `mainCategoryIds`, `categoryIds` (§2.9), `purityIds`, `groupBy` (`branch`,
`location`, `mainCategory`, `category`, `purity`, any order; default branch → location → category → purity), `includeZero`. Rows: group keys, pieces, gross, net, fine weight, **value**;
sub-totals per first group, grand total.

- On-hand = Σ movements up to and including `asOf` (in-movements +, out-movements −) per piece / lot and location.
- Value: pieces and `Specific` lots = Σ movement cost; `Average` lots = fine weight × the metal pool rate **as of** the date (pool rate
  = Σ cost / Σ fine weight of the metal's `Average` movements up to the date – Inventory's method, `StockManagement.md` §1.6).
- **Value columns are `null` without `inventory.cost.view`** (the system-wide cost permission, held in the token; `meta.costHidden`).
- As of today it equals Inventory *Stock → Summary* row by row (pieces, weights, value).

### 2.6 Stock ledger (C12b) – `GET stock-ledger`

Parameters `from`, `to` (business date, required), `unitIds`, `locationIds`, `mainCategoryIds`, `categoryIds` (§2.9), `purityIds`, `tag` (one piece) or `lot`,
`movementTypes`. Answer: opening (pieces, gross, net, fine, value) before `from` for the selection, rows (date, document type and number
with link, movement type, tag / lot, category, purity, from → to location, pieces ±, gross ±, net ±, fine ±, value ±, running pieces /
gross / net / fine / value), closing. Value columns `null` without `inventory.cost.view`. Order: business date, occurred at, document
number, line no. A transfer between two selected locations shows both legs; when only branch filters are given, internal moves net to
zero. Equals the piece / lot history of Inventory for one piece or lot.

### 2.7 Karigar metal balances (C12b) – `GET karigar-metal`

Parameters `asOf` (default today), `unitIds`, `partyId`, `metalIds`, `includeZero`. Rows per karigar and metal: fine balance and side
(Dr = metal with the karigar, Cr = metal we owe), owed fine, owed value, **ageing of the Dr balance** in the buckets of the setting
`reports.ageing.buckets` (FIFO: credits consume the oldest debits; age = `asOf` − entry date), oldest open issue date; totals per metal.
Row drill-down: the karigar's entries in the range (date, document, debit, credit, running balance) – the ledger drawer of Purchasing's
*Karigar metal* screen. As of today it equals `karigar_metal_balances` (fine balance, owed fine, owed value).

### 2.8 Board-rate history (C12b) – `GET board-rate-history`

Parameters `from`, `to` (rate date), `metalId` (required), `purityIds` (default every purity of the metal). Answer: per day and purity
the **rate in force at the end of the day** (last effective active rate of the day; days without a new rate carry the previous rate,
flagged `carried`), plus every rate change in the range (time, rate, source Manual / Derived, approved by name); min / max / first / last
per purity. Company-level (no branch filter). Equals Inventory's rate history for the same metal and dates.

### 2.9 Main category and subcategory filters and totals (2026-12-27)

Requested by the user; main categories: `InventoryMasters.md` §1.10. Applies to §2.1, §2.2, §2.4, §2.5 and §2.6. The GST summary (returns are
filed for the whole registration, by rate and HSN), karigar metal and board rates (by metal and purity) have no category filter.

- **Filters:** `mainCategoryIds` = every item category now below them; `categoryIds` = those categories; both = the chosen categories that
  belong to the chosen main categories. A combination without categories matches nothing, never everything.
- **`categoryTotals`** (sales register, purchase register, order book): per main category (display order, *Not grouped* last, `id` null) with
  its subcategories: lines, pieces, gross / net / fine weight, taxable, tax and total of the **lines** of the filtered set, returns negative.
  Without a filter Σ = the report's line totals (document round-off is on no line). At document level a category filter selects whole
  documents, so the document totals can be higher than the category totals. Order book: lines and estimated net weight only.
- **Stock summary:** group key `mainCategory` (the default grouping is unchanged); rows by category also name the main category.
- **Current assignment:** the main category is the one the item category has now, in reports of any date; moving a category moves its history.
- **Data:** `inventory_categories.main_category_id / _code / _name / _sort_order` and `sales_order_lines.category_id` (migration
  `OperationalMainCategories`). The feed record `InventoryCategoryRecordV1` and `SalesOrderSnapshotLine.CategoryId` gained optional fields;
  `ItemCategoryChangedV1` (assignment) and the new `MainCategoryChangedV1` (code, name, order) request the Inventory reference re-read.
- **Upgrade:** the migration requests one re-read of the reference and the orders for every loaded company. **Deploy Inventory and Sales before
  Reporting**; otherwise the re-read finds no main categories and an operational rebuild is needed.
- **Export:** the category totals follow the totals row.

## 3. Dashboard tiles (C12b)

The management dashboard (`GET /api/v1/reports/dashboard`) gains five widgets. Each equals the report it summarises and needs that
report's view key (`ManagementDashboard.md` §2.2); a widget the user may not see is `null` and named in `hiddenWidgets`.

| Widget | Content | Range | Equals | Key |
|---|---|---|---|---|
| `sales` | invoices − returns: value (total), taxable, net weight, fine weight, invoice count; sparkline per chart point | the dashboard range (§1.2 of `ManagementDashboard.md`; preset *Today* gives today's sales) | sales register totals for the same dates and branches | `reports.sales.view` |
| `boardRates` | rates in force at the end of `to` for the basis metal's purities (basis purity first), change against the previous day | point in time (`to`) | board-rate history for that day | `reports.stock.view` |
| `overdueOrders` | count of overdue open orders, Σ advance held on them, the five most overdue (number, customer, promised date, days) | current (as of today – not filtered, as *Needs attention*) | order book with `overdueOnly`, `asOf` today | `reports.sales.view` |
| `stockByKarat` | per purity: pieces, net weight, fine weight, value (`null` without `inventory.cost.view`) | current (as of `to`) | stock summary grouped by purity, as of `to` | `reports.stock.view` |
| `metalWithKarigars` | per metal: Σ Dr fine balance with karigars, Σ owed fine, oldest open issue age | current (as of `to`) | karigar metal balances totals as of `to` | `reports.purchases.view` |

Screen: a second tile row *Operations* under the financial KPI tiles (ApexCharts, theme `chartColors`, shared number formatter, table
fallback). Board rates as a compact list; stock by karat as a horizontal bar of net weight per purity with the value in the tooltip;
sales with a sparkline. Click → the report with the same parameters. Hidden or pending (`operationalDataPending`) widgets are left out
with one information line "Operational figures are being prepared".

## 4. Permissions, settings, API, screens

### 4.1 Permissions (Reporting catalogue; P3-Q9 families)

| Family | Keys | Reports |
|---|---|---|
| `sales` | `reports.sales.view`, `.export`, `.print` | Sales register, order book |
| `purchases` | `reports.purchases.view`, `.export`, `.print` | Purchase register, karigar metal balances |
| `gst` | `reports.gst.view`, `.export`, `.print` | GST summary |
| `stock` | `reports.stock.view`, `.export`, `.print` | Stock summary, stock ledger, board-rate history |

C12a registers `sales`, `purchases`, `gst` (9 keys); C12b registers `stock` (3 keys). Value columns also need `inventory.cost.view`.
System Administrator receives them automatically. Service-only keys (new, held only by `nexora-reporting`, user tokens refused):
`sales.reporting.feed`, `purchasing.reporting.feed`, `inventory.reporting.feed`; `nexora-reporting` also gains `inventory.master.view`
(CategoryLookup with a service token) and `accounts.tax.view` (`TaxService.GetRegions`, which already accepts service tokens).

### 4.2 Settings

No new business setting (karigar ageing reuses `reports.ageing.buckets`). Technical: `Reporting:Operational` – `LoadRetrySeconds` (30),
`RunPollSeconds` reuse, `MaxRebuildMinutes` (60); `Reporting:FeedPageSize` reused; Sales / Purchasing / Inventory
`ReportingFeed:MaxPageSize` (5 000).

### 4.3 API (Reporting, gateway `/api/v1/reports/{everything}`)

`GET sales-register`, `GET purchase-register`, `GET gst-summary`, `GET order-book` (C12a); `GET stock-summary`, `GET stock-ledger`,
`GET karigar-metal`, `GET karigar-metal/{partyId}/entries`, `GET board-rate-history` (C12b); `POST projections/operational-rebuild`;
`GET projections/status` gains the operational block; `GET dashboard` gains the five widgets; `GET form?report=` knows the new reports
(branches, categories, purities, locations, metals, karigars); `POST {report}/export-log` knows the new families.

Errors: 400 `report.parameter_invalid` (dates, unknown group key), 403 / `data_scope.denied`, 404 (unknown party / metal), 409
`reporting.rebuild_running`, 413 `report.too_large`, 503 `dependency_unavailable` (operational data not ready).

### 4.4 Screens (App, shared report viewer; menu group *Reports*)

| Route | Menu item (code, icon) | Highlights |
|---|---|---|
| `/reports/sales-register` | `reports.sales-register`, `ShoppingCartOutlined` | document / line level, totals row, tender summary, document link |
| `/reports/purchase-register` | `reports.purchase-register`, `ShoppingOutlined` | as above, supplier bill no. |
| `/reports/gst-summary` | `reports.gst-summary`, `PercentageOutlined` | tabs Output / Input / Notes / Net; group by rate / HSN / state; B2B / B2C and intra / inter columns |
| `/reports/order-book` | `reports.order-book`, `ScheduleOutlined` | overdue tag (red) and days, *Overdue only* switch, as-of date |
| `/reports/stock-summary` | `reports.stock-summary`, `GoldOutlined` | group-by picker, sub-totals, value hidden without cost permission |
| `/reports/stock-ledger` | `reports.stock-ledger`, `UnorderedListOutlined` | tag / lot search, opening / running / closing |
| `/reports/karigar-metal` | `reports.karigar-metal`, `TeamOutlined` | ageing columns, entries drawer |
| `/reports/board-rate-history` | `reports.board-rate-history`, `LineChartOutlined` | line chart per purity (≤ 4 series directly labelled, legend), table below |

Menu sort orders 100–170 after *Operational reconciliation* (95). Help content per screen; functions ≤ 30 lines; no new npm package;
names through `userLabel`; amounts through `formatAmount`, weights through the shared weight formatter (3 decimals).

## 5. Acceptance criteria – `OperationalReports.Tests.ps1`

| Id | Sub | Case |
|---|---|---|
| OR-00 | a / b | Schema and catalogues: Reporting tables §26 (a: documents, orders; b: stock, karigar, rates, reference), `operational_status` column, keys of the sub-checkpoint and the service-only keys registered, `nexora-reporting` client keys, menu items with routes and permissions, protos answer only service tokens (user token → `PermissionDenied`) |
| OR-01 | a | Load: Reporting stopped; a fresh company posts an invoice, a return, a bill, a purchase return and confirms an order; Reporting started → first report request answers 503, then the company becomes operational `Live` and the four reports show the documents; no event lost or doubled |
| OR-02 | a | Sales register: the client invoice (SI-CALC-01: taxable 1,78,315.20, CGST / SGST 2,674.73, total 1,83,664.66) with two tenders, an inter-state invoice (IGST) and a sales return – document and line rows, weights, components, tax split per line (Σ lines = header), tenders, return negative, totals row; equal to the Sales lists for the same filters |
| OR-03 | a | Purchase register: bill with Metal, Jewellery and Service lines and a purchase return; supplier bill no.; totals equal to the Purchasing lists; no GSTIN in the answer |
| OR-04 | a | GST summary: output by rate / HSN / state with B2B / B2C and intra / inter split; credit notes; input from bills − returns; Σ output tax = Σ sales-register tax, Σ input tax = Σ purchase-register tax |
| OR-05 | a | Order book: rate-fixed order with locked rate and weight, unfixed order, karigar and job order; advance held after an advance; `asOf` after the promised date → overdue with days; `overdueOnly`; equal to the Sales order list |
| OR-06 | a | Order changes follow: schedule change, *Mark ready*, partly invoiced, invoiced (leaves the open book), cancel requested / approved; projection version = Sales `snapshot_version` |
| OR-07 | a | Idempotency and order: a recorded snapshot re-delivered (harness, new event id) changes nothing; an older order snapshot after a newer one is ignored |
| OR-08 | a / b | Permissions and scope: each report 403 without its view key; export-log 403 without `.export` / `.print`, audited when allowed; branch user sees B1 only, foreign `unitIds` 403 `data_scope.denied`; no GSTIN, PAN or mobile value in any projection table or answer (pattern scan) |
| OR-09 | a / b | Reconciliation and repair: a projected document total changed by test SQL → `OperationalDocument` drift → re-read repairs, next run Matched; a fabricated projection row → reported until an operational rebuild removes it; rebuild audited, reports answer during it, 409 while running |
| OR-10 | a / b | Outage (outage tests): Sales (a) / Inventory (b) stopped → loaded companies keep answering; a new company stays `Loading` with 503 and loads after the restart; reconciliation `Failed` without drift |
| OR-11 | b | Stock ledger: receipt, tagging, transfer, sale, sales return, adjustment, melt – opening, rows, running and closing weights / values equal the Inventory piece and lot histories; filters by location, category, purity, tag |
| OR-12 | b | Stock summary as of today equals Inventory *Stock → Summary* row by row (pieces, gross, net, fine, value) with specific pieces and an average pool; as of yesterday excludes today's movements; value `null` without `inventory.cost.view` |
| OR-13 | b | Karigar metal balances: issue, job receipt with owed metal, return, fine-gold settlement – fine balance, owed fine / value equal Purchasing balances; FIFO ageing in the configured buckets; entries drawer equals the Purchasing ledger |
| OR-14 | b | Board-rate history: entered, derived and approved rates appear, a pending rate does not; end-of-day rate and carried days; equal to the Inventory history |
| OR-15 | b | Inventory reference: a new category and location used by a movement before Reporting knows them → names after the re-read; `ItemCategoryChangedV1` renames |
| OR-19 | – | Main category / subcategory filters and totals (§2.9) on the five reports, stock by main category, form names, rename and move follow |
| OR-16 | b | Dashboard tiles: `sales` = sales-register totals for the range and branches; `boardRates` = history at `to`; `overdueOrders` = order book overdue; `stockByKarat` = stock summary by purity; `metalWithKarigars` = karigar totals; each hidden without its key (`hiddenWidgets`), value `null` without cost permission, branch scope; operational data pending → tiles absent, financial widgets unchanged |
| OR-17 | b | Operational reconciliation kinds `OperationalStock`, `KarigarMetal`, `BoardRate`: drift by test SQL, re-read repair, Matched |

## 6. As-built notes

### 6.1 C12a (written at G3-C12a, 2026-12-25)

Deviations from §1–§4 and the task plan, each within the approved E-C12 changes:

1. **One feed contract.** The three planned feed protos are one shared `nexora.operations.v1.ReportingFeed` (`ListRecords` by kind with paging or ids, `GetTotals`), implemented by Sales (kinds `SalesDocuments`, `SalesOrders`) and Purchasing (`PurchaseDocuments`). A record's `json` is the camelCase JSON of the same versioned event the owner publishes, built by the same code (`ReportingFeedJson`).
2. **Snapshot publishing.** Sales and Purchasing publish the snapshot events from a unit-of-work decorator that reads the change tracker at commit, so every path that posts a document or changes a confirmed order publishes in the same transaction.
3. **Order rate locks** are a child table `sales_order_rate_locks` (one row per purity: rate, locked net weight, invoiced weight, tolerance) instead of single columns on `sales_orders`; the header keeps the sums.
4. **Place of supply (R22)** is recorded on the invoice at posting: new column `sales_invoices.place_of_supply` (migration `InvoicePlaceOfSupply`) = the customer's state, else the branch's own GST registration state (`TaxService.GetRegistration`, walk-in). A return carries its invoice's. No back-fill (posted invoices are immutable): an invoice posted before the column falls back to its customer's state, so an older walk-in invoice stays without a state (GST summary row without a state). The CGST / SGST or IGST decision and the place of supply read the same registration (`TaxResolutionSteps.RegistrationAsync`, nearest unit up the chain, in force on the invoice date). Without a registration in force a walk-in invoice cannot be previewed, saved or posted (422 `tax.registration_missing`; an approved invoice returns to Draft with the reason) – OR-04b.
5. **Run indexes.** `ux_rebuild_runs_running` is limited to the ledger kinds; a second unique index `ux_rebuild_runs_operational_running` allows one running operational run per company, so a ledger rebuild and an operational load can run side by side.
6. **Resync** of operational records requested by the reconciliation runs in `ProjectionRunWorker` (not the reference sync worker), which avoids a lock-order deadlock with the company row. Resync kinds: `SalesDocuments`, `SalesOrders`, `PurchaseDocuments`, `TaxRegions` (markers `op:<kind>` on the reconciliation run).
7. `ReportFormDto` gained an optional `categories` list (sales / purchases / GST families) for the category filter.
8. The ledger status' `lastRebuild` shows ledger kinds only; the rebuild-runs list shows every kind; `ProjectionStatusDto.operational` carries the operational state and its last run.
9. **Test seam** `Reporting:Testing:OperationalLoadPauseSeconds` (Development only, 0–600, refused elsewhere) holds an operational load or rebuild before its sweep (OR-01, OR-09).
10. **App:** the screens use the shared report service (`reportService.run`, `export-log`); the operational rebuild call is in `projectionService` (no separate `operationalReportService.ts`). Menu icons reuse registered icons (`ShoppingCartOutlined`, `ShopOutlined`, `PercentageOutlined`, `CalendarOutlined`).
11. **GrpcProbe** command `opfeed <token-file> <org> <address> <kind> <page-size>` (records, ids, totals, other organisation, unknown kind, anonymous).

### 6.2 C12b (written at G3-C12b, 2026-12-25)

Deviations from §1–§4 and the task plan, each within the approved E-C12 changes:

1. **Inventory reference through the feed.** Metals, purities, categories and locations come from four more `ReportingFeed` kinds on Inventory (`Metals`, `Purities`, `Categories`, `Locations`; resync kind `InventoryReference` re-reads all four). Reporting holds `inventory.reporting.feed` only; `inventory.master.view` was not added to the `nexora-reporting` client.
2. **Movement attributes.** A movement's category, purity and metal are those of its piece or lot (Inventory movements do not carry them). `StockMovementLine` gained optional trailing fields `MovementId`, `MetalId`, `TagNumber`, `LotNumber`, `ValuationMethod`, `UnitId`, `OccurredAt` (additive, V1 kept).
3. **Approver.** `BoardRateChangedV1` gained an optional `ApprovedBy` (the approver's user id). Reporting stores the id and shows the name (`IUserNameResolver`); ids are never shown.
4. **Owed fine** is not stored per entry (no `owed_fine_change` column). It is derived per branch as Σ max(−balance, 0), the same rule as Purchasing's `karigar_metal_balances`, so the metal held for one branch and the metal owed by another are not netted.
5. **One feed record per document** (stock document, karigar document), the same grain as the events.
6. **Upserts** use `ON CONFLICT DO UPDATE` (not `DO NOTHING`), so a re-read repairs a drifted row (OR-17). Board rates keep the newest `last_event_at`.
7. **Unknown references.** A movement that names a category, purity, metal or location Reporting does not know, and every `ItemCategoryChangedV1`, request an `InventoryReference` re-read (the category change is applied first, newest wins).
8. **A leg's branch** is the branch of its location (a transfer between branches counts at the location that holds the stock); the movement's own unit is the fallback.
9. **Stock summary grouping** keys are `branch`, `location`, `category`, `purity` (default all four, in that order); sub-totals follow the first grouping.
10. **Dashboard basis metal** for `boardRates` is the first metal by code with an active basis purity and rates.
11. **Reconciliation** compares N value fields per key (`CompareKindAsync` generalised): `OperationalStock` (key branch / location / category / purity; pieces, gross, net, fine, value, plus the movement count), `KarigarMetal` (branch / party / metal; entries, fine balance, owed fine, owed value), `BoardRate` (purity; count, Σ rate).
12. **Board-rate statistics.** Min / max / first / last are taken over the rate changes of the range (several changes a day count); a range without a change uses the end-of-day series (the carried rate).
13. **Karigar Dr total** (report totals and the dashboard's `metalWithKarigars`) is Σ per branch of the open debits (= max(balance, 0) per branch), like owed fine – never the netted party balance.
14. **App.** The stock ledger menu icon is `SwapOutlined` (`UnorderedListOutlined` is not registered). The board-rate chart shows at most three purities (the three validated series colours; the table lists every purity). The karigar entries drawer covers the company's current financial year (`form.years`). The dashboard *Operations* row sits below the financial widgets; status labels gained the three difference kinds.
15. **Closed suites** (E-C12-12 b): RP-01 key list + `reports.stock.export` / `.print` / `.view`; Dashboard DB-05 hidden widgets + the five operational widgets (the suite's users hold no sales / stock / purchases key – the financial widgets are unchanged); `InventoryTestKit` inventory keys 23 → 24 (`inventory.reporting.feed`). OR-01 (C12a part): the board rate and the pieces are entered while Reporting is stopped – stock movements and board rates are operational events since C12b and would start the company's load before the documents; the 503 / lazy-load check is unchanged.

## CLAUDE **Important**
- Show the execution task plan (`Phase4_C12_Task_Plan.md`) before changing existing code; changes outside C12 need their own approval (E-C12-1..14)
- Reporting reads only and never reads another service's database; GSTIN, PAN, mobile and KYC values never reach Reporting (OP-R4)
- Every report and tile equals its source screen and the report it summarises (OP-R12, X11); never compute a figure with other rules
- No unit tests (CLAUDE.md §8); runtime suite `OperationalReports.Tests.ps1` OR-.. including outage cases

---

© 2026 NEXORA. All rights reserved.
