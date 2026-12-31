# Phase 4 – Checkpoint C9 Execution Task Plan: Sales Invoices

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 22, **C9** – sub-checkpoints **C9a** (counter invoices from tagged stock: walk-in and named customers, rate override, discount, HUID rule, money tenders incl. split, approval, posting, stock issue and COGS, *New sale invoice* screen, GST invoice print) and **C9b** (invoicing sales orders: locked rate with tolerance, stock-reservation take-over, repair service lines, advance adjustment, credit tender, order status *Invoiced*, order / advance receipt print), M1 |
| Status | **Approved at G1-C9 2026-12-23; C9a closed at G3-C9a 2026-12-23, C9b at G3-C9b 2026-12-24.** Gates: **G1-C9** (this plan with decisions M1–M32 and cross-service changes E-C9-1..12 in §3.2 / §7, **and** the sprint file `SalesInvoices.md` and `Phase4_Database_Design.md` §20–§21 written with it) → C9a implementation → **G3-C9a** → C9b implementation → **G3-C9b** |
| Specification | `docs/sprints/SalesInvoices.md` (new), `Phase4_Database_Design.md` §20–§21, plan §7.2 / §7.3 / §7.5 / §8.2 / §8.3 / §9, `SalesOrders.md` (price engine, orders, advances), `StockManagement.md` (pieces, reservations, issues, valuation), `AccountingEventMapping.md`, `ReceivablesPayables.md` (open items, allocations) |
| Depends on | C1 (walk-in customer per branch, `PartyLookup`), C2 (`TaxService.Resolve` Outward), C3 (categories, purities, `RateService`, HUID flag per category), C4 (pieces, reservations with expiry, `SaleIssue` movement and `Sold` status already in the model), C6 (Engine allocations by document ref, `OpenItems` / `BankAccountLookup` with `accounts.receivables.lookup`), C8 (Sales service, price engine, orders, rate locks, advances; G3-C8b approved 2026-12-23); Workflow (2A); accounting events (2B); PDF settings and voucher print (Phase 1 / 2A) |
| Scope | **C9a:** invoices of tagged pieces (tag scan / typed tag → piece reserved with expiry and the line filled), walk-in name / mobile, named customers, board rate of the invoice date per karat, rate override, discount on making, HUID rule, tenders Cash / Card / UPI / Bank transfer / Cheque (one or several), approval by Workflow `sales.invoice`, posting (number `SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}`, snapshot, outbox), accounting event `SALES_TAX_INVOICE_POSTED`, Inventory sale issue (`Sold`) with `STOCK_ISSUED_FOR_SALE` (COGS), *Sales → Invoices* with the client's *New sale invoice* drawer, GST tax invoice PDF. **C9b:** lines from Ready orders (Custom: the made piece at the locked rate up to the locked weight, excess at the invoice-date rate; Stock Reservation: reservation taken over from the order; Repair: service line), *Advance adjustment* tender (the customer's AR advances, exact allocations), *Credit* tender (named customers only), order status `PartlyInvoiced` / `Invoiced`, order and advance-receipt print. **Not in C9:** sales returns, customer receipts, credit-limit check, KYC and cash-limit rules (C10); sales register, GST summary, dashboard tiles (C11 / C12); old-gold exchange (C14); sale of untagged lots by weight (M7); Docker / IIS wiring (M32) |
| Closes | Exit criteria **X1** (posted, not only previewed), **X2**, **X3**, **X8** (evidence in C9 suites; P4-EX in C13) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-23, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | `SALES_INVOICE_POSTED` **v1** is in the catalogue (Phase 2B: `GrossAmount`, `NetAmount`, `TaxAmount`, `DiscountAmount`; role `PartyControl`) with an Engine handler; the catalogue keeps **one active version per code** and mapping rules are keyed by **code** (C5 F2 / Y3) | Loading a "v2" would retire v1 under existing rules → **new code `SALES_TAX_INVOICE_POSTED` v1** (M20), as `PURCHASE_BILL_POSTED` was for bills |
| F2 | `AccountingSourceDocument` has **one** `BankAccountId` / `PaymentMethod`; the Engine resolves role `BankAccount` from it (`AutoPostingPipeline.BankLedgerAsync`) | Split tenders (card + cash) need a bank account **per line** → Engine change E-C9-3 (M22) |
| F3 | `EventAllocations.ApplyAsync` pairs the journal's **new party items of one side** (side of the first) with existing opposite items found by document ref; it does not settle a journal's own debit and credit party lines against each other | Invoice + its tenders in one journal (P4-Q12) need **in-journal settlement** → E-C9-3 (M21) |
| F4 | Inventory: piece statuses include `Reserved` / `Sold`, movement type `SaleIssue` exists (C4), reservations with expiry (`inventory.reservation.minutes`, `expires = true`) exist; **no consumer issues pieces for a sale and no COGS event exists**; `Reserve` of a piece reserved by another owner is refused (`PieceUnavailable`) | Sale issue consumer + `STOCK_ISSUED_FOR_SALE` (E-C9-4); take-over of an order's reservation (E-C9-5, C9b) |
| F5 | Pieces carry `huid`, `cost_total` (metal / making / stone / hallmark), category `huid_required` (C3 / C4) | HUID rule from the category flag (M11); COGS at the piece's cost |
| F6 | Sales price engine (C8): per-line components, tax from `TaxService.Resolve` (rounded per tax group), round-off setting `sales.invoice.round-off` (catalogue entry exists); **no discount, no rate override** | Price engine extended (discount on making, per-line rate source) – same engine for preview and posting (M9, M10) |
| F7 | Number formats support `{BRANCH}` with per-branch sequences (`DocumentNumber`, C4 W7) | `SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}` (P4-Q23) without new code |
| F8 | Sales orders: statuses up to `Ready` / `Cancelled`; rate locks per purity with locked net weight (C8 L7); advances `AR/…` as Engine Advance open items referenced by the AR number (C8 L17); `SalesOrderStatus` documents "C9 adds Invoiced and Closed" | Order invoicing in C9b reads the locks and the AR numbers (M14–M17) |
| F9 | No link from a job-work receipt piece to the sales order line (AB-C8b-9; Purchasing knows only the job order) | The cashier scans the made piece and picks the order line (M15) |
| F10 | Engine `OpenItems.ListForParty` accepts `accounts.receivables.lookup` (C8b E-C8-3) | The *Advance adjustment* tender lists the customer's open advances without a new key |
| F11 | Voucher print (`voucherPrint.ts`) builds a PDF from `pdf-settings.json` with the logo in `public/branding` (from `docs/reference`) | GST invoice print follows it (`exports.sales-invoice`, M28) |
| F12 | Workflow refuses transaction types not in `Workflow:TransactionTypes` | `sales.invoice` added (E-C9-8) |
| F13 | Catalogue holds 13 event definitions (EM-01 expects 13) | 15 after C9a (`SALES_TAX_INVOICE_POSTED`, `STOCK_ISSUED_FOR_SALE`) |

## 1. Deliverables

1. **Sales invoices** (`SalesInvoices.md` §2): drafts with counter reservations, lines from tags, pricing (board rate / override / discount),
   HUID rule, tenders, approval, posting, answers, lists, export, print data (C9a); order lines, advance adjustment, credit, order status (C9b).
2. **Price engine** extended (discount on making, rate source per line, locked-weight split for orders) and the preview endpoint accepting invoice input.
3. **Accounting**: catalogue entries `SALES_TAX_INVOICE_POSTED` v1 and `STOCK_ISSUED_FOR_SALE` v1; Engine handler, per-line bank accounts,
   in-journal settlement of the invoice by its tenders, allocations to AR references.
4. **Inventory**: consumer of `SalesInvoicePostedV1` (stock document `Sale`, `SaleIssue` movements, pieces `Sold`), COGS event, answers;
   reservation take-over (C9b).
5. **App**: *Sales → Invoices* page, *New sale invoice* drawer (client screen), invoice detail drawer, tender block, approval state,
   GST invoice PDF; order detail *Invoice order* (C9b), order / advance receipt PDF (C9b); help.
6. **Tests**: `SalesInvoices.Tests.ps1` SI-00..SI-14, AP-17 / AP-18, closed-suite updates.
7. **Docs**: as-built notes, overview change log, `Local_Development_Setup.md`, plan §19.

## 2. Design

### 2.1 Layers (Sales)

| Layer | Content |
|---|---|
| Domain | `SalesInvoice` (status machine `SalesInvoices.md` §2.2), `SalesInvoiceLine` (kinds `Piece`, `OrderPiece`, `Service`), `SalesInvoiceTender` (modes `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` / `Advance` / `Credit`), `PriceEngine` additions (discount, rate source, locked split), error codes `sales.invoice.*` |
| Application | Commands create / update / cancel draft / submit / post (C9a), retry stock (C9a); order lines and tenders `Advance` / `Credit` (C9b); `InvoicePricing` (shared with the preview); `InvoicePosting` (remote checks, then one transaction); answer handlers (approval, accounting, stock); queries (list, detail, export, print data, options); validators; ports reused from C8 plus `IOpenAdvances` (Engine `OpenItems`) |
| Infrastructure | EF mappings (§20), repositories, sequences `SalesInvoice`, guard-trigger migration, gRPC (Inventory reserve / release / take-over, Engine open items), Wolverine routing |
| Api | `SalesInvoicesController`, `SalesFormController` additions (pieces by tag for invoices, open advances, walk-in customer) |

### 2.2 Draft and counter reservation

- The drawer creates a draft on the first tag (`POST /invoices`, owner id = the invoice id). Each tag is reserved in Inventory with
  **expiry** (`expires = true`, `inventory.reservation.minutes`), owner `sales.invoice`; removing a line releases it. Every save extends
  the reservations (idempotent re-reserve per owner). A draft whose reservations lapsed is re-reserved at submit / post; a piece taken
  meanwhile → 409 `stock.piece_reserved`, nothing numbered.
- Lines are filled from the piece (category, karat, gross / stone / net weight, stone value from the piece's stone details or entered,
  HUID). Weights of a piece line are **not** editable (they are the piece's).

### 2.3 Pricing

`InvoicePricing` = the C8 pricing service with: rate source per line (`Board` – the board rate of the karat on the invoice date;
`Override` – typed, needs `sales.invoice.override-rate`; `Locked` – C9b, the order's lock up to its remaining locked weight, the rest at
the board rate), discount per line on making charges (amount, needs `sales.invoice.discount`), taxable = Σ line values − Σ discounts.
Preview and save run the same code, so **the stored figures equal the preview** (SI-02). Board rate missing → 422 `rate.missing`.

### 2.4 Approval and posting

1. Submit: validation, remote checks (customer, period, pieces re-reserved **without expiry** for the invoice, rates re-read), pricing.
2. Approval reasons (data, never coded thresholds): discount % of making > `sales.invoice.max-discount-percent`; override below the board
   rate by more than `sales.invoice.rate-override-tolerance-percent`. With a reason → `PendingApproval` + `ApprovalRequestedV1` type
   `sales.invoice` (amount = invoice total, reasons in the summary); without → straight to posting. No rule configured → approved at once (as J19).
3. Posting (one transaction): reload `FOR UPDATE`, re-check status and `xmin`, re-price at the stored rates (no re-read of board rates after
   approval), Σ tenders = total (C9a; Credit leaves the rest open in C9b), number from `document_sequences` (per branch and year), customer
   snapshot, status `Posted`, audit, outbox `SalesInvoicePostedV1` (piece ids → Inventory) and `SalesTaxInvoiceAccountingPostedV1`.
4. Answers: Inventory `StockSaleRecordedV1` (cost per line, stock status `Issued`) or `StockSaleRefusedV1` (stock status `Failed` with the
   reason, *Retry stock* – as C7b); Engine completed / failed → accounting status (as C8b).

### 2.5 Accounting (`SALES_TAX_INVOICE_POSTED` v1 + Engine, C9a; allocations C9b)

Lines: `MetalValue`, `ValueAddition`, `MakingCharges`, `StoneValue`, `HallmarkCharges`, `ServiceCharges` (Cr, per item category),
`Discount` (Dr, per item category), `CGST` / `SGST` / `UTGST` / `IGST` / `Cess` (Cr), `RoundOffDebit` / `RoundOffCredit`, `Gross` (Dr party),
`Tendered` (Dr bank / cash of **that line's** account, Cr party – one line per money tender). Allocations (C9b): each adjusted AR number
with its amount, **Exact**. The Engine writes the open items, settles the invoice's debit item with the journal's own tender credit items,
then applies the AR allocations to what remains; a credit sale leaves the rest open as an `Invoice` item with the due date. Walk-in sales
post to the walk-in party (its open item is always fully settled – credit is refused for walk-ins, M18).

### 2.6 Stock and COGS (Inventory)

Consumer `SalesInvoicePostedV1` (idempotent by invoice id, unique source): stock document `Sale` (`SL/…` from the Inventory numbering
settings), one `SaleIssue` movement per piece at its `cost_total`, piece → `Sold`, reservation closed; outbox `StockIssuedForSaleV1`
(`STOCK_ISSUED_FOR_SALE`: `CostOfSales` Dr / `InventoryIssued` Cr per item category, no party) and the answer to Sales. A piece not reserved
for this invoice (should not happen – reserved pieces cannot be moved) → refused, nothing issued.

### 2.7 Order invoicing (C9b)

- **Custom:** order in `Ready` (or `InProduction` with the piece received); the cashier scans the made piece and picks the order line;
  making / wastage from the order line; rate `Locked` for the purity's remaining locked weight (lock net weight − already invoiced), the
  excess at the board rate (line shows both parts). Unfixed orders use the board rate.
- **Stock Reservation:** the order's pieces are taken over by the invoice (`Reserve` with `take_over_from = sales.order/{id}`), no gap.
- **Repair:** service line (charge, the order's service tax code), no piece.
- **Advance adjustment:** default = the order's AR advances still open (Engine `OpenItems`); any open advance of the customer may be chosen;
  Σ adjusted ≤ min(open, invoice total). The rest of an advance stays open (refund in C10).
- Order line `invoiced_invoice_id`; order `PartlyInvoiced` / `Invoiced` when all lines are invoiced; `advance_held` reduced by the adjusted amount.

### 2.8 Permissions and gRPC

| Key | Use |
|---|---|
| `sales.invoice.view|create|post|export|print` | plan §9.2 (`create` saves drafts and cancels own drafts; `post` submits / posts) |
| `sales.invoice.override-rate` | rate different from the board / locked rate |
| `sales.invoice.discount` | discount on making |
| `sales.invoice.credit` | *Credit* tender (C9b) |
| `sales.order.print` | order and advance receipt print (C9b) |

Client `nexora-sales` adds no key in C9a (reserve / release / stock view and receivables lookup exist); C9b uses the same keys. Inventory's
consumer needs no new key. Engine: no new key.

### 2.9 Frontend

`App/src/domains/sales/*`: `InvoicesPage` (list, filters, export), `NewInvoiceDrawer` (client screen: customer select defaulting to the
branch's walk-in, name / mobile for walk-in, invoice date (today, read-only), payment select = first tender; line grid with tag input –
Enter / scanner adds a line and focuses the next –, rate ₹/g (editable with the key), wastage % and making ₹/g from the category, stones,
HUID charge, line value; *Add item*; footnote *"Rates default to today's board rate by karat and can be overridden per line…"*; live summary
from the preview; *Split payment* adds tenders; *Post invoice*), `InvoiceDetailDrawer` (lines, tenders, approval, stock / accounting status,
*Retry stock*, *Print*), `invoicePrint.ts` (GST tax invoice). C9b: *Invoice order* from the order detail, tender *Advance* / *Credit*, order /
advance receipt print. Functions ≤ 30 lines, no new npm packages.

## 3. Code affected

### 3.1 Within C9
`Api/src/Services/Sales/*` (invoices, price engine), `App/src/domains/sales/*`, help content, new test suite.

### 3.2 Changes outside C9 scope – **each needs its own approval** (§7)

| Item | Where | Change | Sub |
|---|---|---|---|
| **E-C9-1** | Contracts | `Sales/SalesEvents.cs`: `SalesInvoicePostedV1` (invoice, branch, pieces); `Inventory/…`: `StockSaleRecordedV1`, `StockSaleRefusedV1`; `AccountingSourceEvents.cs`: `SalesTaxInvoiceAccountingPostedV1(Document, Lines, Allocations)`, `StockIssuedForSaleV1(Document, Lines)`; `AccountingComponentLine` + optional `BankAccountId` (last positional parameter, default null – older payloads unchanged) | a |
| **E-C9-2** | Accounting Configuration (data) | `accounting-events.json`: `SALES_TAX_INVOICE_POSTED` v1 (components §2.5; roles `PartyControl`, `BankAccount`; dimensions branch, partyCategory, itemCategory, paymentMethod) and `STOCK_ISSUED_FOR_SALE` v1 (`CostOfSales` Dr, `InventoryIssued` Cr; dimensions branch, itemCategory) | a |
| **E-C9-3** | Accounting Engine | Codes, `From(...)`, handlers; `IsCustomerEvent` includes the invoice; role `BankAccount` resolved **per line** (`line.BankAccountId ?? document.BankAccountId`, each id checked active); **in-journal settlement** of the event's own opposite party items (new payload flag `SettleOwnItems`, used only by the invoice), then allocations Exact; posting exception reasons unchanged | a (b: allocations exercised) |
| **E-C9-4** | Inventory | Consumer `SalesInvoicePostedV1` → stock document type `Sale` (`SL/{FY:yy-yy}/{SEQ:4}` setting `numbering.stock-sale.format`), `SaleIssue` movements, piece `Sold`; outbox `StockIssuedForSaleV1`, answers; migration `SaleDocuments` (`ck_stock_documents_type` + `Sale`, §21) | a |
| **E-C9-5** | Inventory | `ReserveRequest` + `take_over_owner_type`, `take_over_owner_id`: pieces reserved by that owner move to the new owner in one transaction (no expiry change unless asked) | b |
| **E-C9-6** | Identity (configuration) | None expected (§2.8); re-checked in S1 | – |
| **E-C9-7** | User Administration | Menu `sales.invoices` (*Invoices*, `FileDoneOutlined`) in group *Sales* after *Orders* | a |
| **E-C9-8** | Workflow (configuration) | `Workflow:TransactionTypes`: `"sales.invoice": "Sales invoice"` | a |
| **E-C9-9** | Wiring | No new service; gateway route `/api/v1/sales/{everything}` covers invoices; runner suite `SalesInvoices` with outage cases; `Local_Development_Setup.md` | a |
| **E-C9-10** | App (outside `domains/sales`) | Both `routes.json`, route config, menu icon, help registry, `pdf-settings.json` `exports.sales-invoice` (and `exports.sales-order`, `exports.sales-advance` in C9b), amount-in-words helper (Indian grouping) in `shared/pdf` | a / b |
| **E-C9-11** | Closed suites | `AutoPosting` **AP-17** (invoice: split tenders, in-journal settlement, per-line bank accounts; a; allocations to AR, b) and **AP-18** (`STOCK_ISSUED_FOR_SALE`, a); `EventMapping` EM-01 (13 → 15); `Stock` (sale document / statuses if a count changes); `SalesOrders` (C9b order statuses); suites counting menu items, permission keys or Workflow types; Sample harness publishes the two new events | a / b |
| **E-C9-12** | Party | **No code change expected**: walk-in customer per branch and customer facts via `PartyLookup` (C1); verified in S1 | – |

**No user action expected** (no new database, secret or Identity client key); Identity restart not needed unless E-C9-6 finds a gap.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C9a-*`; baseline build 0 / 0; complete-suite baseline from G3-C8b | – |
| S1 | Contracts (E-C9-1); catalogue (E-C9-2); Engine per-line bank accounts, in-journal settlement, handlers (E-C9-3); AP-17 (a) / AP-18; `AutoPosting`, `EventMapping` green; E-C9-6 / E-C9-12 checks | – |
| S2 | Sales migration `Invoices` (§20); price engine additions; invoice drafts, reservations, pricing, approval (E-C9-8), posting, answers, lists, export, print data | – |
| S3 | Inventory sale consumer + COGS (E-C9-4); `Stock` green | – |
| S4 | Menu (E-C9-7), App *Invoices*, *New sale invoice* drawer, detail, GST invoice PDF, help (E-C9-10 a) | – |
| S5 | `SalesInvoices.Tests.ps1` SI-00..SI-09, closed suites (E-C9-11 a); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C9a** |
| S6 | Snapshot `YOA-pre-P4-C9b-*`; Inventory take-over (E-C9-5); Sales migration `InvoiceOrders` (§20 C9b); order lines, locked split, repair lines | – |
| S7 | Tenders *Advance* / *Credit*, AR allocations, order statuses, AP-17 (b) | – |
| S8 | App order invoicing, tenders, order / advance print (E-C9-10 b); SI-10..SI-14, closed suites (E-C9-11 b); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C9b** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `SalesInvoices.Tests.ps1` | SI-00..SI-09 (C9a; SI-09 Inventory / Engine stopped), SI-10..SI-14 (C9b; SI-14 outage) – `SalesInvoices.md` §6. Worked examples: **SI-1 = SI-CALC-01 posted (₹1,83,664.66, card)**, SI-2 split tender with advance adjustment, SI-3 locked rate with excess (X2) |
| `AutoPosting.Tests.ps1` | **AP-17:** `SALES_TAX_INVOICE_POSTED` – components per category, two tenders to two accounts, the invoice item settled in the same journal, AR allocation Exact (b), missing AR → posting exception; **AP-18:** `STOCK_ISSUED_FOR_SALE` – COGS per category; both idempotent on redelivery (X4) |
| closed suites | E-C9-11 |
| complete suite | every suite with `-IncludeOutageTests` at G3-C9a and G3-C9b |

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`; the suites above;
complete suite with outage tests (all green or each failure explained) at each G3. No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| M1 | Checkpoint size | **C9a (counter invoices, tenders, approval, stock, COGS, print) and C9b (order invoicing, advance adjustment, credit)**, each with its own G3; one G1 | One checkpoint C9 |
| M2 | Drafts | **Server-side drafts** created on the first tag (owner of the counter reservations, needed for approval); drafts are cancelled by the user or left (reservations lapse) | No drafts: post in one call (no reservation owner while the cashier scans) |
| M3 | Counter reservation | **With expiry (`inventory.reservation.minutes`) while drafting; without expiry from submit** | Without expiry from the first scan (abandoned drafts lock stock) |
| M4 | Invoice date | **Today (company time zone), not editable** – board rates are of today | Back-dating with a permission (prices at that day's rates) |
| M5 | Customer | **Default the branch's walk-in customer; walk-in needs name, mobile optional; a named customer (Customer / Both, active) for B2B / credit** | Customer record for every sale |
| M6 | Place of supply | **Named customer: its state / registration type; walk-in: the branch's own state (intra-state)** | Ask the state for every walk-in sale |
| M7 | Sellable stock | **Tagged pieces only** (C9); untagged lots by weight (bullion, coins) later | Lot sales by weight now |
| M8 | Piece weights on a line | **From the piece, read-only** | Editable with a reason |
| M9 | Rate | **Board rate of the line's karat on the invoice date; override per line with `sales.invoice.override-rate`, audited; below board by more than `sales.invoice.rate-override-tolerance-percent` → approval** | Overrides refused |
| M10 | Discount | **Per line on making charges (amount) with `sales.invoice.discount`; above `sales.invoice.max-discount-percent` of making → approval; taxable after discount; one company setting (not per role)** | Discount on the total; per-role limits |
| M11 | HUID rule (P4-Q17) | **Category `huid_required` + piece without HUID → 422 `piece.huid_missing` at add and post**; the HUID is printed | Warning only |
| M12 | Tenders (C9a) | **Cash / Card / UPI / Bank transfer / Cheque; one or several (split); Σ = total; each names a bank / cash account (cash → cash account, others → bank account, as AB-C8b-3) and an optional reference** | Card / UPI to fixed clearing accounts by mapping |
| M13 | Approval | **Workflow `sales.invoice` only when a reason exists (discount / override over the limits); no rule → automatic** | Every invoice through Workflow |
| M14 | Locked rate on order invoicing (P4-Q9, X2) | **Locked rate up to the remaining locked net weight per purity; excess at the invoice-date board rate; both parts shown** | Locked rate for the full weight |
| M15 | Custom-order piece | **The cashier scans the made piece and chooses the order line (no Purchasing lookup); category / purity must match the line** | Purchasing lookup of the job-receipt pieces |
| M16 | Stock Reservation order | **Invoice takes over the order's reservations (Inventory change E-C9-5, atomic)** | Release then reserve (gap where another counter can take the piece) |
| M17 | Partial invoicing | **Per order line; order `PartlyInvoiced` → `Invoiced`; no `Closed` status (an invoiced order is final)** | Whole order only; keep `Closed` |
| M18 | Credit tender | **C9b, named customers only, `sales.invoice.credit`; due date = invoice date + the customer's credit days (Party), else the invoice date; credit-limit check in C10** | Credit for walk-ins; limit check now |
| M19 | Advance adjustment | **Any open advance of the customer (default: the order's); amount ≤ open; Exact allocation by AR number; the rest stays an advance** | Only the order's advances |
| M20 | Accounting event identity | **New code `SALES_TAX_INVOICE_POSTED` v1** (F1, as Y3); `SALES_INVOICE_POSTED` v1 unchanged | Version 2 of `SALES_INVOICE_POSTED` (retires v1 under existing rules) |
| M21 | Invoice and settlement | **One event, one journal (P4-Q12): Dr party gross, tenders Dr bank / Cr party, settled in the same journal** – the customer ledger shows every sale | Tenders directly to bank without party lines (party line only for credit / advance) |
| M22 | Several bank accounts in one event | **Optional `BankAccountId` per component line (E-C9-1 / E-C9-3)** | One event per tender |
| M23 | Revenue split (P4-Q13) | **Separate components (metal, value addition, making, stones, hallmarking, service) per item category; the company maps them (one *Sales – jewellery* account by default)**; accountant confirmation of P4-Q13 due before **G3-C9a** | One revenue component |
| M24 | COGS | **Inventory publishes `STOCK_ISSUED_FOR_SALE` per invoice at the pieces' cost (independent journal, idempotent by invoice id)** | COGS inside the sales journal (Sales would need cost – refused: cost is Inventory's and hidden) |
| M25 | Numbering | **`SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}` (setting `numbering.sales-invoice.format`), gapless per branch and year, at posting** | Per company |
| M26 | Posted invoice changes | **Immutable (repository + trigger); corrections by return (C10)**; drafts and pending invoices can be cancelled (reservations released) | Cancel of posted invoices with reversal |
| M27 | Stock refusal after posting | **Shown as stock status *Failed* with the reason and *Retry stock* (as C7b); the invoice stays posted** | Hold the accounting event until the stock answer |
| M28 | Invoice print | **Client-side PDF (PDFMake, `exports.sales-invoice`): company / branch GSTIN, customer GSTIN (unmasked on the tax invoice – legal content) / state, HSN, weights, purity, HUID, rate, components, taxes, amount in words, logo from `docs/reference`** | Server-side PDF |
| M29 | Personal data on invoices | **Walk-in name / mobile stored on the invoice; mobile shown only on the invoice screens and print, masked in lists / exports / audit** | Not stored |
| M30 | Permission keys | **§2.8; `sales.order.print` registered in C9b** | `print` under `view` |
| M31 | Settings (data, defaults to be confirmed by the client) | **`numbering.sales-invoice.format`, `sales.invoice.max-discount-percent` (default 10), `sales.invoice.rate-override-tolerance-percent` (default 2), existing `sales.invoice.round-off`; Inventory `numbering.stock-sale.format`** | Other defaults |
| M32 | Deployment wiring | **Local Development only** (as L28) | Docker and production gateway now |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Revenue split or GST on making / hallmarking differs from the client's practice (P4-Q13) | Components and tax codes are mappings / data; accountant confirmation before G3-C9a |
| Same piece scanned at two counters | Reservation in Inventory (row lock); second scan 409 `stock.piece_reserved` (X3) |
| Board rate not entered today | 422 `rate.missing` at add / post; help explains the order of work |
| Engine changes (per-line bank, in-journal settlement) touch posting for other events | New behaviour only for lines that carry a bank id and events with the flag; AutoPosting suite (all AP cases) at S1 |
| Revenue and COGS journals drift | Separate idempotent events keyed by the invoice id; reconciliation in C11 (X6) |
| Rounding of tax per group differs between preview and posting | One pricing service; SI-02 compares preview and posted figures |
| KYC / cash limits not enforced before C10 | Documented in the sprint file and help; C10 applies them to invoices |
| Large checkpoint | M1 split with two G3 gates |

## 9. Close-out

Stop for **G3-C9a** after S5 and for **G3-C9b** after S8 with results, deviations and remaining risks. C10 is not started without the user's
go-ahead.

---

© 2026 NEXORA. All rights reserved.
