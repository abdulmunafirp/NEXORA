# Phase 4 – Operational Modules (Jewellery Retail and Manufacturing): Implementation Plan

| Item | Value |
|---|---|
| Phase | 4 – Customer / Supplier master → Inventory → Purchasing → Sales (`NEXORA_Implementation_Plan.md` §9 Phase 4), adapted to the client's business: a **gold jewellery retailer that also makes custom pieces through karigars** (job-work goldsmiths) |
| Status | **Decisions accepted 2026-12-14** (all proposed defaults P4-Q1..Q26; user: "approved default recommendation") · sprint plan `docs/sprints/Phase4_Overview.md` · Sprint 17 sprint files (`PartyMaster.md`, `TaxConfiguration.md`) written 2026-12-14, **awaiting review** · refinements R1–R3 in §19 |
| Sources | `docs/requirements/BaseWorkflow.md` §2.2, §3.1–3.3, §5, §6, §8 · `NEXORA_Implementation_Plan.md` §1 (D1–D12), §4, §7, §8, §9 (Phase 4), §12 · `Phase2B_Implementation_Plan.md` (parties, open items, allocations, accounting events, `MappingResolver`) · `Phase3_Implementation_Plan.md` (Reporting, Notification, Document) · **client screens `docs/Customer/`**: `NewOrder.png`, `SalesInvoice.png`, `SuppliersBill.png`, `SuppliersPayment.png` · `CLAUDE.md` |
| Decisions applied (final) | **D1** forms login + JWT · **D2** organisations in User Administration · **D4** gRPC only between services (no replicas) · **D5** Reporting = separate PostgreSQL projections · **D7** local development without Docker (Docker work deferred) · **D8** Ant Design + Tailwind · **D10** `numeric(19,4)` money, `numeric(19,8)` rates · **D11** gapless numbering per company + document type + financial year · **D12** no unit tests; runtime suites only · Phase 1 / 2A / 2B / 3 conventions unchanged |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Goal and scope

Give the business its day-to-day operations on top of the finished accounting platform:

- maintain **customers, suppliers and karigars** in one master,
- hold **jewellery stock** by piece (tag, gross / net / stone weight, karat, HUID) and **bullion / metal** by weight and purity,
- maintain **daily board rates** per metal and karat,
- book **custom orders** with a fixed or open gold rate, an assigned karigar and a booking advance,
- run **karigar job work** (issue metal, receive finished pieces, wastage allowance, settle in money or in fine-gold weight),
- post **supplier bills** and **supplier payments** (money or fine-gold weight) with allocation to bills,
- post **sales invoices** at the counter (board rate by karat, wastage, making charges, stones, hallmarking, GST, tenders).

Every operational document stays in its own service and database. Accounting happens **only** through accounting
events posted by the Accounting Engine (master plan §7.1 "Engine independence"). Operational documents never write GL.

### 1.1 What the client screens tell us (`docs/Customer/`)

| Screen | Fields and behaviour | Consequence for the design |
|---|---|---|
| **New order** | Customer, order type (*Custom Order*), booking date, promised delivery, **assigned karigar**; **gold rate option Rate-Fixed (lock today's 22K rate ₹13,260/g) or Unfixed (rate on delivery)**; items: description, category (Necklaces), karat (22K), est. gross / net wt (g), making ₹/g (default 650), wastage % (default 8), stone details, est. stone value, design ref (`YOA-D-…`), design photo upload; **booking advance** (mode, amount, "Suggested 25%"); notes | Sales order with rate lock, per-category pricing defaults, design master, Document attachments, `CUSTOMER_ADVANCE_RECEIVED` (exists), job-work order to the karigar |
| **New sale invoice** | Customer (*Walk-in Customer · Retail*), invoice date, **payment** (Card); lines: item, category, karat, gross g, net g, **rate ₹/g (defaults to today's board rate by karat, can be overridden)**, wastage %, making ₹/g, stones ₹, **HUID ₹**, line value; summary: metal value (net g and **fine g**), wastage / value addition, making charges, stones, hallmarking, taxable value, **CGST + SGST (3 % split, intra-state)**, invoice total; *Post invoice* | Price engine (§7.2), board rates, tax resolution by place of supply, walk-in customer, tenders, perpetual-inventory cost of sale, revenue split by component |
| **New supplier bill** | Supplier / karigar, supplier bill no., bill date, **GST % (default by category – "confirm with accountant")**, scanned bill attachment; lines: description, category (*Fine Gold / Bullion*), gross g, **purity %** (99.9), **fine g** (computed), amount ₹; hint "24K board rate today ₹14,462/g"; bill total with GST; *Post bill* | Purchase bill with metal lines by weight and purity, tax code by category, attachment through the Document service, stock receipt into Inventory |
| **Supplier payment** | "Settle in money, or in pure fine gold weight for job-work dues"; supplier with outstanding; date; **settlement Money / Fine gold weight**; pay from (bank account), mode; bill grid: bill no. (`PB/26-27/0076`), supplier ref (`RGP-202611-183`), due, outstanding, **early discount**, allocate, *Allocate all*; paying total | Payment with allocation to the bills' open items (Phase 2B allocations), early-payment discount, **metal (fine-weight) settlement** against the karigar's metal account, financial-year-based numbering `PB/26-27/nnnn` |

**Worked check of the invoice screen (used as test case SI-CALC-01):** 12.400 g net 22K (purity 91.6 % → **11.358 g fine**),
rate ₹13,260/g → metal **₹1,64,424.00**; wastage 5 % of metal → **₹8,221.20**; making ₹450 × 12.4 g → **₹5,580.00**;
hallmarking ₹45 × 2 lines → **₹90.00**; taxable **₹1,78,315.20**; CGST 1.5 % = 2,674.728 → **₹2,674.73**, SGST the same;
total **₹1,83,664.66**. The formulas in §7.2 give exactly these figures.

**Finding from the screen:** the second, empty line (no item, no weight) still adds ₹45 hallmarking to the total.
Phase 4 rule: a jewellery line needs an item (tag or description) and a net weight > 0; empty lines are dropped before saving.
Hallmarking is charged per **hallmarked piece**, not per line.

### 1.2 In scope (work packages)

| WP | Work package | Service |
|---|---|---|
| 4.1 | **Party master:** customers (incl. a walk-in customer per branch), suppliers, karigars (supplier type *Job worker*), contacts, addresses, GSTIN / PAN, state (place of supply), credit terms and limit, KYC fields; migration of the Phase 2B Engine parties | **Party (new)** + Accounting Engine (parties become a projection) |
| 4.2 | **Inventory foundation:** metals, purities / karats, item categories with pricing and tax defaults, designs (`YOA-D-…`), warehouses and locations (showroom, safe, counter, *karigar* job-work locations), units of weight | **Inventory (new)** |
| 4.3 | **Board rates:** daily rate per metal and karat, rate history, effective time, approval of rate changes, `RateService` gRPC | Inventory |
| 4.4 | **Stock:** tagged pieces (tag no. / barcode, gross / net / stone weight, karat, HUID, cost), metal lots (bullion, old gold, scrap by weight and purity → fine weight), receipts, issues, transfers, adjustments, melting / refining, reservations, valuation, stock ledger | Inventory |
| 4.5 | **Purchasing:** supplier bills (bullion, finished jewellery, stones, job-work charges), purchase returns (debit notes), supplier advances, supplier payments in **money** with allocation and early discount | **Purchasing (new)** |
| 4.6 | **Karigar job work:** job orders from custom orders, metal issue to the karigar, receipt of finished pieces (weights, wastage allowance, making charges), **karigar metal account** (fine-weight ledger), **fine-gold settlement** | Purchasing + Inventory |
| 4.7 | **Sales orders:** custom orders (rate-fixed / unfixed), estimate, booking advance, design attachments, karigar assignment, delivery tracking, cancellation and advance refund | **Sales (new)** |
| 4.8 | **Sales invoices:** counter invoice from tagged stock or from an order, board-rate pricing with override permission, wastage / making / stones / hallmarking, GST by place of supply, discounts, tenders (cash, card, UPI, bank, credit, split), advance adjustment, print | Sales |
| 4.9 | **Sales returns** (credit notes) and **customer receipts** for credit sales | Sales |
| 4.10 | **Tax configuration (GST):** tax codes and rates (CGST / SGST / IGST split), HSN / SAC per item category, place-of-supply rule, effective dates, `TaxService` gRPC | Accounting Configuration |
| 4.11 | **Accounting events and mappings:** new / versioned events (§8), mapping roles (inventory, COGS, tax, card clearing, metal payable), seed mappings for the jewellery chart | Accounting Configuration + Accounting Engine |
| 4.12 | **Operational reports:** stock summary and stock ledger (pieces, gross / net / fine weight, value), sales and purchase registers, GST summary (output / input by rate and HSN), order book and overdue deliveries, karigar metal balances, board-rate history; dashboard tiles | Reporting + App |
| 4.13 | **Frontend:** menus *Masters*, *Inventory*, *Purchasing*, *Sales*; the four client screens, plus lists, drawers, print layouts and help | App |

### 1.3 Not in scope (later phases or backlog)

| Item | When |
|---|---|
| Old-gold exchange / unregistered (URD) purchase from customers on the invoice | Proposed for Phase 4 (P4-Q20); otherwise the backlog |
| GST e-invoicing (IRN / QR), e-way bills, GSTR-1 / 3B filing files, TCS / TDS on purchases | Later (Phase 4 gives the GST summary report as preparation) |
| Purchase requisitions, quotations (sales estimates as documents), delivery notes as separate documents | Later (the order and the invoice cover the client's flow) |
| Silver / platinum / diamond certificate grading as separate products (the metal / purity model already supports more metals) | Data configuration, no code |
| Loyalty schemes, gold saving schemes (monthly instalment plans), gift vouchers | Later |
| Barcode / RFID printers and scanners (Phase 4 supports keyboard-wedge barcode input and prints tag labels as PDF) | Later |
| In-house manufacturing (BOM, work centres), payroll | Phase 5 |
| Multi-currency, intercompany, consolidation | Phase 5 |
| Docker / Compose / CI entries for the new services (deferred with the rest of the Docker work, D7) | – |

---

## 2. Entry conditions

- Phase 3 C1–C9 and C11 are closed; **C12** (`Phase3Exit.Tests.ps1`, `Phase3_Reporting_Services.md`, close-out) must be
  confirmed done before Phase 4 C1 starts, or explicitly deferred by the user. C10 (background exports) stays in the backlog.
- The Phase 2B accounting-event pipeline (`MappingResolver`, posting exceptions, reprocess, reconciliation) and the
  allocations model are the integration point for every Phase 4 document. No change to the posting rules is needed;
  Phase 4 adds events, components and mapping roles (§8).
- The Document service (Phase 3 C9) provides attachments: design photos, scanned supplier bills, KYC copies.
- **Proposal (P4-Q26):** approve this plan, then write `Phase4_Overview.md` and the sprint files sprint by sprint, then
  `Phase4_Database_Design.md`, then start code on the user's go-ahead (same practice as Phases 2A–3).

---

## 3. Services, databases, ports

Four **new** services, each cloned from the Sample template (Clean Architecture with 4 projects, outbox / inbox, retry + DLQ,
migrations and seed at start-up, health, OpenAPI, OpenTelemetry, Dockerfile – Docker checks deferred):

| Service | Path | HTTP / gRPC | Database / schema | Gateway upstream paths |
|---|---|---|---|---|
| **Party** | `Api/src/Services/Party` | 7211 / 7212 | `nexora_party` / `party` | `/api/v1/parties/{everything}` |
| **Inventory** | `Api/src/Services/Inventory` | 7221 / 7222 | `nexora_inventory` / `inventory` | `/api/v1/inventory/{everything}` |
| **Purchasing** | `Api/src/Services/Purchasing` | 7231 / 7232 | `nexora_purchasing` / `purchasing` | `/api/v1/purchasing/{everything}` |
| **Sales** | `Api/src/Services/Sales` | 7241 / 7242 | `nexora_sales` / `sales` | `/api/v1/sales/{everything}` |

Changed services: **Accounting Configuration** (tax codes, new events and mapping roles), **Accounting Engine** (parties
become a projection, new event handlers, allocation by document reference), **Reporting** (operational projections),
**Workflow** (new approvable document types), **User Administration** (permission catalogue registration only – automatic).

`tools/local-dev/setup-postgres.ps1` creates the four databases (idempotent); `configure-secrets.ps1` gains the service-client
secrets (`nexora-party`, `nexora-inventory`, `nexora-purchasing`, `nexora-sales`); `start-all.bat` / `stop-all.bat`, the
gateway `ocelot*.json` and the runtime kit learn the new ports. Ports, connection strings and limits come from configuration
– none hardcoded.

### 3.1 Service interactions

```
 App ──▶ Gateway :7000 ──▶ Party / Inventory / Purchasing / Sales (REST, user JWT)

 Party ── PartyCreatedV1 / UpdatedV1 / StatusChangedV1 ─────────────▶ Accounting Engine (sub-ledger projection), Sales, Purchasing, Reporting
 Sales, Purchasing ── PartyLookup.Get / Search (gRPC) ──────────────▶ Party              (credit limit, state, GSTIN at save)

 Sales, Purchasing ── RateService.GetRate / LockRate (gRPC) ────────▶ Inventory          (board rate by metal + karat + time)
 Sales ── StockService.Reserve / Release / GetPieces (gRPC) ────────▶ Inventory          (tags on a draft invoice / order)
 Sales, Purchasing ── TaxService.Resolve (gRPC) ────────────────────▶ Accounting Config  (tax code, rates, CGST/SGST vs IGST)

 Sales ── SalesInvoicePostedV1, SalesReturnPostedV1 (operational) ──▶ Inventory          (issue / return the pieces → cost of sale)
 Purchasing ── PurchaseBillPostedV1, JobWorkReceiptPostedV1,
               MetalSettlementPostedV1 (operational) ────────────────▶ Inventory          (receive lots / pieces, karigar location moves)

 Sales ── SALES_INVOICE_POSTED v2, CUSTOMER_ADVANCE_RECEIVED,
          CUSTOMER_RECEIPT_RECEIVED, SALES_RETURN_POSTED ───────────▶ Accounting Engine  (accounting events, §8)
 Purchasing ── PURCHASE_BILL_POSTED v2, SUPPLIER_PAYMENT_MADE,
               SUPPLIER_ADVANCE_PAID, PURCHASE_RETURN_POSTED,
               METAL_SETTLEMENT_POSTED ──────────────────────────────▶ Accounting Engine
 Inventory ── STOCK_ISSUED_FOR_SALE (COGS), STOCK_ADJUSTMENT_POSTED,
              METAL_LOSS_POSTED ─────────────────────────────────────▶ Accounting Engine
 Engine ── AccountingPostingCompletedV1 / FailedV1 ──────────────────▶ Sales, Purchasing, Inventory (store the journal reference)

 Sales, Purchasing ── ApprovalRequestedV1 ──────────────────────────▶ Workflow ── ApprovalCompleted / RejectedV1 ──▶ back
 App ── upload ──▶ Document ── DocumentOwner.CheckAccess (gRPC) ────▶ Sales / Purchasing / Party (new owners)
 All four ── domain events ─────────────────────────────────────────▶ Reporting (operational projections, §11)
```

Phase 2A rules stay: gRPC with deadlines and retries. An unavailable dependency answers **503 `dependency_unavailable`**
and changes nothing. Messages are retried and never lost. Every service validates the JWT itself and enforces
`[HasPermission]` and data scopes.

---

## 4. Party Service (WP 4.1)

### 4.1 Entities (outline – details in `PartyMaster.md`)

| Table | Key columns | Rules |
|---|---|---|
| `parties` | id (UUID v7, **same id as the Engine party**), organization_id (company), party_kind (Customer / Supplier / Both), supplier_type (Trade / Bullion dealer / **Job worker (karigar)** / Service), code, name, display name, category (Retail / Wholesale / Corporate …), status, is_walk_in | Code unique per company (case-insensitive); one walk-in customer per branch (seeded on branch creation, cannot be deactivated or given credit) |
| tax columns on `parties` (DB-1) | GSTIN, PAN, registration type (Registered / Unregistered / Composition / Consumer), **state code** (place of supply) | GSTIN format + checksum validated; state code taken from GSTIN when present; PAN / GSTIN masked in lists (Phase 2B §4.7 masking) |
| `party_addresses`, `party_contacts` | Shared address model (Phase 2B) | One billing address required for registered parties |
| `party_terms` | credit days, credit limit, default payment mode, early-discount terms (% within n days) | Credit limit checked by Sales at save (warn / block per setting, P4-Q6) |
| `party_kyc` | ID type, number (masked), document id (Document service), verified by / at | Required on invoices above the KYC threshold setting (P4-Q18) |
| `party_branch_access` | party, unit | Optional restriction of a party to branches (data scope) |

### 4.2 Migration of the Phase 2B parties (P4-Q1)

1. C1 migration copies every Engine party (`parties`, addresses, tax ids) into `nexora_party` through the Engine's existing
   `LedgerFeed.GetParties` gRPC. Ids are kept, so open items, journals and Reporting stay valid.
2. Then the direction flips: **Party owns the master**; the Engine's `parties` table becomes a **sub-ledger projection**
   fed by the new full-state event `PartySnapshotV1` (versioned, out-of-order safe – refinement R1, §19). Party also
   publishes the existing `PartyCreatedV1 / UpdatedV1 / StatusChangedV1` (same contracts, now from Party), so Reporting
   needs no change. The Engine's party create / edit endpoints answer `410 party.moved` and the App's *Customers and suppliers* screen
   moves to *Masters*.
3. The Engine still refuses a party line for an unknown or inactive party (`party.unknown`). Posting exceptions created by a
   projection lag are reprocessed automatically when the party event arrives (existing reprocess).

### 4.3 API and gRPC

`GET/POST/PUT /api/v1/parties[/{id}]`, `/status`, `/tax-id/reveal`, `/kyc`, `/export`, `GET /parties/lookup?q=&kind=`
(type-ahead for the screens), `GET /parties/{id}/summary` (outstanding money and metal balance – read through the Engine and
Purchasing gRPC). gRPC `PartyLookup.Get / Search / GetMany` (service and user tokens).

---

## 5. Inventory Service (WP 4.2–4.4)

### 5.1 Reference data

| Table | Key columns | Notes |
|---|---|---|
| `metals` | code (XAU gold, XAG silver, XPT platinum), name, weight unit (g), active | Seeded: gold, silver |
| `purities` | metal, code (24K / 22K / 18K / 14K / 999 / 995 / 925), **purity %** (`numeric(7,4)`: 99.9000, 91.6000, 75.0000, 58.5000), is_rate_basis | Seeded per metal; *22K = 91.6 %* gives the screen's 11.358 g fine |
| `item_categories` | code, name (Necklaces, Chains, Rings, Bangles, Earrings, **Fine Gold / Bullion**, Old Gold, Stones …), kind (**Jewellery** – tracked by piece / **Metal** – tracked by weight and purity / **Stone** / **Service**), default metal and purity, **default making ₹/g, default wastage %**, default hallmarking charge, HSN code, tax code, inventory account role key | The making 650 ₹/g and wastage 8 % defaults on the order screen come from here; values per company, not hardcoded |
| `designs` | code (`YOA-D-nnnnn`, numbering format from Configuration), name, category, image document ids, est. weight range, default making / wastage | Design ref on order lines; photo through the Document service |
| `warehouses`, `locations` | unit (branch), code, name, type (**Showroom / Counter / Safe / Karigar (job-work) / In-transit / Melting**), party_id for Karigar locations | One karigar location per job-worker party, created when Purchasing first issues metal (or on demand) |

### 5.2 Board rates (WP 4.3, P4-Q4)

- `board_rates`: company, metal, purity, rate per gram (`numeric(19,4)`), **effective from** (date + time), source (Manual /
  Derived), entered by, approved by (optional workflow), status.
- One **rate-basis purity** per metal (24K / 999). Other purities are **derived** (`rate × purity % / basis purity %`,
  rounded to the setting `inventory.rate.rounding` – default 1 ₹) unless entered explicitly. The screens show 24K
  ₹14,462 and 22K ₹13,260, which is exactly the derived value (14,462 × 91.6 / 99.9 = 13,260.45 → ₹13,260). An explicit
  entry overrides the derived rate for that day.
- `RateService.GetRate(company, metal, purity, at)` returns the rate in force at a time; `LockRate(…)` returns a
  **rate lock** id (rate, time, purity) stored by Sales on a rate-fixed order. Locks are immutable.
- Sales refuses to price a line when no rate is in force for the day (`rate.missing`). The screen then links to *Board rates*.
- Rate changes are audited (`AuditRecordedV1`, category `Configuration`) and published (`BoardRateChangedV1`) for Reporting and
  for the screens' "today's rate" hint.

### 5.3 Stock model

| Table | Key columns | Rules |
|---|---|---|
| `stock_pieces` (tagged jewellery) | id, company, **tag no.** (gapless per branch, also the barcode), category, design, description, metal, purity, **gross wt, stone wt, net wt** (`numeric(12,3)` g), **fine wt** (computed = net × purity %), stone details, **HUID** (6 alphanumeric, unique per company), hallmark date, location, status (**InStock / Reserved / OnApproval / Sold / Returned / Melted / WithKarigar**), **cost** (metal + making + stones + hallmarking), source document | HUID required before sale for categories flagged `hallmark_required` (setting, P4-Q17); net = gross − stone; status changes only through movements |
| `metal_lots` (weight-tracked) | id, company, category (Bullion / Old gold / Scrap / Findings), metal, purity, gross wt, **fine wt**, location, cost, open fine wt, status | Lots are consumed by fine weight; lots of the same metal + purity + location can be merged |
| `stock_movements` (append-only ledger) | id, company, type (**Receipt, Issue-Sale, Return-Sale, Return-Purchase, Transfer, Adjustment, JobWork-Issue, JobWork-Receipt, Melt, Refine, Settlement-Issue**), piece or lot, from / to location, gross / net / fine wt, quantity, cost value, source service / document / event id | No update / delete (trigger, as GL); corrections by a reversing movement |
| `stock_reservations` | piece, owner (sales invoice / order draft), expires at | A piece can be on one draft only; expiry setting `inventory.reservation.minutes` (default 30) for counter drafts, none for orders |
| `item_costs` / valuation | weighted-average cost **per fine gram** per company + metal (P4-Q5) | Metal lots and the metal part of pieces from melting use the average; tagged pieces keep **specific cost** |

### 5.4 Valuation and GL impact (P4-Q5, P4-Q8)

- **Tagged pieces:** specific identification – cost = purchase cost, or (job work) metal issued at average cost + wastage
  allowance + making charges + stones + hallmarking.
- **Metal (bullion, old gold):** weighted-average cost per **fine gram** per metal, recomputed on each receipt.
- **Who posts what to GL (avoid double posting):**
  - a stock receipt **with** a commercial document (supplier bill, job-work receipt, sales return) is valued and posted by
    that document's accounting event;
  - Inventory posts only the movements **without** one: **cost of sale** (`STOCK_ISSUED_FOR_SALE`: Dr COGS, Cr Inventory
    at cost), **adjustments** (Dr / Cr Inventory vs Stock adjustment), **melting / refining loss**
    (`METAL_LOSS_POSTED`), and **transfers between inventory accounts** (e.g. *Stock with job workers*) when the account
    roles differ.
- Cost of sale follows the invoice: Inventory consumes `SalesInvoicePostedV1`, issues the reserved pieces in one transaction
  and publishes `STOCK_ISSUED_FOR_SALE` with the invoice reference. A missing piece (should not happen, it was reserved) is a
  posting exception, not a lost message.

### 5.5 Operations, API

Receipts (manual for opening stock and tag creation), **tagging** (convert a metal lot or a job-work receipt into tagged
pieces with weights and HUID), transfers (branch to branch through *In-transit*, with receive confirmation), adjustments
(approval through Workflow above a weight / value threshold), **melting** (pieces or old gold → metal lot of a measured
purity; loss posted), stock count (count sheet by location, variance → adjustment), tag label print (PDF).

`/api/v1/inventory/metals|purities|categories|designs|warehouses|locations|board-rates|pieces|lots|movements|transfers|adjustments|melts|counts`,
`GET /inventory/pieces/by-tag/{tag}` (barcode input on the invoice screen), `/inventory/stock-summary`.
gRPC: `RateService`, `StockService.Reserve / Release / GetPieces / GetLots`, `CategoryLookup`.

---

## 6. Purchasing Service (WP 4.5, 4.6)

### 6.1 Supplier bill (screen *New supplier bill*)

| Field / table | Rule |
|---|---|
| Header: supplier / karigar, **supplier bill no.** (unique per supplier + financial year), bill date, due date (from terms), branch, place of supply, **tax code** (default from the line category: *"Default by category – confirm with accountant"* – shown as a hint, editable with permission `purchasing.bill.override-tax`), **scanned bill** (Document attachment, required by setting), notes | Our number `PB/{FY}/{seq}` (e.g. `PB/26-27/0076`) assigned **at posting**, gapless per company + type + financial year (D11); draft shows a temporary reference |
| Lines (`purchase_bill_lines`) | kind **Metal** (category Fine Gold / Bullion: gross g, **purity %**, **fine g = gross × purity**, amount), **Jewellery** (pieces with weights → tagged on receipt), **Stone**, **Job-work charges** (SAC, making ₹/g × weight), **Other / expense** |
| Amount help | `24K board rate today` hint and a *Use board rate* button: amount = fine g × basis rate; the amount stays editable (dealers quote their own rate) |
| Totals | taxable = Σ lines; tax by `TaxService.Resolve` (CGST + SGST when supplier state = company state, otherwise IGST); round-off per setting; **Bill total (GST x %: …)** as on the screen |
| Lifecycle | Draft → Submitted → (Approval if a Workflow rule applies, e.g. amount > limit) → **Posted** → Cancelled-by-return only; posted bills are immutable (same rule as journals) |
| On posting (one transaction + outbox) | number, `PurchaseBillPostedV1` (Inventory receives lots / pieces into the chosen location), `PURCHASE_BILL_POSTED` v2 accounting event (§8) → Engine creates the payable open item with the bill number as document ref |

### 6.2 Supplier payment (screen *Supplier payment*)

- Header: supplier, date, **settlement = Money | Fine gold weight**, pay-from (bank / cash account from the Engine's bank
  accounts, Phase 2B), mode (Bank transfer / Cheque / Cash / UPI), instrument no. / date.
- **Money:** the grid lists the supplier's **open bills** (read from the Engine's open items through gRPC `OpenItems.ListForParty`
  – our number, supplier ref, due date, outstanding), **early discount** (proposed from party terms when paid within the
  discount days; editable with `purchasing.payment.discount`), allocate amount, *Allocate all* (oldest due first).
  Unallocated money becomes a **supplier advance** (Phase 2B rule P2B-Q5). The *Paying* total is Σ allocations + advance.
- Posting publishes `SUPPLIER_PAYMENT_MADE` with the allocations **by document ref**. The Engine posts the payment journal
  and applies the allocations **in the same posting transaction** (existing `VoucherAllocation` logic, now driven by
  the event). An outstanding amount changed by another posting since the screen loaded → `409 allocation.exceeds_open`
  → posting exception, and the payment is shown as *Accounting failed* on the screen with a *Retry* link.
- Cash payments above the setting `purchasing.payment.cash-limit` are refused or warned (P4-Q19 – the legal limit is
  configured, not hardcoded).
- **Fine gold weight:** see 6.3.

### 6.3 Karigar job work and metal account (WP 4.6, P4-Q7, P4-Q8)

```
Sales order (custom) ──▶ Job order (karigar, design, est. weights, promised date)
        │                       │
        │                       ├─ Metal issue: lot (fine wt) ──▶ Inventory: lot → karigar location    karigar metal a/c  Dr fine wt
        │                       │
        │                       ├─ Job-work receipt: piece(s) gross / net / stone wt, purity, HUID, 
        │                       │    wastage allowance % (from order / category), making ₹/g, stones
        │                       │    ─▶ Inventory: tagged piece(s) InStock / Reserved-for-order          karigar metal a/c  Cr fine wt (net × purity + wastage)
        │                       │    ─▶ job-work bill (making + stones + GST) → payable (money)
        │                       │
        │                       └─ Metal balance: Dr = karigar holds our metal; Cr = we owe the karigar metal
        ▼
  Supplier payment, settlement "Fine gold weight": issue fine metal (bullion lot) to the karigar ──▶ karigar metal a/c Dr fine wt
```

- **Karigar metal account** (`karigar_metal_ledger`): append-only fine-weight ledger per karigar + metal (debit = metal with
  the karigar, credit = metal owed to the karigar). The balance is shown in the supplier drop-down next to the money balance
  (screen: *Ratnam Gems & Pearls · ₹8,28,267*).
- **Wastage allowance** is agreed per job order (default from the category). Actual weight loss above the allowance is
  charged to the karigar (debit stays on the metal account). It is not an expense.
- **GL treatment (P4-Q8 – approved 2026-12-20):**
  - metal at the karigar stays **our inventory** in a *Stock with job workers* account (transfer at average cost; no profit);
  - consumption (net fine wt + allowed wastage) moves into the finished piece's cost;
  - a **credit** metal balance (karigar used own metal) is a liability *Metal payable – job workers*, valued at the
    **board rate on the receipt date** (`JOBWORK_METAL_RECEIVED`: Dr Inventory, Cr Metal payable);
  - **fine-gold settlement** (`METAL_SETTLEMENT_POSTED`): Dr Metal payable (at its carrying value), Cr Inventory (bullion at
    average cost), difference → *Metal gain / loss*. Settlement weight ≤ open credit metal balance unless permission
    `purchasing.metal.over-settle`.
- Job-work charges are billed in money through the supplier bill (§6.1, line kind *Job-work charges*), so the money and metal
  balances stay separate and each is settled in its own unit.

### 6.4 Purchase returns and advances

Purchase return (debit note) against a posted bill: lines / weights returned, Inventory issues the lots or pieces, accounting
`PURCHASE_RETURN_POSTED` (credit open item allocated to the bill when it is still open). Supplier advances through the
payment with no bill allocation (`SUPPLIER_ADVANCE_PAID`, existing event).

### 6.5 API

`/api/v1/purchasing/bills|returns|payments|job-orders|metal-issues|job-receipts|metal-settlements`, `/purchasing/karigars/{id}/metal-ledger`,
`/purchasing/form/*` option endpoints under each screen's view permission. gRPC `MetalAccount.GetBalance` (Party summary,
Reporting backfill).

---

## 7. Sales Service (WP 4.7–4.9)

### 7.1 Sales order (screen *New order*)

| Field | Rule |
|---|---|
| Order type | **Custom Order** (made by a karigar), **Stock Reservation** (hold tagged pieces against an advance), **Repair / Alteration** (customer's own piece; service charges only) (P4-Q10) |
| Customer | Party lookup; the walk-in customer is **not** allowed on orders (an order needs a contactable customer) |
| Booking date, promised delivery | delivery ≥ booking; overdue orders appear on the order book and as a dashboard tile |
| Assigned karigar | Supplier of type Job worker; creates the **job order** in Purchasing on confirmation (event `SalesOrderConfirmedV1`) |
| **Gold rate option** | **Rate-Fixed:** `RateService.LockRate` at booking; the screen shows *"22K rate on 07 Dec 2026: ₹13,260/g — will be locked for this order"*. **Unfixed:** rate of the delivery / invoice date. Whether the lock covers the full delivered weight or only the estimate plus a tolerance is P4-Q9 (default: estimated net wt + `sales.order.rate-lock-tolerance-percent` 10 %, excess at the invoice-date rate) |
| Item lines | description, category, karat, est. gross / net wt, making ₹/g and wastage % (defaults from the category, editable with `sales.order.override-pricing`), stone details, est. stone value, design ref, design photo (Document service, owner = order line) |
| Estimate | per line: est. net × rate × (1 + wastage %) + est. net × making + est. stones; + tax → **estimated total** shown live |
| Booking advance | checkbox, mode (Cash / Card / UPI / Bank transfer / Cheque), bank / cash account, amount; **"Suggested x %"** = `sales.order.suggested-advance-percent` (default 25) of the estimated total. Posting the advance publishes `CUSTOMER_ADVANCE_RECEIVED` (existing event) → advance open item in the Engine with the order number as reference. No GST on advances for goods (P4-Q15 – confirm with the accountant) |
| Lifecycle | Draft → **Confirmed** (number `SO/{FY}/{seq}`, rate lock, job order) → In Production → Ready (job-work receipt linked) → **Invoiced** (fully / partly) → Closed; Cancelled (with **advance refund or forfeit** per policy, permission `sales.order.cancel`, audited) |

### 7.2 Price engine (shared by order estimate, invoice and return)

For a jewellery line (all amounts rounded to 2 decimals per component, `MidpointRounding.AwayFromZero`; weights 3 decimals):

```
fine_wt        = net_wt × purity %                                   (display: "12.400 g net · 11.358 g fine")
metal_value    = net_wt × rate_per_g                                 (rate = lock | override | board rate of karat at invoice time)
value_addition = metal_value × wastage %                             ("Wastage / value addition")
making         = net_wt × making_per_g      (or a fixed amount / % of metal – category setting, P4-Q11)
stones         = stone value entered / from the piece
hallmarking    = hallmark charge per hallmarked piece (category default, e.g. 45)
line_value     = metal_value + value_addition + making + stones + hallmarking
taxable        = Σ line_value − discount
tax            = TaxService.Resolve(tax code of lines, company state, place of supply)
                 intra-state: CGST = SGST = taxable × rate / 2 (each rounded) · inter-state: IGST = taxable × rate
total          = taxable + tax (+ round-off to the rupee when sales.invoice.round-off = true; off on the client screen)
```

Discounts: on making charges (common practice) or on the total, limited by `sales.invoice.max-discount-percent` per role;
above the limit the invoice goes through Workflow approval (`sales.invoice.discount-approval`).

### 7.3 Sales invoice (screen *New sale invoice*)

| Field | Rule |
|---|---|
| Customer | Default **Walk-in Customer · Retail** of the user's branch; name / mobile captured on the invoice for walk-ins; PAN / KYC required above `sales.kyc.threshold-amount` (P4-Q18) |
| Lines | **Scan or type a tag** → piece reserved (`StockService.Reserve`) and line filled from the piece (category, karat, gross / net wt, stones, HUID); a line can also come from a ready **order** line (order's rate lock and pricing) |
| Rate | *"Rates default to today's board rate by karat and can be overridden per line"* – override needs `sales.invoice.override-rate`; overrides below the board rate by more than `sales.invoice.rate-override-tolerance-percent` need approval; every override is audited |
| HUID | the **HUID number** of the piece is printed on the invoice; sale of a hallmark-required category without HUID is refused (`piece.huid_missing`) |
| Tenders (payment) | Cash / Card / UPI / Bank transfer / Cheque / **Credit** / **Advance adjustment** (the customer's open advances, e.g. the order's booking advance) / **Split** (several tenders). Σ tenders = invoice total, except Credit, which leaves an open item. Card and UPI go to clearing accounts (account role `CardClearing`, `UpiClearing`) |
| Posting (one transaction + outbox) | number `SI/{branch}/{FY}/{seq}` (format from Configuration), piece reservations become *pending issue*, `SalesInvoicePostedV1` (→ Inventory issues the pieces → COGS), **one** accounting event `SALES_INVOICE_POSTED` v2 with components and tenders (§8, P4-Q12) |
| Print | GST tax invoice PDF (PDFMake, `pdf-settings.json` `exports.sales-invoice`): company GSTIN, customer GSTIN / state, HSN, per-line weights, purity, HUID, rate, components, CGST / SGST / IGST, amount in words, logo from `docs/reference` (D9) |

### 7.4 Sales return, customer receipt

- **Sales return (credit note)** against a posted invoice: pieces return to stock at their original cost (`Return-Sale`
  movement); refund by tender or as a credit open item; accounting `SALES_RETURN_POSTED`. Return window
  `sales.return.max-days`; return value at the invoice price (no re-pricing).
- **Customer receipt** for credit sales: allocation to open invoices (same model as the supplier payment); accounting
  `CUSTOMER_RECEIPT_RECEIVED` with allocations by document ref.

### 7.5 API

`/api/v1/sales/orders|invoices|returns|receipts`, `/orders/{id}/confirm|cancel|advance`, `/invoices/{id}/post|print`,
`/sales/price/preview` (server-side price engine for the live summary – the browser never computes the posted figures),
`/sales/form/*` option endpoints.

---

## 8. Accounting integration (WP 4.10, 4.11)

### 8.1 Tax configuration (Accounting Configuration, P4-Q14)

`tax_codes` (code, name, total rate, components CGST / SGST / IGST / Cess with rates, effective from / to), `hsn_codes`
(code, description, default tax code), category → HSN mapping kept in Inventory (`item_categories.hsn_code`). Seeded
examples, **to be confirmed by the client's accountant** (shown as data, never hardcoded): `GST3` (jewellery / bullion 3 %),
`GST5` (job-work services 5 %), `GST0` / `EXEMPT`. `TaxService.Resolve(company, taxCode, supplyState, date)` →
`{ components[], interState }`. The seller's state comes from the **tax registration** of the company or branch
(`tax_registrations` in Accounting Configuration – refinement R2, §19), not from a new organisation field.

### 8.2 Events (catalogue `Events/accounting-events.json`, versioned – contracts rule §8)

| Event (code, version) | Publisher | Components (amount) | Typical mapping (configurable per company) |
|---|---|---|---|
| `SALES_INVOICE_POSTED` **v2** | Sales | MetalValue, ValueAddition, MakingCharges, StoneValue, HallmarkCharges, Discount, CGST, SGST, UTGST, IGST, Cess, RoundOff, Gross; **tenders**: Cash, Card, Upi, Bank, AdvanceAdjusted | Dr PartyControl Gross; Cr Sales – metal / making / stones (or one revenue account); Cr Output CGST / SGST / IGST; tenders: Dr Cash / CardClearing / UpiClearing / Bank, Cr PartyControl – settled in the same journal; AdvanceAdjusted allocates the advance open item |
| `CUSTOMER_ADVANCE_RECEIVED` v1 (exists) | Sales | Amount | Dr Bank / Cash, Cr PartyControl (advance open item, ref = order no.) |
| `CUSTOMER_RECEIPT_RECEIVED` (new) | Sales | Amount, Discount + allocations by document ref | Dr Bank / Cash, Cr PartyControl, allocations applied at posting |
| `SALES_RETURN_POSTED` (new) | Sales | mirror of v2 components | Credit note |
| `STOCK_ISSUED_FOR_SALE` (new) | Inventory | Cost by inventory role | Dr Cost of goods sold, Cr Inventory (by category / metal) |
| `PURCHASE_BILL_POSTED` **v2** (replaces `PURCHASE_INVOICE_POSTED` v1 for Purchasing; v1 stays consumable) | Purchasing | MetalValue, JewelleryValue, StoneValue, JobWorkCharges, OtherExpense, CGST, SGST, UTGST, IGST, Cess, RoundOff, Gross | Dr Inventory (by category role) / Expense, Dr Input CGST / SGST / IGST, Cr PartyControl Gross |
| `SUPPLIER_PAYMENT_MADE` (new) | Purchasing | Amount, EarlyDiscount + allocations by document ref | Dr PartyControl, Cr Bank; Dr PartyControl, Cr Discount received |
| `SUPPLIER_ADVANCE_PAID` v1 (exists) | Purchasing | Amount | unchanged |
| `PURCHASE_RETURN_POSTED` (new) | Purchasing | mirror of v2 | Debit note |
| `JOBWORK_METAL_RECEIVED` (new) | Purchasing | MetalValue | Dr Inventory, Cr Metal payable – job workers |
| `METAL_SETTLEMENT_POSTED` (new) | Purchasing | CarryingValue, InventoryCost, GainLoss | Dr Metal payable, Cr Inventory, Dr / Cr Metal gain / loss |
| `STOCK_ADJUSTMENT_POSTED`, `METAL_LOSS_POSTED`, `STOCK_TRANSFERRED_BETWEEN_ROLES` (new) | Inventory | Value | Inventory vs Stock adjustment / Melting loss / Stock with job workers |

New **mapping dimensions**: item category, metal, purity, tax code (exists in the plan), payment method (exists), branch
(exists). New **account roles**: `InventoryByCategory`, `CardClearing`, `UpiClearing`, `MetalPayable`. Seeded mapping set
**"Jewellery retail (Ind AS)"** that a company can apply in one step (mapping simulate tool from Phase 2B shows the journal).

### 8.3 Engine changes

1. **Allocation by document ref in events** (supplier payment, customer receipt, invoice tenders, advance adjustment): resolved
   to open items **inside the posting transaction** (row locks in id order, P2B C5 logic). Unknown or insufficient open item →
   posting exception `allocation.target_missing` / `allocation.exceeds_open`, reprocessable.
2. **Ordering:** an invoice and its settlement are **one event**, so the Engine never sees a receipt before the invoice (P4-Q12).
   COGS from Inventory is independent of the revenue journal and can arrive in either order.
3. Party projection (§4.2). `OpenItems.ListForParty` gRPC (user token, permission `accounts.party.view` or the calling
   screen's permission through the service token) for the payment screens.
4. `AccountingPostingCompletedV1 / FailedV1` are consumed by Sales / Purchasing / Inventory. Each document shows its
   accounting status (Pending / Posted with journal no. / Failed with reason) and a link to the journal.
5. **Reconciliation** (Phase 2B job, extended): every posted Sales / Purchasing / Inventory document has a journal; Σ stock
   value in Inventory = Inventory control accounts per category role; karigar metal payable (money) = Metal payable account.

---

## 9. Workflow, permissions, data scope

### 9.1 Approval rules (existing Workflow service; new document types)

| Document type | Typical rule (configured, not coded) |
|---|---|
| `purchasing.bill` | amount > limit, or tax code overridden |
| `purchasing.payment` | amount > limit; settlement in fine gold weight always |
| `inventory.adjustment`, `inventory.melt` | weight or value over threshold |
| `sales.invoice` | discount over the role limit, rate override beyond tolerance, credit sale over credit limit (setting Approve) |
| `sales.order.cancel` | advance forfeit or refund |
| `inventory.board-rate` | optional second-person approval of the day's rate (P4-Q4) |

Segregation of duties (`RequireIndependentApprover`) applies as in Phase 2A.

### 9.2 Permissions (registered at start-up through `PermissionCatalogRegisteredV1`)

| Service | Keys |
|---|---|
| Party | `parties.customer.view|create|edit|deactivate|export`, `parties.supplier.view|create|edit|deactivate|export`, `parties.taxid.reveal`, `parties.kyc.view|edit` |
| Inventory | `inventory.master.view|configure` (metals, purities, categories, designs, warehouses), `inventory.rate.view|configure|approve`, `inventory.stock.view|export`, `inventory.receipt.create`, `inventory.tag.create|print`, `inventory.transfer.create|receive`, `inventory.adjustment.create|post`, `inventory.melt.create|post`, `inventory.count.manage`, `inventory.cost.view` (cost hidden from counter staff) |
| Purchasing | `purchasing.bill.view|create|edit|submit|post|cancel|export|print`, `purchasing.bill.override-tax`, `purchasing.payment.view|create|post|discount|export`, `purchasing.return.*`, `purchasing.jobwork.view|create|issue|receive`, `purchasing.metal.view|settle|over-settle` |
| Sales | `sales.order.view|create|edit|confirm|cancel|export|print`, `sales.order.override-pricing`, `sales.invoice.view|create|post|export|print`, `sales.invoice.override-rate`, `sales.invoice.discount`, `sales.invoice.credit`, `sales.return.*`, `sales.receipt.*` |
| Accounting Configuration | `accounts.tax.view|configure`, `accounts.tax.resolve` (service-token) |
| Reporting | `reports.inventory.view|export|print`, `reports.sales.view|export|print`, `reports.purchasing.view|export|print`, `reports.gst.view|export` |

Suggested seed roles (data, editable): *Counter Sales*, *Showroom Manager*, *Purchase Officer*, *Inventory Controller*,
*Accountant*. System Administrator receives every key automatically.

### 9.3 Data scope and sensitive data

Documents, stock and locations carry `unit_id` (branch); branch-scoped users see and sell only their branch's stock;
transfers are visible to both branches. Parties are company-level (optional branch restriction §4.1). GSTIN / PAN / KYC
numbers and **cost / margin** are masked unless the user holds the reveal / `inventory.cost.view` permission.

---

## 10. Cross-cutting rules

- **Precision:** money `numeric(19,4)` (D10), shown with 2 decimals; weights `numeric(12,3)` g (milligram); purity
  `numeric(7,4)` %; rates per gram `numeric(19,4)`. Display uses the company locale (en-IN gives `₹1,83,664.66`) – no
  hardcoded currency or locale.
- **Numbering:** every posted document number is gapless per company + document type (+ branch where the format contains it)
  + financial year, assigned at posting (D11). Formats such as `PB/{FY:yy-yy}/{seq:4}` come from the Configuration service.
- **Immutability:** posted bills, invoices, payments, returns, stock movements and metal-ledger rows cannot be updated or
  deleted (repository + DB trigger, the 2A rule). Corrections only by return / reversal documents.
- **Idempotency:** every consumer uses the inbox + `processed_events`; every accounting event carries `SourceEventId` (exit X4).
- **Configuration settings (catalogue, per company):** `sales.order.suggested-advance-percent` (25),
  `sales.order.rate-lock-tolerance-percent` (10), `sales.invoice.round-off` (false), `sales.invoice.max-discount-percent`,
  `sales.invoice.rate-override-tolerance-percent`, `sales.kyc.threshold-amount`, `sales.cash.limit-amount`,
  `sales.credit-limit.mode` (Warn / Block / Approve), `sales.return.max-days`, `purchasing.payment.cash-limit`,
  `purchasing.bill.attachment-required` (true), `inventory.reservation.minutes` (30), `inventory.rate.rounding` (1),
  `inventory.huid.required-categories`. Legal limits are **settings with documented defaults to be confirmed by the client**.
- **Audit:** create / post / cancel / override / approval / rate change / tax override / KYC reveal → `AuditRecordedV1`.
- **Availability:** Inventory down → invoices cannot reserve pieces (503) but posted documents still flow (queued);
  Accounting Configuration down → tax resolution fails with 503 at save, accounting events wait in the queue (master plan
  §12, D4); Engine down → documents post, accounting status *Pending*.

---

## 11. Reporting (WP 4.12)

New projections in `nexora_reporting` fed by the four services' events (same consumer, idempotency, rebuild and
reconciliation pattern as Phase 3):

| Report | Content |
|---|---|
| Stock summary | by branch / location / category / karat: pieces, gross / net / fine weight, value (cost hidden without `inventory.cost.view`) |
| Stock ledger | movements per piece / lot / location with running weights |
| Sales register, purchase register | documents with weights, components, tax, tenders; drill-down to the document and its journal |
| **GST summary** | output and input tax by rate, HSN and state (B2B / B2C split) – preparation for GSTR-1 / 3B (no filing file, §1.3) |
| Order book | open custom orders, promised vs today (overdue flag), advance held, rate locked, karigar |
| Karigar metal balances | fine weight per karigar and metal, ageing of metal issued |
| Board-rate history | rate per day, metal and karat (chart) |
| Dashboard tiles (existing dashboard) | today's sales (value, weight), today's board rate, overdue orders, stock by karat, metal with karigars |

Reconciliation: stock projection value = Inventory valuation = GL Inventory accounts (exit X6).

---

## 12. Frontend (App)

New menus (menu seed, both `routes.json`, route config, icons from `@ant-design/icons`, help per screen):

| Route | Screen | Highlights |
|---|---|---|
| `/masters/customers`, `/masters/suppliers` | Customers; Suppliers and karigars | Replaces `/accounts/parties`; drawer form (tax, addresses, terms, KYC), money and metal balance, ledger |
| `/inventory/board-rates` | Board rates | Today's grid by metal × karat, derive from basis, history chart |
| `/inventory/categories`, `/inventory/designs`, `/inventory/locations` | Masters | Pricing defaults (making, wastage, hallmarking), HSN / tax code |
| `/inventory/stock`, `/inventory/pieces/{tag}` | Stock | Pieces and lots, filters by karat / category / location, tag print, piece history |
| `/inventory/transfers`, `/inventory/adjustments`, `/inventory/melting`, `/inventory/counts` | Stock operations | |
| `/purchasing/bills` | Supplier bills | **"New supplier bill" drawer = client screen** (purity → fine g, board-rate hint, attachment, GST default by category) |
| `/purchasing/payments` | Supplier payments | **Client screen:** Money / Fine-gold-weight toggle, open-bill grid, early discount, *Allocate all*, paying total |
| `/purchasing/job-orders`, `/purchasing/karigar-metal` | Job work | Issue / receive, metal ledger |
| `/sales/orders` | Orders | **"New order" drawer = client screen** (rate-fixed / unfixed with locked-rate text, item cards, design upload, advance with suggested %) |
| `/sales/invoices` | Sales invoices | **"New sale invoice" = client screen**: barcode / tag input, line grid, live summary from `/sales/price/preview`, tenders, *Post invoice*, print |
| `/sales/returns`, `/sales/receipts` | Returns, receipts | |
| `/reports/stock-*`, `/reports/sales-register`, `/reports/purchase-register`, `/reports/gst-summary`, `/reports/order-book`, `/reports/karigar-metal` | Reports | Shared report viewer (Phase 3) |

Screen rules: totals shown in the browser come from the server preview endpoint (no client-side financial truth); posting
buttons are shown only with the permission; keyboard-first grids (Tab / Enter add line, barcode input focuses the next line);
modals as on the client screens (title, ×, *Cancel* / primary action bottom-right).

---

## 13. Sprints and checkpoints

Each checkpoint follows the established procedure (snapshot `YOA-pre-P4-Cn-*` → change → full build Release + Debug 0/0 →
frontend typecheck / lint / build / rule check → complete runtime suite with outage tests → checkpoint log → user review
G1 / G3). Numbering restarts at C1. Sprints continue after Phase 3 (Sprint 16).

| Sprint | Checkpoint | Content | Runtime suite |
|---|---|---|---|
| **17** | C1 | Party service skeleton, party master, walk-in customers, GSTIN / PAN validation, migration from the Engine, Engine party projection, `PartyLookup` gRPC, *Masters* screens | `Parties4.Tests.ps1` PM-.. |
| | C2 | Tax configuration in Accounting Configuration (tax codes, HSN, `TaxService`), company GSTIN / state on organisations | `Tax.Tests.ps1` TX-.. |
| **18** | C3 | Inventory skeleton: metals, purities, categories (pricing / tax defaults), designs, warehouses / locations; board rates + `RateService` (get / lock / derive) | `InventoryMasters`, `BoardRates` |
| | C4 | Stock: pieces, lots, movements (append-only), receipts, tagging, HUID, reservations, transfers, adjustments, valuation; `STOCK_ADJUSTMENT_POSTED`; stock screens | `Stock.Tests.ps1` ST-.. |
| **19** | C5 | Purchasing skeleton, supplier bills (metal / jewellery / stone / job-work lines, tax, attachment, approval, posting), `PURCHASE_BILL_POSTED` v2, Inventory receipt from the bill; *New supplier bill* screen | `PurchaseBills` PB-.. |
| | C6 | Supplier payments (money, allocations by document ref, early discount, advance), Engine allocation-by-ref + `OpenItems.ListForParty`, purchase returns; *Supplier payment* screen (money) | `SupplierPayments` SP-.. |
| **20** | C7 | Karigar job work: job orders, metal issue, job-work receipt → tagged pieces, karigar metal ledger, `JOBWORK_METAL_RECEIVED`, **fine-gold settlement** (`METAL_SETTLEMENT_POSTED`), melting / metal loss | `JobWork` JW-.., `MetalSettlement` MS-.. |
| **21** | C8 | Sales skeleton, price engine + preview endpoint (test SI-CALC-01 from the client screen), sales orders (rate-fixed / unfixed, estimate, advance, design photos, job order to Purchasing, cancel / refund); *New order* screen | `SalesOrders` SO-.. |
| **22** | C9 | Sales invoices (tag reservation, order lines, rate override, HUID rule, tenders, advance adjustment, approval rules), `SALES_INVOICE_POSTED` v2 + Engine tender settlement, `STOCK_ISSUED_FOR_SALE`; *New sale invoice* screen + GST invoice print | `SalesInvoices` SI-.. |
| | C10 | Sales returns, customer receipts, credit limit, KYC / cash-limit rules | `SalesReturns` SR-.., `CustomerReceipts` CR-.. |
| **23** | C11 | Seed mapping set "Jewellery retail (Ind AS)", reconciliation extension (documents ↔ journals, stock ↔ GL, metal payable), dashboard tiles | `Phase4Recon` RC-.. |
| | C12 | Reporting projections and reports (§11), GST summary | `OperationalReports` OR-.. |
| **24** | C13 | `Phase4Exit.Tests.ps1`, `Phase4_Operational_Services.md`, `Local_Development_Setup.md` (new services, ports, databases, secrets), close-out | P4-EX |
| (optional) | C14 | Old-gold exchange on the invoice, if P4-Q20 = include | `OldGold` OG-.. |

---

## 14. Exit criteria → evidence

| # | Criterion | Evidence |
|---|---|---|
| X1 | The client's invoice example prices to **₹1,83,664.66** (metal 1,64,424.00, wastage 8,221.20, making 5,580.00, hallmarking 90.00, CGST / SGST 2,674.73 each); inter-state supply gives IGST instead | P4-EX-01 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X2 | A rate-fixed order invoiced after a board-rate change uses the locked rate (within the tolerance); an unfixed order uses the invoice-date rate | P4-EX-02 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X3 | A tagged piece cannot be sold twice (reservation), cannot be sold without HUID when required, and its cost appears as COGS exactly once | P4-EX-03 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X4 | Each operational document produces exactly one journal even when its event is delivered 3 times; a missing mapping gives a reprocessable posting exception | P4-EX-04 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X5 | A supplier payment allocating to two bills with an early discount settles both open items in the payment's journal; an over-allocation is refused | P4-EX-05 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X6 | Inventory valuation = GL Inventory control accounts by category role; karigar metal payable (money) = Metal payable account; party open items = control accounts | P4-EX-06 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X7 | Job work: metal issued − (net fine received + allowed wastage) = karigar metal balance; settlement in fine-gold weight reduces it and posts gain / loss | P4-EX-07 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X8 | Booking advance received on an order is adjusted on the invoice; the order's advance open item is fully allocated | P4-EX-08 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X9 | Every endpoint enforces its permission; branch users see only their branch's stock and documents; cost and tax ids are masked without permission | P4-EX-09 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X10 | Posted operational documents and stock movements cannot be updated or deleted, even with direct SQL from the app role | P4-EX-10 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |
| X11 | Migrated parties keep their ids; Phase 2B / 3 suites (open items, ageing, party statements) still pass | P4-EX-11 – passed 2026-12-26 (`Phase4Exit` 12/12; complete suite 797/797) |

---

## 15. Decisions (**proposed defaults accepted 2026-12-14** – user: "approved default recommendation")

| # | Question | Proposed default | Alternative |
|---|---|---|---|
| P4-Q1 | Where do customers / suppliers / karigars live? | **New Party service owns the master**; Engine parties become a projection with the same ids (master plan §9 "planned migration step") | Keep parties in the Engine and extend them (fewer services, but the Engine becomes an operational master) |
| P4-Q2 | Service split | **Party, Inventory, Purchasing, Sales** (job work inside Purchasing) | Job work as its own service; or one "Commerce" service (fewer services, weaker boundaries) |
| P4-Q3 | Where do board rates live? | **Inventory** (`RateService`), because purchase and sale both use them | Configuration service; Sales service |
| P4-Q4 | Rate entry | Daily manual entry of the basis purity (24K / 999), other karats derived unless entered; optional second-person approval (Workflow) | External rate feed (later) |
| P4-Q5 | Valuation | **Specific cost** for tagged pieces; **weighted average per fine gram** for metal lots | FIFO for metal; market (board-rate) revaluation at period end |
| P4-Q6 | Credit limit | Setting Warn / Block / Approve (default **Warn**) | Always block |
| P4-Q7 | Karigar metal tracking | **Fine-weight metal ledger per karigar and metal** in Purchasing; karigar locations in Inventory | Track only money (no metal account) |
| P4-Q8 | GL treatment of metal with / owed to karigars | **Approved 2026-12-20 (user: "P4-Q8 approved"):** metal at karigar = our inventory (*Stock with job workers*); metal owed = *Metal payable* at receipt-date board rate; settlement gain / loss | Memo-only metal ledger (no GL until settlement) |
| P4-Q9 | Rate-lock coverage | Estimated net weight + **10 %** tolerance at the locked rate; excess at the invoice-date rate | Full delivered weight at the locked rate |
| P4-Q10 | Order types | **Custom Order, Stock Reservation, Repair / Alteration** | Custom Order only |
| P4-Q11 | Making-charge basis | Per gram (screens), with per-category option fixed amount or % of metal value | Per gram only |
| P4-Q12 | Invoice settlement and accounting | **One `SALES_INVOICE_POSTED` v2 event carrying components and tenders**; the Engine posts invoice + settlement in one journal and applies advance allocations in the same transaction (no ordering problem) | Separate invoice and receipt events (needs ordering / retry rules) |
| P4-Q13 | Revenue split | Separate components (metal / making / stones / hallmarking), mapped by default to one *Sales – jewellery* account; the client can split later without code | One NetAmount component |
| P4-Q14 | Tax configuration owner | **Accounting Configuration** (`tax_codes`, `TaxService`); category → HSN in Inventory | Separate Tax service |
| P4-Q15 | GST on advances | **No GST on advances for goods**; on job-work service advances per tax code (accountant to confirm) | Tax every advance |
| P4-Q16 | Walk-in customer | One seeded *Walk-in Customer · Retail* per branch; name / mobile captured on the invoice | Require a customer record for every sale |
| P4-Q17 | HUID rule | Required before sale for categories listed in `inventory.huid.required-categories` (gold jewellery by default); unique per company; 6 alphanumeric | Optional everywhere |
| P4-Q18 | KYC / cash limits | Configurable thresholds (`sales.kyc.threshold-amount`, `sales.cash.limit-amount`, `purchasing.payment.cash-limit`), defaults to be confirmed by the client | Hardcoded legal limits (refused – CLAUDE.md "no hardcoded configuration") |
| P4-Q19 | Over-limit behaviour | Cash over the limit is **refused**; KYC missing is **refused**; both audited | Warn only |
| P4-Q20 | Old-gold exchange | **Included 2026-12-26 (G3-C13) → C14**; was: optional C14 (line type "Old gold" on the invoice → metal lot, deducted from the total) | Backlog |
| P4-Q21 | Barcode / tags | Tag no. = barcode (Code 128) printed as a PDF label; keyboard-wedge scanner input | RFID / label printer integration |
| P4-Q22 | Purchase orders / GRN | **Not in Phase 4**: the supplier bill is the receipt document (client flow); GRN later | Full PO → GRN → bill |
| P4-Q23 | Numbering formats | `SO/{FY}/{seq}`, `SI/{branch}/{FY}/{seq}`, `PB/{FY}/{seq}`, `PP/{FY}/{seq}`, `JO/{FY}/{seq}`, FY in `yy-yy` (from the financial year, e.g. `26-27`) | Per-branch sequences everywhere |
| P4-Q24 | New services, ports, databases | Party 7211 / 7212 `nexora_party`; Inventory 7221 / 7222 `nexora_inventory`; Purchasing 7231 / 7232 `nexora_purchasing`; Sales 7241 / 7242 `nexora_sales` | – |
| P4-Q25 | Browser checklist | **None** (Phase 2 / 3 practice); runtime suites + exit suite | `docs/phase4_chk.md` at the end |
| P4-Q26 | Start | Approve this plan → `Phase4_Overview.md` and sprint files sprint by sprint → `Phase4_Database_Design.md` → code on the user's go-ahead | Start C1 straight after this plan |

---

## 16. Sprint specification files to write

| WP | Sprint file |
|---|---|
| overview | `Phase4_Overview.md` (sprint order, conventions, decisions, suites) |
| 4.1 | `PartyMaster.md` |
| 4.10 | `TaxConfiguration.md` |
| 4.2, 4.3 | `InventoryMasters.md`, `BoardRates.md` |
| 4.4 | `StockManagement.md` |
| 4.5 | `SupplierBills.md`, `SupplierPayments.md` |
| 4.6 | `KarigarJobWork.md` |
| 4.7 | `SalesOrders.md` |
| 4.8, 4.9 | `SalesInvoices.md`, `SalesReturnsAndReceipts.md` |
| 4.11 | `OperationalAccountingEvents.md` |
| 4.12 | `OperationalReports.md` |
| (optional) | `OldGoldExchange.md` |

---

## 17. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Jewellery accounting rules (metal payable, wastage, GST on job work) differ from the client's practice | Every treatment is a mapping or setting; P4-Q8 / Q13 / Q15 confirmed with the client's accountant **before** C5 / C7 / C9 |
| Board rate missing or wrong at the counter | Invoice refuses pricing without a rate; rate approval option; every override audited with tolerance |
| Double sale of a piece across counters / branches | Reservation in Inventory (row lock), piece status machine, X3 |
| Revenue and COGS posted by different services drift | Reconciliation (§8.3), X6; COGS idempotent by invoice id |
| Party migration breaks 2B / 3 data | Same ids, events with the old names, X11, snapshot before C1 |
| Four new services stretch the team | Service template, shared BuildingBlocks, Purchasing hosts job work, PO / GRN deferred |
| Legal thresholds (cash, KYC, HUID) change | Settings with effective values, no code change |
| Metal weights rounded inconsistently | One price engine on the server, fixed precision (§10), SI-CALC tests from the client screen |

---

## 18. Effort (estimate)

~16 weeks (Sprints 17–24) for the reference squad; 13 checkpoints (+ optional C14). Docker / Compose / CI entries for the
new services stay deferred (D7).

## 19. Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| – | 2026-12-14 | Plan drafted from the master plan §9 Phase 4 and the client screens in `docs/Customer/` |
| – | 2026-12-14 | **P4-Q1..Q26 accepted as proposed.** Master plan §4, §8, §9, §14 updated; `Phase4_Overview.md`, `PartyMaster.md`, `TaxConfiguration.md` written – awaiting review |
| – | 2026-12-14 | **Sprint 17 files approved** (`PartyMaster.md`, `TaxConfiguration.md`). `Phase4_Database_Design.md` Sprint 17 part written – `nexora_party`, Engine party projection (`snapshot_version`, `party_master_modes`), tax tables in `acctcfg`; deviations DB-1 (tax columns on `parties`, applied to the sprint file), DB-2, DB-3 – awaiting review |
| C1 | 2026-12-14 | Database design approved. **C1 execution task plan written** (`Phase4_C1_Task_Plan.md`): decisions K1–K12, cross-service changes E-C1-1..8, test matrix PM-00..PM-16 – **awaiting G1-C1** |
| C1 | 2026-12-14 | **Code complete – awaiting G3-C1.** Snapshot `YOA-pre-P4-C1-20261214-120046.zip`. Party service (4 projects, `nexora_party`, ports 7211/7212, migration `Initial`); Accounting Configuration tax regions (`TaxRegions`, `TaxService` gRPC, `GET /api/v1/accounts/tax/regions`, `accounts.tax.view`); Engine projection and switch (`PartyProjection`: `party_master_modes`, `snapshot_version`, `supplier_type`; `PartyMigration` / `PartyUsage` gRPC; 2B writes 410 `party.moved`; `accounts.party.migrate`); User Administration menu move and role carry-over (`MovePartyMaster`); App Masters › Customers / Suppliers and karigars, Administration › Party migration, `/accounts/parties` redirects; wiring (local-dev scripts, gateway Development routes, Identity client `nexora-party`); runtime: kit helpers `New-RtParty` / `Set-RtParty` / `Set-RtEngineOwnedParties`, 14 suites switched, `PartyMaster.Tests.ps1` PM-00..PM-16, GrpcProbe `parties` / `party-switch`. Release + Debug non-incremental builds 0 warnings / 0 errors; App lint, typecheck, build, frontend rules 0 violations. **Runtime suite 2026-12-18** (`Invoke-RuntimeTests.ps1 -IncludeOutageTests`, Debug): **551 passed, 4 failed of 555**. PM (Party master) 19/19 incl. outage cases. Failures: AZ-07 / AZ-14 precondition (local user `renjith` held System Administrator in NEXORA-TRADING; environment, not code; the role was removed through the User Administration API on the user's instruction, audited, and Authorization then passed 15/15 incl. AZ-07 / AZ-14 and the outage case); PC-01 (a row left by an aborted PM-13 run; repaired, PM-13 now restores it) and RS-05 (the check did not allow `displayName`, which follows the name) were test issues: after the fixes ControlAccounts 17/17 and ReportingReferenceSync 15/15. **Full rerun 2026-12-18 after the fixes: 555 passed, 0 failed of 555** (all 40 suites, outage cases included). Product fixes found by the runs: F1–F7 below. Debug build after the fixes 0 warnings / 0 errors. Deviations: see below. |
| C1 | 2026-12-18 | **G3-C1 approved** (user: "approved all recommendations, start C2"): F5 shared outbox change accepted; R-C1 fixed by the Engine re-publishing `PartyUpdatedV1` after a type / category change from a snapshot; R-C2 fixed by turning the Party start-up job off in the runtime harness – both carried out in C2 step S0 (FU-1 / FU-2); D10 stays with the deployment work |
| C2 | 2026-12-18 | **C2 execution task plan written** (`Phase4_C2_Task_Plan.md`): decisions T1–T14, cross-service changes E-C2-1..7, test matrix TX-00..TX-12 + PM-17 – **awaiting G1-C2** |
| C2 | 2026-12-18 | **G1-C2 approved** (user: "approved all recommendations, start C2 implementation"): T1–T14 and E-C2-1..7 as proposed. Snapshot `YOA-pre-P4-C2-20261218-141243.zip` |
| C2 | 2026-12-18 | **Code complete – awaiting G3-C2.** Non-incremental Release and Debug builds: 0 warnings, 0 errors. Frontend typecheck, lint and build clean; `Check-FrontendRules.ps1`: 509 files, 40 routes, 39 help screens, 0 violations. Runtime suite with `-IncludeOutageTests`: **569 passed, 0 failed** (TaxConfiguration 13/13 incl. TX-12 outage; PartyMaster PM-17). Deviations D-C2-1..5, open risks R-C2-a / R-C2-b below; as-built notes AB-1..AB-7 in `docs/sprints/TaxConfiguration.md` |
| C2 | 2026-12-18 | **G3-C2 approved** (user: "approved all recommendations, write the C3 task plan"): D-C2-1..5 accepted; R-C2-a fixed in C3 (V12: business date passed to the trigger + shared `P0001` → 409 mapping); R-C2-b covered as callers arrive (`nexora-inventory` is the first `accounts.tax.resolve` holder in C3) |
| C3 | 2026-12-18 | Sprint 18 C3 documents written: `InventoryMasters.md`, `BoardRates.md`, `Phase4_Database_Design.md` §8–§9, **C3 execution task plan** (`Phase4_C3_Task_Plan.md`: decisions V1–V15, cross-service changes E-C3-1..10, tests IM-00..IM-08, BR-00..BR-10, TX-13) – **awaiting G1-C3** |
| C3 | 2026-12-18 | **G1-C3 approved** (user: "approved all recommendations, start C3 implementation"): V1–V15, E-C3-1..10, `InventoryMasters.md`, `BoardRates.md` and database design §8–§9 as written. Snapshot `YOA-pre-P4-C3-20261218-164939.zip` |
| C3 | 2026-12-18 | **Code complete – awaiting G3-C3.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 532 files / 45 routes / 44 help screens / 0 violations. Runtime suite with `-IncludeOutageTests`: 592 tests – 585 passed in the full run, the 7 PartyMaster failures were the harness encoding issue R-C3-e (PartyMaster rerun 20/20); InventoryMasters 10/10, BoardRates 12/12 and TX-13 passed. Deviations D-C3-1..6, fixes F-C3-1..3, open items R-C3-a..e above |
| C3 | 2026-12-18 | **G3-C3 approved** (user: "approved all recommendations, write the C4 task plan"): D-C3-1..6 and F-C3-1..3 accepted; the proposals for R-C3-a (the basis purity may be deactivated when it is the metal's last active purity), R-C3-b (catalogue entry dropped on `TaxCodeChangedV1` and a new `HsnCodeChangedV1`; D-C3-4 harness override removed) and R-C3-e (`Invoke-Api` reads curl output as UTF-8) are carried out in C4 step S0 (`Phase4_C4_Task_Plan.md` W18); R-C3-c stays with C8, R-C3-d stays as noted |
| C4 | 2026-12-18 | Sprint 18 C4 documents written: `StockManagement.md`, `Phase4_Database_Design.md` §10–§11, **C4 execution task plan** (`Phase4_C4_Task_Plan.md`: decisions W1–W20, cross-service changes E-C4-1..11, tests ST-00..ST-16, EM-08, AP-10) – **awaiting G1-C4** |
| C4 | 2026-12-18 | **G1-C4 approved** (user: "approved all recommendations, start C4 implementation"): W1–W20, E-C4-1..11, `StockManagement.md` and database design §10–§11 as written. Snapshot `YOA-pre-P4-C4-20261218-205814.zip` |
| C4 | 2026-12-19 | **Code complete – awaiting G3-C4.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint (0 problems) and build clean, `Check-FrontendRules` 557 files / 52 routes / 51 help screens / 0 violations. Runtime suite with `-IncludeOutageTests`: 611 tests – 602 passed in the full run; Stock 17/17. The 9 failures were not C4: TX-04..08, TX-10, TX-12 – the test took "today" from the local clock while a company without `general.time-zone` uses the UTC date (T1); the run started after local midnight, before UTC midnight, so a "today" rate version was accepted as future and later previews used it (test fixed to the UTC date, TaxConfiguration rerun 14/14); RB-11 / RB-12 – the Development pause before the swap had ended under full-suite load (ReportingRebuild rerun 16/16, no change). As-built AB-1..AB-18 in `StockManagement.md` (deviations D-C4 = AB items). Fixes found by the runs: F-C4-1 Wolverine discovers only classes named `*Handler` (stock `*Handlers` classes renamed; every stock call had been a 500); F-C4-2 the pool lock raw SQL used column aliases against the snake_case convention; F-C4-3 drafts naming an unknown category, design, purity, location, piece or lot failed on a foreign key (500) – now 400 `stock.line_invalid` / `stock.lot_invalid` / `stock.location_invalid`; F-C4-4 stock rule errors name their field. Open: R-C4-a the Tax / Reporting harness timing above (TX fixed; RB pause length unchanged) |
| C4 | 2026-12-19 | **G3-C4 approved** (user: "approved all recommendations, write the C5 task plan"): as-built AB-1..AB-18 and fixes F-C4-1..4 accepted; R-C4-a closed as recorded (Tax test on the UTC business date; Reporting rebuild pause unchanged) |
| C5 | 2026-12-19 | Sprint 19 C5 documents written: `SupplierBills.md`, `Phase4_Database_Design.md` §12–§13, **C5 execution task plan** (`Phase4_C5_Task_Plan.md`: decisions Y1–Y23, cross-service changes E-C5-1..11, test matrix PB-00..PB-14 + AP-11; proposed deviations SB-D1..D4 in the overview change log; user action before S1 completes: `setup-postgres.ps1` / `configure-secrets.ps1`) – **awaiting G1-C5** |
| C5 | 2026-12-19 | **G1-C5 approved** (user: "approved all recommendations, start C5 implementation"): Y1–Y23, E-C5-1..11, `SupplierBills.md` (SB-D1..D4) and database design §12–§13 as written. Snapshot `YOA-pre-P4-C5-20261219-090040.zip` |
| C5 | 2026-12-19 | **Code complete – awaiting G3-C5.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 576 files / 53 routes / 52 help screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **627 tests – 623 passed** in the full run; PurchaseBills 15/15 (PB-00..PB-14 incl. outages), AP-11, EM-01, DM-06 passed. The 4 failures were not C5: RB-10 / RB-11 / RB-12 (the Development pause before the swap ended under full-suite load, R-C4-a) and RB-15 (backlog timing under load); ReportingRebuild rerun 16/16, no change. As-built AB-1..AB-11 in `SupplierBills.md`. Fixes found by the runs: F-C5-1 Purchasing `*Handlers` classes renamed `*Handler` (F-C4-1 rule); F-C5-2 test expectations aligned with the approved design (metal lot cost in the average pool, posted-bill attachment removal 409 `document.owner_status`, service token `Unauthenticated` at DocumentOwner, AP-11 expense account 6300, EM-01 seven definitions). Environment: local PostgreSQL `max_connections` raised 100 → 200 by the user (15 services exhaust 100). Open: R-C5-a the RB timing under full-suite load (R-C4-a, unchanged); R-C5-b App gaps AB-9 (journal detail route, multi-key permission check, stored header GST code) for a later sprint |
| C5 | 2026-12-19 | **G3-C5 approved** (user: "approved all recommendations, write the C6 task plan"): as-built AB-1..AB-11, fixes F-C5-1..2 and the environment change accepted; R-C5-a stays with R-C4-a (RB timing under full-suite load); R-C5-b (App gaps of AB-9) deferred to a later sprint |
| C6 | 2026-12-19 | Sprint 19 C6 documents written: `SupplierPayments.md` (new), `SupplierBills.md` §2 *Purchase returns*, `Phase4_Database_Design.md` §14–§15, **C6 execution task plan** (`Phase4_C6_Task_Plan.md`: decisions Z1–Z24, cross-service changes E-C6-1..14, tests SP-00..SP-11, PR-00..PR-10, AP-12, AP-13; split into C6a payments / C6b returns with two G3 gates; C5 defect F-C5-3 found – jewellery lots received without the stone weight, fix proposed in C6b S0) – **awaiting G1-C6** |
| C6 | 2026-12-19 | **G1-C6 approved** (user: "approved all recommendations, start C6a implementation"): Z1–Z24, E-C6-1..14, `SupplierPayments.md`, `SupplierBills.md` §2 and database design §14–§15 as written. Snapshot `YOA-pre-P4-C6a-20261219-222335.zip` |
| C6a | 2026-12-20 | **Code complete – awaiting G3-C6a.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 591 files / 54 routes / 53 help screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **640 tests – 636 passed** in the full run; SupplierPayments 12/12 (SP-00..SP-11 incl. the Engine and Purchasing outages SP-10 / SP-11), AutoPosting 13/13 (AP-12 new), EventMapping 9/9 (EM-01 eight definitions), JR-02 41 Engine permissions; PurchaseBills, Allocations, Vouchers, Parties and Posting unchanged and passing. The 4 failures were not C6a: ID-16 (test defect – the test joined every service log into one string; the complete run now writes about 1 GB of logs → `OutOfMemoryException`; now searched per file in bounded chunks, same coverage, ~4 s over 941 MB; Identity rerun 24/24) and RB-10 / RB-11 / RB-12 (the Development pause before the swap ended under full-suite load, R-C4-a; passed on rerun). The ReportingRebuild reruns showed RB-15 failing on its own: a test race – the start time was taken after the five companies were made overdue, and the worker (2 s passes) could schedule the first of them in between, so it was never counted; the start time is now taken first; ReportingRebuild rerun 16/16. As-built AB-1..AB-10 in `SupplierPayments.md` (form endpoints, one `open_items.proto`, Engine sets `Exact` allocation mode, `IAccountingAnswered` dispatch, `document_sequences` rename, leftover on the party lines in order, cash-limit checks at save / submit / post with audit, SP-06 delay by mapping deactivation, App helpers, Sample harness contract). Fixes found by the runs: F-C6a-1 SP set-up – one bank / cash account per ledger account, so the inactive old bank uses a new bank ledger 1113; F-C6a-2 test-only fixes ID-16 (memory) and RB-15 (race) above. GrpcProbe gains `payables` (OpenItems / BankAccountLookup with user, Inventory and Purchasing tokens). Open: R-C6a-a the RB-10..RB-12 timing under full-suite load (R-C4-a / R-C5-a, unchanged); R-C6a-b runtime service logs now reach about 1 GB per complete run (`%TEMP%\nexora-runtime-tests`; `reporting-fr41.log` alone 520 MB); R-C5-b unchanged. C6b (purchase returns) not started |
| C6a | 2026-12-20 | **G3-C6a approved** (user: "approved all recommendations, start C6b implementation"): as-built AB-1..AB-10, fixes F-C6a-1..2 accepted; R-C6a-a stays with R-C4-a; R-C6a-b noted. C6b started (S6–S9). Snapshot `YOA-pre-P4-C6b-20261220-083653.zip` |
| C6b | 2026-12-20 | **Code complete – awaiting G3-C6b.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; GrpcProbe builds; frontend typecheck, lint and build clean, `Check-FrontendRules` 606 files / 55 routes / 54 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **652 tests – 634 passed** in the full run; PurchaseReturns 11/11 (PR-00..PR-10 incl. the Inventory outage PR-10), SupplierPayments 12/12, AP-13 (debit note allocation) and EM-01 (nine definitions) passed. The 18 failures were not C6b code: PB-00..PB-14 – test defect, PB-00's exact Purchasing table list lacked `purchase_return_lines` / `purchase_returns`, and the later cases had no users (401); list fixed; PurchaseBills rerun 14/15 then 15/15 (the first rerun's PB-12 failure is R-C6b-a); RB-10..RB-12 – the Development pause before the swap ended under full-suite load (R-C4-a); ReportingRebuild rerun 16/16. As-built AB-C6b-1..12 in `SupplierBills.md`. Fixes found by the runs: F-C6b-1 Inventory `stock_pieces.status` varchar(15) → varchar(20) (migration `PieceStatusLength`; `ReturnedToSupplier` is 18 characters); F-C6b-2 UserAdmin seeds the placeholder permission `purchasing.return.view` for the menu item (startup failed on the foreign key); F-C6b-3 Purchasing answer consumers (bill stock answer, accounting answers of bills / payments / returns, return stock answers) lock the document row in a transaction – the stock and accounting answers of one bill raced, the loser's `ConflictException` is a business failure and went to the error queue without retry (C5 defect, seen once in PR-07); F-C6b-4 PB-00 table list. GrpcProbe gains `stock-return`. Open: R-C6b-a PB-12 timing – the bill's approval answer can arrive after Inventory stops; the re-check fails as an outage, the test retry delays (4 × 1 s) end before Inventory restarts and the bill stays Submitted (production retries total about 12.5 min; after that a bill has no retry action – C5 design, for a later sprint); R-C6b-b development data: one return with stock Pending and one bill with accounting Pending, their messages dead-lettered before F-C6b-1 / F-C6b-3; a return stuck Pending cannot use *Retry stock issue* (Failed only) and needs a dead-letter replay; R-C6b-c the Retry stock path has no runtime test; R-C6b-d PR-xx test ids are shared with the PasswordReset suite; R-C6b-e the global `ConflictException` = business failure policy still applies to other services' consumers; R-C4-a, R-C5-b, R-C6a-b unchanged |
| C6b | 2026-12-20 | **G3-C6b approved** (user: "approved all recommendations, write the C7 task plan"): as-built AB-C6b-1..12, fixes F-C6b-1..4 accepted; R-C6b-a (approval answer during an Inventory outage leaves a bill Submitted; no retry action) and R-C6b-b..e noted for a later sprint; R-C4-a, R-C5-b, R-C6a-b unchanged. C6 complete. C7 task plan written (awaiting G1-C7) |
| C7 | 2026-12-20 | **G1-C7 approved** (user: "approved all recommendations, start C7a implementation"): J1–J26, E-C7-1..11, `KarigarJobWork.md`, database design §16–§17 as proposed; P4-Q8 accountant confirmation still due before G3-C7b. C7a started (S0–S5). Snapshot `YOA-pre-P4-C7a-20261220-123344.zip` |
| C7a | 2026-12-20 | **Code complete – awaiting G3-C7a.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 620 files / 57 routes / 56 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **666 tests – 663 passed** in the full run; JobWork 13/13 (JW-00..JW-12 incl. the Inventory and Engine outages JW-11 / JW-12), AutoPosting 15/15 (AP-14 new), EventMapping 9/9 (EM-01 eleven definitions), PurchaseBills 15/15 (PB-00 with the 8 job-work tables), PurchaseReturns, SupplierPayments and Stock unchanged and passing. The 3 failures were not C7a: RB-10..RB-12 – the Development pause before the swap ended under full-suite load (R-C4-a); ReportingRebuild rerun 16/16. As-built AB-C7a-1..9 in `KarigarJobWork.md`. Fixes found by the runs: F-C7a-1 posting a metal document or job-work receipt failed with `record_immutable` (refreshed draft lines and the `Posted` status in one save; the line / piece guard saw a Posted parent) – the draft is saved first inside the posting transaction; F-C7a-2 JW-00 expected 6 guard triggers, the migration has 7 (test corrected). Open: R-C7a-a JW-08 checks the X7 lot rule for K1 only (K2's lots changed by the JW-07 harness); R-C7a-b JW-09 checks a repeated accounting event as one journal per document, not by a real second delivery; R-C7a-c the test accounts 1141 / 2141 / 2121 are stand-ins until the client's chart is confirmed (P4-Q8, due before G3-C7b); R-C6b-a..e, R-C4-a, R-C5-b, R-C6a-b unchanged. C7b not started |
| C7a | 2026-12-20 | **G3-C7a approved** (user: "G3-C7a Approved. implement C7b – Fine-Gold Settlement Development"): as-built AB-C7a-1..9, fixes F-C7a-1..2 accepted; R-C7a-a..c noted (R-C7a-c with P4-Q8, due before G3-C7b). C7b started (S6–S8). Snapshot `YOA-pre-P4-C7b-20261220-174053.zip` |
| C7b | 2026-12-20 | **Code complete – awaiting G3-C7b.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 622 files / 57 routes / 56 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **675 tests – 672 passed** in the full run; MetalSettlement 8/8 (MS-00..MS-07 incl. the Inventory outage MS-07), JobWork 13/13, AutoPosting 16/16 (AP-15 new), EventMapping 9/9 (EM-01 twelve definitions), PurchaseBills 15/15, SupplierPayments 12/12, Stock 17/17; RB-10..RB-12 failed on the known R-C4-a timing and passed in the ReportingRebuild rerun (16/16). P4-Q8 (accountant confirmation of the GL treatment) **not yet recorded** |
| C7b | 2026-12-20 | **P4-Q8 approved** (user: "P4-Q8 approved"): the GL treatment of karigar metal as proposed – metal at the karigar is our inventory (*Stock with job workers*), metal owed is *Metal payable – job workers* at the receipt-date board rate per fine gram, making charges accrued at receipt, settlements relieve the payable pro rata with the difference to *Metal gain / loss* (J5, J10, J13, J15, J17). R-C7a-c closed: the accounts are mapping data chosen per company at set-up. G3-C7b still awaited |
| C7b | 2026-12-20 | **G3-C7b approved** (user: "yes proceed"): as-built AB-C7b-1..8 and the test notes accepted; R-C7a-a..b, R-C6b-a..e, R-C4-a, R-C5-b, R-C6a-b unchanged. **C7 complete.** C8 task plan being written (awaiting G1-C8) |
| C8 | 2026-12-20 | **C8 task plan written** (`Phase4_C8_Task_Plan.md`, decisions L1–L28, cross-service changes E-C8-1..12) with the sprint file `SalesOrders.md` and `Phase4_Database_Design.md` §18–§19; C8 split into C8a / C8b (L1). Awaiting **G1-C8** |
| C8a | 2026-12-20 | **G1-C8 approved** (user: "G1-C8 Approved. start C8a Development"): decisions L1–L28 and E-C8-1..12 as planned. C8a started (S0–S5). Snapshot `YOA-pre-P4-C8a-20261220-205644.zip` |
| C8a | 2026-12-20 | **Code complete – awaiting G3-C8a.** Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 638 files / 58 routes / 57 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **683 tests – 680 passed** in the full run; SalesOrders 8/8 (SO-00..SO-07 incl. the Inventory and Accounting Configuration outages; SI-CALC-01 1,83,664.66, WO-1 6,42,593.32 / suggested 1,60,648.33 / locked 44.000 g at 13,260). RB-10..RB-12 failed on the known R-C4-a timing and passed in the ReportingRebuild rerun (16/16). As-built AB-C8a-1..7 in `SalesOrders.md`; open point AB-C8a-2 (customer mobile on the order) |
| C8a | 2026-12-20 | **G3-C8a approved** (user: "kindly start C8b"): as-built AB-C8a-1..7 accepted as built; open points the user may still change: AB-C8a-2 (customer mobile not on the order), AB-C8a-4 (draft cancel needs `sales.order.create` and a reason), no GrpcProbe `sales` command. C8b started (S6–S8). Snapshot `YOA-pre-P4-C8b-20261220-234708.zip` |
| C8b | 2026-12-23 | **Code complete – awaiting G3-C8b.** Booking advances (`AR/{FY:yy-yy}/{SEQ:4}`, `CUSTOMER_ADVANCE_RECEIVED`), stock reservation orders (Inventory reserve / release, owner `sales.order`), cancellation with refund / forfeit split (Workflow `sales.order.cancel`, `SALES_ORDER_CANCELLED` with exact allocations), Purchasing job-order link (InProduction / Ready, *Retry job order*), screens and help; as-built AB-C8b-1..10 in `SalesOrders.md`. Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 643 files / 58 routes / 57 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **689 tests – 685 passed** in the full run; SalesOrders 13/13 (SO-00..SO-12 incl. the Engine and Purchasing outages SO-12), AutoPosting 17/17 (AP-16 new: three allocation rows per party line × advance), JobWork 13/13, EventMapping 9/9. JR-02 expected 41 Engine permissions and now counts 42 (`accounts.receivables.lookup`, E-C8 change); expectation updated, Journals 12/12 on rerun. RB-10..RB-12 failed on the known R-C4-a timing and passed 12/12 in the ReportingRebuild rerun. Identity must be restarted once for the `nexora-sales` permission change |
| C8b | 2026-12-23 | **G3-C8b approved** (user: "G3-C8b approved. write the C9 task plan"): as-built AB-C8b-1..10 and the JR-02 count change accepted; AB-C8a-2 / AB-C8a-4 unchanged. **C8 complete** |
| C9 | 2026-12-23 | **C9 task plan written** (`Phase4_C9_Task_Plan.md`, decisions M1–M32, cross-service changes E-C9-1..12) with the sprint file `SalesInvoices.md` and `Phase4_Database_Design.md` §20–§21; C9 split into C9a / C9b (M1). P4-Q13 accountant confirmation due before G3-C9a. Awaiting **G1-C9** |
| C9a | 2026-12-23 | **G1-C9 approved** (user: "G1-C9 approved. start C9a implementation"); snapshot `YOA-pre-P4-C9a-20261223-130950.zip`. **Code complete – awaiting G3-C9a.** Counter invoices of tagged pieces (drafts holding pieces with expiry, board rate, override and discount with Workflow `sales.invoice`, tenders to bank / cash accounts, gapless `SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}`), `SALES_TAX_INVOICE_POSTED` with per-line bank accounts and in-journal settlement in the Engine, Inventory Sale issue `SL/{FY:yy-yy}/{SEQ:4}` with `STOCK_ISSUED_FOR_SALE` (COGS), *Sales → Invoices* screens, GST tax invoice PDF and help; as-built AB-C9a-1..13 in `SalesInvoices.md`. Snapshot before the checkpoint `YOA-pre-P4-C9a-G3-20261223-145125.zip`. Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 662 files / 59 routes / 58 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **701 tests – 698 passed**; SalesInvoices 10/10 (SI-00..SI-09 incl. the Inventory and Engine outages), AutoPosting 19/19 (AP-17 / AP-18 new), Stock 17/17, SalesOrders 13/13, EventMapping 9/9 (15 events), Authorization 15/15. RB-10..RB-12 failed on the known R-C4-a timing and passed 16/16 in the ReportingRebuild rerun. P4-Q13 (accountant confirmation of the revenue split) due before G3-C9a |
| C9a | 2026-12-23 | **G3-C9a approved** (user: "I approve G3-C9a and the C9a as-built documentation. Please include the Sales Orders row-version fix in C9b and proceed"): as-built AB-C9a-1..13 accepted; AB-C9a-13 (sales order row version on line-only saves) fixed in C9b. C9b started (S6–S8) |
| C9b | 2026-12-23 | **Code complete – awaiting G3-C9b.** Invoices of orders (Custom with the SI-3 locked rate and the excess at the board rate, unfixed at the board rate, Stock Reservation pieces taken over from the order without a gap through Inventory `takeOverFrom` and handed back on cancel, Repair as service lines with stock status None), order lines and rate locks marked invoiced (`PartlyInvoiced` / `Invoiced`), SI-2 advance adjustment (open advances from the Engine, Exact allocations in `SALES_TAX_INVOICE_POSTED`, `adjusted_amount` / `advance_held`), credit tenders (`sales.invoice.credit`, due date from the customer's credit days), order and advance receipt print (`sales.order.print`), *Invoice order* screens and help; AB-C9a-13 fixed (SO-02); migrations `InvoiceOrders` (Sales) and `ReservationTakeOver` (Inventory); as-built AB-C9b-1..13 in `SalesInvoices.md`. Snapshot before the checkpoint `YOA-pre-P4-C9b-G3-20261223-185159.zip`. Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 663 files / 59 routes / 58 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **706 tests – 703 passed**; SalesInvoices 15/15 (SI-10..SI-14 new, incl. SI-14 Engine and Inventory outages), SalesOrders 13/13, AutoPosting 19/19 (AP-17 AR allocations), Stock 17/17, EventMapping 9/9, Authorization 15/15. RB-10..RB-12 failed on the known R-C4-a timing and passed 16/16 in the ReportingRebuild rerun |
| C9b | 2026-12-24 | **R-C4-a fixed** (user: "kindly fix RB-10, RB-11, RB-12 Reporting Rebuild Timing and retest once again"): the fixed Development rebuild pause raced the tests' set-up under full-suite load. New Development-only test hold: `POST /api/v1/reports/projections/rebuild-runs/{id}/test-hold` / `test-release` (`reports.projection.rebuild`, the active company's latest run only, 404 while `Reporting:Testing:RebuildPauseSeconds` is off; limit `Reporting:Testing:RebuildHoldSeconds` 300); a held run waits before its swap until released, unheld runs keep the 20 s pause. RB-02, RB-10..RB-13 and FR-26 hold their run and release it after their set-up (RB-10 also checks 403 / 404 of the hold). Full non-incremental Release and Debug builds 0 warnings / 0 errors. Runtime suite with `-IncludeOutageTests`: **706 tests – 706 passed** (ReportingRebuild 16/16, FinancialReports 32/32, SalesInvoices 15/15, SalesOrders 13/13, AutoPosting 19/19). Awaiting **G3-C9b** |
| C9b | 2026-12-24 | **G3-C9b approved** (user: "G3-C9b and the C9b as-built notes are approved, including the ReportingRebuild timing fix … Please proceed to C10"): as-built AB-C9b-1..13 and the R-C4-a fix accepted; full suite 706/706, Release and Debug builds clean. **C9 complete.** C10 task plan being written (awaiting G1-C10) |
| C10 | 2026-12-24 | **C10 task plan written** (`Phase4_C10_Task_Plan.md`, decisions N1–N34, cross-service changes E-C10-1..12) with the sprint file `SalesReturnsAndReceipts.md` and `Phase4_Database_Design.md` §22–§23; C10 split into C10a (customer receipts, refunds, credit limit, KYC, cash limit) / C10b (sales returns / credit notes, stock return, COGS reversal) (N1). KYC / cash thresholds and return window are settings with defaults to be confirmed by the client. Awaiting **G1-C10** |
| C10a | 2026-12-24 | **G1-C10 approved** (user: "G1-C10 approved. start C10a implementation"): decisions N1–N34, E-C10-1..12, `SalesReturnsAndReceipts.md`, database design §22–§23 accepted. C10a started (S0–S5) |
| C10a | 2026-12-24 | **Code complete – awaiting G3-C10a.** Customer receipts (drafts, allocation to open debits oldest first, settlement discount with `sales.receipt.discount`, on-account rest as Advance items, approval rule `sales.receipt` with the open re-check at the answer), customer refunds of advances and on-account receipts, credit-limit check on credit invoices (Warn / Block / Approve, limit 0 = no credit, credit status line), KYC threshold and cash-limit rules (settings, 0 = off, refusals audited), receipt / refund print and export, *Receipts and refunds* screen and help; accounting events `CUSTOMER_RECEIPT_RECEIVED` / `CUSTOMER_REFUND_PAID` with Engine allocations (catalogue 17); migration `ReceiptsAndRefunds` (Sales) with guard triggers; as-built AB-C10a-1..17 in `SalesReturnsAndReceipts.md`. Closed-suite changes: EM-01 / SI-00 catalogue count 15 → 17, SO-00 table list, SI-00 verifies customer C1's KYC and sets the SI test company's cash limit to 0 (the rule is covered by CR-08). Snapshot before the checkpoint `YOA-pre-P4-C10a-G3-20261224-100439.zip`. Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 677 files / 60 routes / 59 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **720 tests – 720 passed**; CustomerReceipts 12/12 (CR-00..CR-11 new, incl. CR-11 Engine outage), AutoPosting 21/21 (AP-19 receipt, AP-20 refund new), SalesInvoices 15/15, SalesOrders 13/13, EventMapping 9/9. Awaiting **G3-C10a** |
| C10a | 2026-12-24 | **G3-C10a approved** (user: "G3-C10a approved. start C10b implementation"): as-built AB-C10a-1..17 and the closed-suite changes (EM-01 / SI-00 count 17, SO-00 table list, SI-00 C1 KYC verified and SI company cash limit 0) accepted; full suite 720/720, Release and Debug builds clean. C10b started (S6–S8) |
| C10b | 2026-12-24 | **Code complete – awaiting G3-C10b.** Sales returns / GST credit notes against posted invoices at the invoice's stored figures (tax by share, the last return of a line takes the remainder; no re-pricing), return window setting, refunds up to what was paid (tenders by mode, cash refund limit) with the rest left as an open CreditNote item, approval rule `sales.return` with the re-check at the answer, gapless CN numbers per branch; Inventory's `SaleReturn` stock document (`SRN/{FY:yy-yy}/{SEQ:4}`) with the cost-of-sales reversal, refusal and Retry stock; the credit note adjusted as a tender on a new invoice and refundable; a returned piece can be sold again (the unique sold-piece index became a guard check that ignores lines taken back by a posted return); credit-note print and export, *Returns* screen, Return… on the invoice view, help; accounting events `SALES_RETURN_POSTED` / `STOCK_RETURNED_FROM_SALE` (catalogue 19); migrations `SalesReturns` (Sales) and `SaleReturnDocuments` (Inventory) with guard triggers; as-built AB-C10b-1..15 in `SalesReturnsAndReceipts.md` (AB-C10b-14 lists what is not exercised at runtime). Closed-suite changes: EM-01 / SI-00 / CR-00 catalogue count 17 → 19; SI-00 checks the non-unique piece index and the guard text instead of the unique index; SO-00 table list adds the three return tables; AutoPosting AP-21 (sales return) and AP-22 (cost-of-sales reversal) new. Snapshot before the checkpoint `YOA-pre-P4-C10b-G3-20261224-125031.zip`. Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, lint and build clean, `Check-FrontendRules` 694 files / 61 routes / 60 menu screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **733 tests – 733 passed** (full run 720 passed; the 13 SalesOrders tests failed only on the SO-00 table list, which was updated, and the suite re-run passed 13/13); SalesReturns 11/11 (SR-00..SR-10 new, incl. SR-08 stock refusal and SR-10 Inventory / Engine outage), AutoPosting 23/23, CustomerReceipts 12/12, SalesInvoices 15/15, SalesOrders 13/13. Awaiting **G3-C10b** |
| C10b | 2026-12-24 | **Final G3-C10b verification – awaiting G3-C10b.** (1) Coverage not weakened: compared with the C10b-start snapshot no assertion was removed. SalesOrders 13 tests / 220 asserts (only the SO-00 table list gained the three return tables); SalesInvoices 15 / 240 -> 241 (the unique piece index check is now index + guard); CustomerReceipts 12 / 150 and EventMapping 9 / 48 changed the catalogue count only (17 -> 19); AutoPosting 21 / 146 -> 23 / 158 (AP-21, AP-22). (2) Gapless credit note numbers: new SR-13 posts six returns at once with one failing inside its posting transaction after taking its number (test-only trigger). The five others take consecutive numbers, the failure rolls its number back and is dead-lettered; after replay it takes the next number, the B1 series is contiguous from 0001, and a duplicate number is refused by `ux_sales_returns_number`. (3) The four AB-C10b-14 gaps are now automated: SR-11 (repair order service line refused 400 `sales.return.line_invalid`, chain returned; stock-reservation order piece returned, order stays Invoiced, no active hold) and SR-12 (return window closed: preview / create / post 422 `sales.return.window_closed`, an approval after the window closes is Rejected with no number and the CN sequence unchanged) – AB-C10b-16, test code only. Remaining gaps TC-C10b-1..7 are listed in the new `Phase4_Test_Coverage_Plan.md`. Results: SalesReturns 14/14; full suite with `-IncludeOutageTests` **736 tests, 736 passed**; Release and Debug full non-incremental builds 0 warnings / 0 errors; frontend typecheck, eslint and build pass, Check-FrontendRules 694 files / 61 routes / 60 menu screens / 0 violations. Nothing committed; C11 not started |
| C10b | 2026-12-24 | **G3-C10b coverage gaps closed – awaiting G3-C10b.** Product change (AB-C10b-17): a return's date is reset to the posting day on submit and on post (`SalesReturn.Submit` / `Post` redate the return and its year). The return window and the accounting period are checked again against that date, and SR-R1 / §5.3 and the returns help text are updated, so an old draft cannot be posted once its window has closed. Test seam: `Sales:Testing:ClockOffsetDays` (0–3650, Development only; Sales refuses to start with it in any other environment) offsets only the business date `SalesSettings.LocalDate`, not the service clock, so tokens and audit times are unaffected. New tests: SR-14 (figures changed between draft and post – at least three returns on an invoice of mixed rates are needed, because shares of one tax code are exact and two shares always add up; a stale approval is Rejected `figures_changed` with no number, and a direct post gives 409 and works after the return is re-saved), SR-15 (parallel posts and approvals of two returns of one invoice), SR-16 (cash refund limit across returns, 422 `cash_refund_exceeds`), SR-17 (IGST + cess with round-off), SR-18 (window and period checked against the posting day via the seam; Production refuses to start with the seam) and SR-19 (a duplicate ApprovalCompletedV1 with the same or a new event id changes nothing). TC-C10b-1..6 closed; the TC-C10b-7 browser checklist `Phase4_C10b_Browser_Checklist.md` (R1–R19) is ready but **not executed** (no browser or automation tool available), so a manual run remains open. Results: SalesReturns 20/20; full suite with `-IncludeOutageTests` **742 tests, 742 passed**; Release and Debug full non-incremental builds 0 warnings / 0 errors; frontend typecheck, eslint and build pass, Check-FrontendRules 694 / 61 / 60 / 0. Snapshot `YOA-pre-P4-C10b-gaps-20261224-191724.zip`. Nothing committed; C11 not started |
| C10b | 2026-12-24 | **G3-C10b approved – C10 closed.** AB-C10b-1..17 accepted; TC-C10b-7 (manual browser run of `Phase4_C10b_Browser_Checklist.md`) stays open. C11 planning written (`OperationalAccountingEvents.md`, `Phase4_Database_Design.md` §24–§25, `Phase4_C11_Task_Plan.md`), awaiting G1-C11 |
| C11a | 2026-12-24 | **G1-C11 approved** (O1–O32, E-C11-1..12); snapshot `YOA-pre-P4-C11a-20261224-230259.zip`; C11a in development |
| C11a | 2026-12-25 | **Code complete – awaiting G3-C11a.** Mapping-set templates in Accounting Configuration: versioned template `JEWELLERY-RETAIL-IND-AS` v1 (`Templates/mapping-jewellery-retail-ind-as.json`, loaded at start-up from `MappingSets:TemplateFiles`; 25 accounts of which 14 new, **100** company-wide rules over 17 events – the plan's 101 corrected, a recount of §2.1), preview / apply / history endpoints (`GET mapping-sets`, `GET mapping-sets/{code}/preview`, `POST mapping-sets/{code}/apply`), permission `accounts.event.apply-template`, all-or-nothing apply (409 `mapping_set.conflicts`, `chart_mismatch`, `chart_missing`), safe to apply again (adds nothing), company rules never overwritten; append-only `company_mapping_set_applications` (guard trigger) with audit; migration `MappingSetTemplates`; *Apply mapping set* dialog on the Event mappings screen and help. As-built AB-1..AB-9 in `OperationalAccountingEvents.md` §7.1, DB design §24.7. Closed-suite changes: AccountingConfig AC-02 permission list 20 → 21 keys (adds `accounts.event.apply-template`); EventMapping `accounts.event.%` count 4 → 5. New suite `Phase4Recon` RC-00..RC-05 (RC-05 part a: the document chain on a company mapped only by the set, 12 journals, no posting exceptions). Snapshots `YOA-pre-P4-C11a-20261224-230259.zip`, `YOA-pre-P4-C11a-G3-20261225-013451.zip`. Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, eslint and build clean, `Check-FrontendRules` 695 files / 61 routes / 60 help screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **748 tests – 748 passed** (Phase4Recon 6/6). O9 (client accountant's confirmation of the §2 accounts) open. Nothing committed; C11b not started. Awaiting **G3-C11a** |
| C11b | 2026-12-25 | **G3-C11a approved**; snapshot `YOA-pre-P4-C11b-20261225-092532.zip`; **code complete – awaiting G3-C11b.** Operational accounting reconciliation hosted in Reporting (OE-D1): source snapshot RPCs on Sales, Purchasing and Inventory and `ListTargets` / ledger-feed `journal_reversed` (field 13) on Accounting Configuration and the Engine, service-only read RPCs (O26) with Identity service-client keys; `GrpcProbe` extended; Reporting migration (runs, differences, `claimed_at`; no grants), run executor with checks D / S / M / O / K / J (document ↔ event ↔ journal, stock, margin, open items, stock status, job-work accrual), scheduler (`OperationalReconciliation:IntervalMinutes`, System requester, unaudited when Matched), endpoints (run, list, detail, status), permissions `reports.reconciliation.run` / `.view`, options, menu item, *Operational reconciliation* page, differences drawer and help. As-built AB-C11b-1..18 in `OperationalAccountingEvents.md` §7.2 (AB-15: `ListTargets` keeps the Resolve rules, not service-only; AB-18: test-only fixes), DB design §25, `Local_Development_Setup.md`. Closed-suite changes: InventoryTestKit permission count 22 → 23 (`inventory.accounting.reconcile`); ReportingProjections key list gains `reports.reconciliation.run,reports.reconciliation.view` and RP-07 `nexora-reporting|True|False` → `|True|True`; harness `PendingAgeSeconds` 5 → 30. Phase4Recon RC-00b, RC-05b, RC-06..RC-16 new (simulated drift per check, failed run, in-flight events, permissions / scope / validation / conflict / audit, scheduler, Inventory outage, stock-status failure, job-work accrual). Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, eslint and build clean, `Check-FrontendRules` 704 files / 62 routes / 61 help screens / 0 violations. Runtime suite with `-IncludeOutageTests`: first run 750 / 761 (RC-06 event younger than the pending age; RC-07..RC-16 failed only on leftovers of the earlier failures – test fixes AB-18); re-run **761 tests – 761 passed** (Phase4Recon 19/19). Nothing committed; C12 not started. Awaiting **G3-C11b** |
| C11b | 2026-12-25 | **G3-C11b approved.** C11 (4.11 mapping-set templates and operational accounting reconciliation) complete. O9 (client accountant's confirmation of the §2 accounts) still open. Nothing committed; C12 not started |
| C12 | 2026-12-25 | **C12 planning written – awaiting G1-C12.** `OperationalReports.md` (new), `Phase4_Database_Design.md` §26–§27, `Phase4_C12_Task_Plan.md` (R1–R36, E-C12-1..14): C12a document projections (sales register, purchase register, GST summary, order book) fed by new snapshot events (`SalesDocumentRecordedV1`, `SalesOrderSnapshotV1`, `PurchaseDocumentRecordedV1`) and service-only feed RPCs, lazy operational load, mark-and-sweep rebuild, reconciliation kinds in the Phase 3 reconciliation; C12b stock / karigar / board-rate projections (`StockMovementRecordedV1` additive fields, `KarigarMetalEntriesRecordedV1`), stock summary as of a date, stock ledger, karigar metal balances with FIFO ageing, board-rate history, five dashboard tiles. No GSTIN / PAN / mobile in Reporting (R11). Suite `OperationalReports` OR-00..OR-17. Nothing committed |
| C12a | 2026-12-25 | **G1-C12 approved** (R1–R36, E-C12-1..14); snapshot `YOA-pre-P4-C12a-20261225-151208.zip`; C12a in development |
| C12a | 2026-12-25 | **Code complete – awaiting G3-C12a.** Snapshot events `SalesDocumentRecordedV1`, `SalesOrderSnapshotV1`, `PurchaseDocumentRecordedV1` published in the posting / change transaction (unit-of-work decorator); one shared service-only feed `nexora.operations.v1.ReportingFeed` (`ListRecords`, `GetTotals`) on Sales and Purchasing; Sales migrations `OrderSnapshotVersion` and `InvoicePlaceOfSupply` (R22: place of supply recorded at posting, branch registration state for walk-ins; no back-fill of posted rows); Identity keys `sales.reporting.feed`, `purchasing.reporting.feed`, `accounts.tax.view` for `nexora-reporting`. Reporting migration `OperationalDocuments` (nine tables, operational status, run kinds `OperationalLoad` / `OperationalRebuild` with their own one-Running index, reconciliation kinds; no grants), consumers, lazy load with retry, mark-and-sweep rebuild (`POST projections/operational-rebuild`, audited, 409 while running), resync from reconciliation; reports sales register, purchase register, GST summary (by rate / HSN / state), order book; permissions `reports.sales|purchases|gst.view|export|print`; four screens, *Operational data* status card, rebuild dialog, help, four menu items. As-built notes 1–11 in `OperationalReports.md` §6.1, DB design §26.11 / §27, `Local_Development_Setup.md`. Closed-suite change: ReportingProjections RP-01 key list gains the nine `reports.sales|purchases|gst.*` keys. New suite `OperationalReports` OR-00..OR-10 and OR-04b (part a; OR-04b added after the full run at the user's request: walk-in invoice refused with `tax.registration_missing` while the registration is deactivated, then posted with place of supply 32 and CGST / SGST – suite re-run alone 11/11 without outage tests). Fixes found by the runs: GST summary place of supply (R22), OR-05 locked weight compared with the Sales row (estimate + tolerance), OR-10 chart applied to the new company, test seam also holds operational rebuilds. Snapshot `YOA-pre-P4-C12a-20261225-151208.zip`. Full non-incremental Release and Debug builds 0 warnings / 0 errors; frontend typecheck, eslint and build clean, `Check-FrontendRules` 719 files / 66 routes / 65 help screens / 0 violations. Runtime suite with `-IncludeOutageTests`: **772 tests – 771 passed**, RP-01 failed on a test-edit mistake (comment inside the database argument), fixed; ReportingProjections re-run 15/15 with outage tests; OperationalReports 11/11. Nothing committed; C12b not started. Awaiting **G3-C12a** |
| C12b | 2026-12-25 | **G3-C12a approved; C12b code complete – awaiting G3-C12b.** Contracts: `StockMovementLine` optional fields, `BoardRateChangedV1.ApprovedBy`, Inventory reference records, `KarigarMetalEntriesRecordedV1`; Inventory feed kinds (`StockMovements`, `BoardRates`, `Metals`, `Purities`, `Categories`, `Locations`) and Purchasing `KarigarEntries` on the shared `ReportingFeed`; Identity key `inventory.reporting.feed`; Reporting migration `OperationalStock` (7 tables), consumers, stock summary / stock ledger / karigar metal balances (+ entries) / board-rate history, `reports.stock.*`, reconciliation kinds `OperationalStock` / `KarigarMetal` / `BoardRate`, dashboard widgets `sales`, `boardRates`, `overdueOrders`, `stockByKarat`, `metalWithKarigars`; App four screens, *Operations* tile row, help, menu items 140–170. Defects found by the tests and fixed: reconciliation stock SQL, per-branch Dr total, board-rate statistics. Closed-suite changes: RP-01 (+3 keys), DB-05 (+5 hidden widgets), InventoryTestKit keys 23 → 24, OR-01 set-up (rate and pieces while Reporting is stopped). Full suite with outage tests 784 tests: 782 passed, 2 failed (OR-11, OR-15 – test mistakes: Inventory movement-type names, a re-read race; fixed), then OperationalReports re-run 23/23 with outage tests; Release / Debug non-incremental 0 / 0; frontend checks clean (tsc, lint, Check-FrontendRules 0 violations, build). Not committed |
| C13 | 2026-12-25 | **G3-C12b approved – C12 closed. C13 planning written – awaiting G1-C13.** `Phase4_C13_Task_Plan.md` (Z1–Z18, E-C13-1..6): `Phase4Exit.Tests.ps1` P4-EX-00..11 (standalone, company mapped by the `JEWELLERY-RETAIL-IND-AS` template, OpenAPI permission sweep, `SET ROLE` immutability checks), `Phase4_Operational_Services.md`, `Local_Development_Setup.md` consolidation, close-out and open-items register. Decisions for the user: Phase 3 C12 never written – explicit deferral proposed (Z10); `ReconciliationRunner` failure handling fixed in C13 (Z16 / E-C13-3); C14 old-gold exchange decided at G3-C13 (Z15). Nothing committed |
| C13 | 2026-12-26 | **G1-C13 approved** (Z1–Z18, E-C13-1..6); snapshot `YOA-pre-P4-C13-20261225-231547.zip`; **code complete – awaiting G3-C13 (Phase 4 exit).** `tests/runtime/Phase4Exit.Tests.ps1` (new, registered as suite `Phase4Exit`, E-C13-1): P4-EX-00 set-up (company A with B1 / B2 mapped only by the `JEWELLERY-RETAIL-IND-AS` template, 100 rules) and P4-EX-01..11, one per exit criterion X1–X11 – **12/12**; X9 swept 313 operations of the five OpenAPI documents; X10 refused 36 UPDATE / DELETE attempts on 18 tables (24 by guard triggers, 12 by missing grants). E-C13-3 (Z16): Phase 3 `ReconciliationRunner` ends a run `Failed` (`reconciliation.unexpected_error`, no difference recorded) on any unexpected error instead of leaving it Running; new **OR-18** in the closed `OperationalReports` suite proves it (22/22). `Phase4_Operational_Services.md` (new, E-C13-2) and `Local_Development_Setup.md` consolidated (per-checkpoint cells kept verbatim in its new §10). Builds: Release and Debug non-incremental 0 warnings / 0 errors; frontend: tsc, eslint, `npm run build`, `Check-FrontendRules.ps1` 0 violations (no App change); complete suite with outage tests **797 passed / 0 failed** (784 + 13). **Deviations:** D-C13-1 X10 signs in as each service's runtime role (`nexora_<svc>_app`) with its password from the local credential store (never printed) instead of `SET ROLE` (Z6): the owner `nexora` is neither superuser nor member of the runtime roles; D-C13-2 X4's missing mapping is produced in company A by deactivating one rule and reprocessed after reactivation (RC-10 pattern) instead of a separate company U; D-C13-3 X5's over-allocation is refused at save (400 `allocation.exceeds_open`), not at posting; D-C13-4 X9 calls the use-case-checked operations (Party actions, Sales `price/preview`, Reporting `export-log`, `form`, `form/parties`) with a real record and a valid body – those use cases validate input before the permission check, so a random id / empty body answers 400 / 404; D-C13-5 test corrections during the runs (test code only): X1 uses customer C1 (no walk-in party on the branch), KYC threshold 0 in the set-up, X8 expects `PartlyAllocated`, X5 compares allocation totals (the discount debit item is allocated too), X7 reads the already-net fine balance, X10 makes a real change (`id = gen_random_uuid()`; the guards let a no-change update pass by design), X11 posts on 2026-01-15 (a new FY opens only its first period), the set-up retries only a 503 from the cold permission service on the first call; D-C13-6 plan finding F6 was wrong – the runner prerequisite line already named 7211–7242. **For decision at G3-C13:** `GET /api/v1/parties/migration/mode` answers 200 to a member without any permission (by design for the Masters screens; it returns only `organizationId`, `state`, `migrated` of the caller's company) – accepted as a named exception in P4-EX-09 and `Phase4_Operational_Services.md` §3; C14 (old-gold exchange, P4-Q20). Open: `OperationalReconciliationRunner` has the same weakness as the fixed runner (open item 6 in the services document). Nothing committed |
| C13 fixes | 2026-12-26 | **Bug fixes after C13** (user: "resolve all bugs"), still under G3-C13. (1) `OperationalReconciliationRunner` (Reporting) ends a run **Failed** with `reconciliation.unexpected_error` on any unexpected error instead of leaving it Running (as E-C13-3 for the Phase 3 runner). (2) `EfOutboxUnitOfWork` (BuildingBlocks.Messaging) discards the outbox messages of a failed commit (`ClearAllAsync`, transaction re-enlisted), so a later commit in the same scope can no longer release them – found by RC-17, where a failed run was audited twice (Succeeded and Failed). (3) Accounting Engine `PostJournalHandler` / `ReverseJournalHandler` re-check the stored result when the journal is no longer Approved / reversible, closing the race that answered 409 instead of the stored result to parallel duplicate posts (PE-03 failure in one full run; pre-existing). **Closed suite addition:** `Phase4Recon` RC-17 (drift run with the differences table renamed → Failed, no data values in the reason, exactly one Failed audit, no differences; table restored). Builds non-incremental Release + Debug 0 warnings / 0 errors; Phase4Recon 20/20, Posting 12/12; **complete suite with outage tests 798/798**. No App change. |
| C13 | 2026-12-26 | **G3-C13 approved – C13 closed; Phase 4 exit criteria X1–X11 met.** Decisions at G3: the `GET /api/v1/parties/migration/mode` exception (any signed-in member of the company; only `organizationId`, `state`, `migrated`) accepted; **P4-Q20 = include → C14** (old-gold exchange with job work, from the user's process description). `OldGoldExchange.md` and `Phase4_C14_Task_Plan.md` written – awaiting G1-C14. Phase 4 stays open until G3-C14. |
| C14 | 2026-12-26 | **G1-C14 approved** (`OldGoldExchange.md`, `Phase4_C14_Task_Plan.md`: V1–V27 as proposed, E-C14-1..8); snapshot `YOA-pre-P4-C14a-20261226-121722.zip`; **C14a started.** |
| C14a | 2026-12-26 | **G3-C14a approved** after the follow-up (SO-03 wait, OG-09..OG-11, PE-12, average-cost example): complete suite **811/811** with outage tests in one run. Results and deviations D-C14a-1..8 in `Phase4_C14_Task_Plan.md` §10. C14b go-ahead; snapshot `YOA-pre-P4-C14b-20261226-204418.zip` |
| C14b | 2026-12-27 | **Code complete – awaiting G3-C14b (Phase 4 close).** Tender `OldGold` on the invoice (`SALES_TAX_INVOICE_POSTED` v2: `OldGoldTendered`, gain / loss), balance lock against parallel invoices; balance returns `OGR/…` in Cash / Bank / Gold (Draft → Post → Workflow → Posted), Inventory `CustomerMetalIssue` (`CMI/…`, cost at the pool average), event `OLD_GOLD_BALANCE_RETURNED` journalled by the Engine; template v3 (28 accounts, **112** rules, 19 events); Reporting check **C** (customer metal payable: carried values = GL 2141); screens: Returns tab, voucher print, check C on *Operational reconciliation*. Defects fixed: v2 event description over the catalogue column (whole file rolled back), return validation codes 422 → 400. Closed-suite changes: OldGold OG-00, SalesOrders SO-00, Phase4Recon RC-00..RC-03 / RC-05 (v3 counts), RC-12 (`C:Matched`), new RC-08b, Phase4Exit P4-EX-00 (112 rules) and X6 (C counter). Deviations D-C14b-1, AB-C14b-1..12 (`OldGoldExchange.md` §8) – among them EX-1 invoiced without the order, check C without a hard `accounts_missing`, StockComponents not extended. Snapshot `YOA-pre-P4-C14b-G3-20261226-222802.zip`; builds Release / Debug non-incremental 0 / 0; frontend checks clean (769 files, 0 violations). Complete suite with outage tests: run 1 805/819 (SO-00 cascade, OG-18 test expectation – test fixes only), run 2 **819/819** in one run. Nothing committed |
| C14b follow-up | 2026-12-27 | **G3-C14b accepted in principle – final approval after items 1-5.** Reporting: check S includes `OldGoldStockComponents`; check C difference `CustomerMetalMapping` (never Matched without its mapping; migration `OperationalOldGoldMapping`). Tests: Phase4Recon RC-08c / RC-08d, OldGold OG-18 (K source) / OG-19 (cash limit receipts + returns across branches) / OG-20 (old gold on an invoice from an order), CustomerReceipts CR-08 (cross-branch). Affected suites 23/23, 12/12, 21/21 with outage tests; complete suite **766/766** without outage tests (user's instruction). AB-C14b-13..17. Nothing committed |
| C14b | 2026-12-27 | **G3-C14b approved – C14 closed, Phase 4 closed.** User: "G3-C14b approved". Open for the user's decision (not in scope): cash refund of a sales return to a walk-in without a mobile number (today bounded by that invoice's cash, not refused). The accountant's confirmation of `Phase4_C14a_AverageCost_Example.md` stays open. Nothing committed |
| C14b check C fix | 2026-12-27 | **Awaiting approval.** Check C *Not applicable* for a company that does not use old gold (unmapped slot, no Sales activity incl. paid-at-once and cancelled / reversed documents, no payable balance): information row `CustomerMetalNotApplicable`, run flag `customer_metal_applicable` (migration `OperationalCustomerMetalNotApplicable`, existing runs true), Sales `has_activity`; reconciliation screen only. Phase4Recon RC-08d changed, RC-08e, RC-18 new – **25/25**; OperationalReports **25/25** (both with outage tests); complete suite not run on the user's instruction. AB-C14b-18. Nothing committed |

**C1 deviations (for G3-C1):**

| # | Deviation | Reason |
|---|---|---|
| D1 | No Redis cache of the Engine party-master mode (design: 60 s); the mode row is read by primary key, and 2B writes take it `FOR SHARE` while `Switch` takes it `FOR UPDATE` | The lock makes the switch and late 2B writes serialise; a cache would reopen the window |
| D2 | A missing mode row means Engine when the company has parties, otherwise Party service; a new financial entity gets a Party service row at `OrganizationCreatedV1`; the snapshot consumer ignores snapshots of Engine-mode companies | Existing companies need no back-fill; new companies never have 2B parties |
| D3 | The Development hook `POST /api/v1/accounts/parties/test/engine-mode` (Harness:Enabled + Development) passes the mode guard trigger through a transaction-local setting (`nexora.party_mode_reset`) | Needed by PM-12 / PM-13 and by the 2B suites (Parties, ControlAccounts), which keep covering the 2B endpoints of unmigrated companies instead of being moved |
| D4 | The Party service re-claims a `Migrated` run when the Engine still lists the company in Engine mode | The Engine mode is the source of truth (harness reset) |
| D5 | New 410 `GoneException` in the building blocks | `party.moved` answer of the 2B write endpoints |
| D6 | Party input rules raised by the domain (`party.gstin_invalid`, `party.pan_mismatch`, `party.control_account_*`, …) are answered 400 (validation) instead of 422 | PartyMaster.md documents 400 |
| D7 | Migration screen route `/administration/party-migration` (spec: `/masters/party-migration`); the party list has no outstanding column | Migration is an administrator task; the Party list does not hold balances |
| D8 | Migration concurrency: a conditional UPDATE claim instead of an advisory lock; organisations reach the Party service from events, missing ones are read on demand | Same guarantee, no session-bound lock |
| D9 | PM-13 checks the Switch mismatch with a wrong row hash (GrpcProbe `party-switch`, Party service token) and the Failed / rerun path with an Engine row the Party service cannot import; a real edit between export and switch is not timed | No deterministic way to place an edit in that window |
| D10 | Not done in C1: Docker gateway profile, IIS publish script and IIS guide for the Party service | Local Development wiring only; to follow with the deployment work |
| R-C1 | **Open risk:** Reporting re-reads a party from the Engine (`LedgerFeed.GetParties`) when `PartyUpdatedV1` changes type / category; the event now comes from the Party service and can arrive before the Engine applied the snapshot, so the re-read may store the old value until the next reconciliation (X13) repairs it | Proposed fix: let the Engine re-publish the 2B events after applying a snapshot (or point the Reporting re-read at `PartyLookup`); decision for G3-C1 |
| F1 | Engine `PartyProjection` migration: PL/pgSQL bodies quoted `$` instead of `$$` (the Engine did not start) | Fixed |
| F2 | Engine `PartySnapshotHandler` and the party gRPC services (`PartyMigration`, `PartyUsage`) ran under the data scope: snapshots dead-lettered (`DataScopeDeniedException`) and the export hid parties from the service caller | They now run with `IgnoreDataScope` (no user; the company is named by the event / call), as the other system consumers |
| F3 | Party `party.organizations.path` stayed null for organisations created before the Party service read them (`party.branch_invalid`) | The resolver and `OrganizationCreatedV1` handler fill a missing path from User Administration |
| F4 | Auto party code: EF composed `UPDATE … RETURNING` into a sub-select (PostgreSQL error, 500) | The sequence row is read without composition |
| F5 | **Building blocks** `EfOutboxUnitOfWork`: Wolverine 6.64 flushes a scope's outbox only once (`MultiFlushMode.OnlyOnce`), so events of a second `SaveChangesAsync` in the same scope were stored but not sent until the node was recovered (migration completed/failed audits and the migration snapshots) | Now `MultiFlushMode.AllowMultiples`: every commit releases its own events (all services) |
| F6 | The Development engine-mode hook of the Engine left the Party service believing it owned the company (PM-12) | Counterpart Development-only hook `POST /api/v1/parties/test/engine-mode` (Harness:Enabled + Development, `parties.migration.run`) sets the run back to Pending; `Set-RtEngineOwnedParties` calls both |
| F7 | Party domain input errors answered 422 | 400 (see D6) |
| R-C2 | **Open risk:** the start-up migration job (`PartyMigrationJob`, `Party:MigrationStartupDelaySeconds`) migrates every company still in Engine mode shortly after each Party service start; in the runtime suite it can pick up companies left in Engine mode by earlier runs or re-run a company a test has just reset | No failure observed; option for G3-C1: disable it in the runtime harness (delay 0) and keep it on elsewhere |

**C2 deviations (for G3-C2):**

| # | Deviation | Reason |
|---|---|---|
| D-C2-1 | One tax cache entry per company (`tax:{org}`: codes, HSN / SAC, registrations) instead of separate entries | One read per resolution, one key to invalidate after a commit |
| D-C2-2 | Extra endpoint `GET /api/v1/accounts/tax/units` (`accounts.tax.view`) | Company / branch picker of the screens |
| D-C2-3 | `ocelot.Development.json` route `accounts-tax` now allows GET, POST, PUT, DELETE; `ocelot.json` and `ocelot.Docker.json` have no accounts routes and are unchanged | Configuration endpoints write |
| D-C2-4 | GrpcProbe command is `tax` (plan: `tax-resolve`) and also calls `GetRegistration` and `GetCodes` | One probe run covers TX-02, TX-10 and TX-11 |
| D-C2-5 | TX-01 "restart changes nothing" is checked inside TX-12, which restarts Accounting Configuration | Avoids an extra restart in the normal run |
| R-C2-a | **Open risk:** the rate guard trigger uses the database `current_date`; the API uses the company date. When the company zone is behind the server zone, a change on the day a version takes effect can pass the API check and be refused by the trigger (500 instead of 409) | Narrow window around midnight; map P0001 `tax.rate_in_effect` to 409 or compare in the company zone (proposed for C3) |
| R-C2-b | **Open risk:** no service client holds `accounts.tax.resolve` yet (T12); reading `tax.rounding.level` for a service-token caller is untested until Sales calls `Resolve` (C5) | Covered when the first caller is added |

**C3 deviations (for G3-C3):**

| # | Deviation | Reason |
|---|---|---|
| D-C3-1 | Board rates screen takes its metals and purities from `GET board-rates/today`, not from the metal master | `inventory.rate.view` alone opens the screen; no `inventory.master.view` needed for rate clerks |
| D-C3-2 | Approval required and no Workflow rule applies → the entry is **Rejected** (`ApprovalRequiredWithoutRule = true`, `workflow.no_rule`); `BoardRates.md` does not say | Same fail-closed choice as journals: turning approval on must never activate unapproved rates silently |
| D-C3-3 | Gateway route `/api/v1/inventory/{everything}` (GET, POST, PUT) only in `ocelot.Development.json`; `ocelot.json` / `ocelot.Docker.json` unchanged | As D-C2-3 / C1 D10: deployment wiring follows with the deployment work |
| D-C3-4 | Runtime harness starts Inventory with `Inventory:TaxCatalogCacheSeconds = 0` (production default 30) | IM-03 / IM-04 save categories seconds after changing HSN / tax codes; see R-C3-b |
| D-C3-5 | BR-04's later entry takes effect at 23:59 of the company day (not 90 s later) | A near-future entry became "in force" during BR-09b (Redis timeouts add seconds) and changed what later tests read |
| D-C3-6 | IM-00 checks the exact list of 22 check constraints (19 named in the database design + `ck_design_code_sequences_next`, `ck_designs_making`, `ck_designs_wastage`) | Stronger than a count |
| F-C3-1 | **Fixed:** purity create / update with a basis swap – the outbox unit of work commits the open transaction, so the intermediate save committed early and the final commit threw (Wolverine then retried → 409 `inventory.code_duplicate`, and the swap was not atomic) | New `IMasterRepository.FlushAsync` (EF save inside the transaction, no commit, no event release) for the intermediate step; the last unit-of-work save commits once; `CommitAsync` commits only a still-open transaction (as AcctCfg / Engine) |
| F-C3-2 | **Fixed:** `inventory.rate.approved` / `inventory.rate.rejected` audits had no user and no organisation (message handler, no request) | Recorded for the deciding user (`ApprovalCompletedV1.ApprovedBy` last, `ApprovalRejectedV1.RejectedBy`; `system:workflow` for an automatic approval) in the entry's company; BR-06 asserts both |
| F-C3-3 | Test-script fixes while bringing the suites up: `Set-InvSetting` sends the setting's row version (CF-06 concurrency), boolean / numeric text comparisons in SQL assertions | Test defects, not product defects |
| R-C3-a | **Open:** a metal cannot be deactivated once it has purities – the basis purity cannot be deactivated and a metal with active purities cannot be deactivated | Proposal: allow deactivating the basis when it is the metal's last active purity (or deactivate the metal with its purities in one step); decision for G3-C3 |
| R-C3-b | **Open:** after adding or (re)activating an HSN / tax code in Accounting Configuration, a category save can be refused (`inventory.hsn_invalid`) for up to 30 s (in-process catalogue cache) | Proposal: drop the entry on `TaxCodeChangedV1` (HSN changes publish no event yet – one would be added), or lower the default to 5 s; decision for G3-C3 |
| R-C3-c | **Open:** `RateService` calls with a service token (Sales, C8) read company settings (time zone, rounding) under that token – untested until the first caller exists | Covered when C8 adds the caller (as R-C2-b) |
| R-C3-d | **Open:** BR-03 / BR-04 enter rates for "now" in a UTC company; a run crossing UTC midnight can fail them | Run again; noted in the suite header |
| R-C3-e | **Open (test harness):** `Invoke-Api` decodes `curl.exe` output with the console code page; a run started without a UTF-8 console (output redirected from another shell) garbles the `•` mask and fails PM-01/06/06b/08/09/14/15 | Seen once at C3 (full run 585/592); the PartyMaster suite run from PowerShell passed 20/20. Proposal: read curl's output as UTF-8 in `Invoke-Api` (test kit only) |

**Refinements recorded while writing the Sprint 17 files (for review; they detail accepted decisions, they do not change them):**

| # | Refinement | Reason |
|---|---|---|
| R1 | The Engine's party projection is fed by a new full-state **`PartySnapshotV1`** (with `Version`); Party keeps publishing the existing `PartyCreatedV1 / UpdatedV1 / StatusChangedV1` for Reporting | The 2B events carry no control-account list, credit days or category changes; a full-state, versioned event keeps the projection idempotent and order-safe |
| R2 | The GSTIN and state of the company / branch live in **`tax_registrations`** in Accounting Configuration (per company, optional per branch), not as new organisation fields in User Administration | GST registration is per state, so a company with branches in two states has two GSTINs; tax data stays with its owner (P4-Q14) and User Administration is unchanged |
| R3 | Party **control accounts** (several per kind, 2B next_step 2026-11-25) move with the party to the Party master; Party validates them through `AccountLookup` (service token) | The Engine needs them on the projection for the `PartyControl` role; the master owns everything the user edits on the party form |

## 20. Next steps

1. ~~Confirm or change P4-Q1..Q26.~~ Accepted 2026-12-14. Q8, Q13, Q15 and the Q18 default values still need a check by the
   client's accountant **before** C5 (bills), C7 (job work) and C9 (invoices). They are mappings and settings, so a change
   later needs no redesign.
2. ~~Update the master plan.~~ Done 2026-12-14.
3. Review `Phase4_Overview.md`, `PartyMaster.md`, `TaxConfiguration.md` and refinements R1–R3. Then write
   `Phase4_Database_Design.md` (Sprint 17 part) and the C1 execution task plan on the user's go-ahead. Later sprint files
   are written sprint by sprint.
4. ~~Phase 4 exit (G3-C13).~~ Approved 2026-12-26: `parties/migration/mode` exception accepted; C14 included. **Next: G1-C14**
   (`OldGoldExchange.md`, `Phase4_C14_Task_Plan.md`); after G3-C14: Phase 4 *Closed* in `Phase4_Overview.md` and the master plan.
5. Phase 3 C12 (`Phase3Exit.Tests.ps1`, `Phase3_Reporting_Services.md`) – explicitly deferred at G1-C13 (Z10); a separate
   checkpoint after Phase 4.
6. Open-items register: `Phase4_Operational_Services.md` §10 (items 1–9), including the `OperationalReconciliationRunner`
   fix (same as E-C13-3) for a later checkpoint.
7. Docker / Compose / CI / IIS wiring and production gateway routes for Party, Inventory, Purchasing and Sales (D7, Z13) –
   deployment work.
8. Client accountant's confirmation of the template accounts (O9) and of the P4-Q8 / Q13 / Q15 / Q18 defaults.

---

© 2026 NEXORA. All rights reserved.
