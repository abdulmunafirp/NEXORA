This file defines **Sales Invoices** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C9 (Sprint 22), sub-checkpoints **C9a** (counter invoices from tagged stock, rate override, discount, HUID rule, money tenders, approval, posting, stock issue and COGS, *New sale invoice* screen, GST invoice print) and **C9b** (invoicing sales orders, locked rate with tolerance, reservation take-over, repair lines, advance adjustment, credit, order / advance print) – `Phase4_C9_Task_Plan.md` M1 |
| Service | **Sales** (existing, 7241 / 7242, `nexora_sales`); changes in Inventory (sale issue, COGS event, reservation take-over), Accounting Configuration (catalogue), Accounting Engine (per-line bank accounts, in-journal settlement), Workflow and User Administration (configuration / seed) |
| Depends on | `Phase4_Overview.md` §4, `SalesOrders.md` (price engine, orders, rate locks, advances), `PartyMaster.md` (walk-in customer per branch, credit days), `TaxConfiguration.md` (`TaxService.Resolve`, Outward), `InventoryMasters.md` (categories, HUID flag, HSN / tax code), `BoardRates.md`, `StockManagement.md` (pieces, reservations, issues, valuation), `AccountingEventMapping.md`, `ReceivablesPayables.md` |
| Client screens | `docs/Customer/SalesInvoice.png` – *New sale invoice*: customer *Walk-in Customer · Retail*, invoice date, payment *Card*; line grid *Item, Category, Karat, Gross g, Net g, Rate ₹/g, Wastage %, Making ₹/g, Stones ₹, HUID ₹, Line value*; *Add item*; note *"Rates default to today's board rate by karat and can be overridden per line. GST 3% split equally into CGST and SGST (intra-state)."*; summary *Metal value (12.400 g net · 11.358 g fine) ₹1,64,424.00, Wastage / value addition ₹8,221.20, Making charges ₹5,580.00, Stones ₹0.00, Hallmarking (HUID) ₹90.00, Taxable value ₹1,78,315.20, CGST ₹2,674.73, SGST ₹2,674.73, Invoice total ₹1,83,664.66*; *Cancel* / *Post invoice* |
| Decisions | P4-Q9 (lock + tolerance), P4-Q12 (one event with tenders), P4-Q13 (revenue split – accountant confirmation before G3-C9a), P4-Q16 (walk-in), P4-Q17 (HUID), P4-Q23 (`SI/{branch}/{FY}/{seq}`); C9 decisions M1–M32 in `Phase4_C9_Task_Plan.md` §7 |
| Status | Written 2026-12-23, approved at G1-C9 (2026-12-23); C9a closed at G3-C9a (2026-12-23), C9b at G3-C9b (2026-12-24). Physical design: `Phase4_Database_Design.md` §20–§21 |
| Not in this file | Sales returns, customer receipts, refunds of unused advances, credit-limit check, KYC and cash-limit rules (C10, `SalesReturnsAndReceipts.md`); sales register, GST summary, dashboard tiles (C11 / C12); old-gold exchange (C14); sale of untagged lots by weight (M7) |

---

## 1. Pricing on the invoice (additions to `SalesOrders.md` §1)

### 1.1 Concepts

| Term | Meaning |
|---|---|
| **Rate source** | Per line: `Board` (board rate of the karat on the invoice date), `Override` (typed rate, `sales.invoice.override-rate`), `Locked` (C9b: the order's lock up to its remaining locked weight; the excess at the board rate) |
| **Discount** | An amount per line taken off the **making charges** (`sales.invoice.discount`); the taxable value is after discount |
| **Approval reason** | Discount above `sales.invoice.max-discount-percent` of the line's making, or an override below the board rate by more than `sales.invoice.rate-override-tolerance-percent` |
| **Tender** | One way the customer pays: `Cash`, `Card`, `Upi`, `BankTransfer`, `Cheque` (C9a), `Advance`, `Credit` (C9b) |

### 1.2 Formula (changes only)

```
metal_value    = net_wt × rate                                  (Board / Override)
               = min(net_wt, lock_left) × locked_rate
                 + max(0, net_wt − lock_left) × board_rate      (Locked, C9b; lock_left = locked net wt − already invoiced, per purity)
making_net     = making − discount                              (discount ≤ making)
line_value     = metal_value + value_addition + making_net + stones + hallmarking   (value addition on the full metal value)
service line   = charge (repair, C9b; the order's service tax code)
taxable, tax, round-off, total: as SalesOrders.md §1.2 (tax rounded per tax group)
```

### 1.3 Worked example SI-1 (exit criterion X1, posted)

Walk-in customer of branch B1, intra-state, two tagged 22K chains of 6.200 g net each (no stones, HUID set), board rate ₹13,260/g,
category wastage 5 %, making ₹450/g, hallmark ₹45 per piece, tender *Card* ₹1,83,664.66:

| Figure | Amount |
|---|---|
| Metal value (12.400 g net · 11.358 g fine) | 1,64,424.00 |
| Wastage / value addition | 8,221.20 |
| Making charges | 5,580.00 |
| Hallmarking (HUID) | 90.00 |
| Taxable value | 1,78,315.20 |
| CGST / SGST (1.5 % each, per tax group) | 2,674.73 / 2,674.73 |
| **Invoice total** | **1,83,664.66** |

Journal (`SALES_TAX_INVOICE_POSTED`): Dr walk-in customer 1,83,664.66; Cr sales components and output taxes as above; Dr the card bank
account 1,83,664.66, Cr walk-in customer 1,83,664.66; the invoice's open item is settled in the same journal. COGS journal
(`STOCK_ISSUED_FOR_SALE`): Dr cost of sales, Cr inventory, at the two pieces' cost.

### 1.4 Worked example SI-2 (split tenders with advance adjustment, C9b – X8)

Named customer with advances `AR/26-27/0001` ₹40,000 and `AR/26-27/0002` ₹20,000; the SI-1 goods (total ₹1,83,664.66). Tenders:
*Advance* ₹60,000 (both ARs), *Card* ₹1,00,000, *Cash* ₹23,664.66. Journal: Dr customer 1,83,664.66; Cr components and taxes; Dr card bank
1,00,000.00 / Cr customer; Dr cash 23,664.66 / Cr customer; the invoice item is settled by the two tender items (₹1,23,664.66) and by the
allocations to AR/0001 ₹40,000 and AR/0002 ₹20,000 (exact) – invoice item and both advances end fully settled.

### 1.5 Worked example SI-3 (locked rate with excess, C9b – X2)

Order WO-1 (`SalesOrders.md` §2.4) locked 44.000 g of 22K at ₹13,260. The made piece weighs 45.500 g net; the board rate on the invoice date
is ₹13,400. Metal value = 44.000 × 13,260 + 1.500 × 13,400 = 5,83,440.00 + 20,100.00 = **₹6,03,540.00**; wastage and making from the order
line; lock left after posting 0.000 g. An unfixed order uses 45.500 × 13,400.

### 1.6 Business rules

| # | Rule |
|---|---|
| SI-P1 | The invoice date is today in the company time zone (M4); the board rate of each line's karat on that date is required (422 `rate.missing`) |
| SI-P2 | Rate override needs `sales.invoice.override-rate` (403 otherwise), is audited with board and new rate; above the board rate never needs approval |
| SI-P3 | Discount needs `sales.invoice.discount` (403), ≤ the line's making (400 `sales.invoice.discount_invalid`), audited |
| SI-P4 | Preview and saved figures are produced by the same server code; the browser never computes a posted figure |
| SI-P5 | Posting re-prices at the stored rates (board rates are not re-read after approval); tax is re-resolved and a change refuses the posting (409 `tax.changed`, as C5) |

---

## 2. Sales invoices

### 2.1 Key entities

| Entity | Content |
|---|---|
| **Sales invoice** | Branch, customer (walk-in or named) with snapshot, walk-in name / mobile, invoice date, year, number (at posting), status, rate version ids, totals (components, taxable, taxes, round-off, total), approval reasons, stock status / document, accounting status / journal, order id (C9b) |
| **Invoice line** | Kind `Piece` (tag), `OrderPiece` (C9b: tag + order line), `Service` (C9b: repair); piece facts (tag, category, karat / purity, gross / stone / net / fine weight, HUID), rate source and rate(s), wastage %, making basis / value, discount, stones, hallmarking, components, tax code / HSN, line value, cost (from Inventory's answer, never shown without `inventory.cost.view`) |
| **Tender** | Mode, amount, bank / cash account (money tenders), reference (card / UPI / cheque), adjusted AR number (Advance), due date (Credit) |

### 2.2 Workflow / process

```
Draft ──post──► (approval reason?) ──no──► Posted
  │                    └─yes─► PendingApproval ──approved──► Posted
  │                                         └──rejected──► Draft (reason shown)
  └──cancel──► Cancelled (reservations released)
Posted: stock Pending → Issued | Failed (Retry stock);  accounting Pending → Posted | Failed
```

1. The first tag creates the draft; each tag is reserved in Inventory with expiry (owner `sales.invoice`); removing a line releases it;
   saves extend the reservation.
2. *Post invoice*: validation, customer and period checks, pieces re-reserved **without expiry**, pricing, approval reasons.
3. Posting (one transaction): number `SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}`, snapshot, `Posted`, audit, outbox `SalesInvoicePostedV1` (Inventory)
   and `SalesTaxInvoiceAccountingPostedV1` (Engine).
4. Inventory issues the pieces (`Sale` document, `SaleIssue`, `Sold`), publishes the COGS event and answers with the cost per line.

### 2.3 Business rules

| # | Rule |
|---|---|
| SI-R1 | Customer: default the branch's walk-in customer (name required, mobile optional, 10 digits when given); a named customer is Customer / Both and active (400 `sales.invoice.customer_invalid`) |
| SI-R2 | Place of supply: named customer's state and registration type; walk-in = the branch's own state |
| SI-R3 | Only tagged pieces in stock of the invoice's branch (400 `sales.invoice.line_invalid` for another branch / unknown tag; 409 `stock.piece_reserved` for a piece reserved by another owner or sold) |
| SI-R4 | HUID: a piece of a category with `huid_required` and no HUID is refused at add and at post (422 `piece.huid_missing`) |
| SI-R5 | Σ tenders = invoice total (400 `sales.invoice.tender_mismatch`); amounts > 0; cash → cash account, other money modes → bank account (400 `sales.invoice.account_invalid`); one tender at least |
| SI-R6 | Approval only with a reason (§1.1); Workflow type `sales.invoice`; no matching rule → approved at once; the approver's decision is audited |
| SI-R7 | Posted invoices, their lines and tenders cannot be updated or deleted (repository + DB trigger); corrections by sales return (C10) |
| SI-R8 | A draft can be cancelled by a user with `sales.invoice.create`; a pending invoice only by the approver's rejection |
| SI-R9 | Walk-in mobile and customer GSTIN are personal / sensitive: masked in lists, exports and the audit; shown on the invoice screens and the print |
| SI-R10 | C9b: an order line is invoiced once; the piece's category and purity must match it (400 `sales.invoice.order_line_mismatch`); the order must be `Ready` or `InProduction`, not cancelled / pending |
| SI-R11 | C9b: *Advance* tender amount ≤ the AR's open amount and Σ ≤ the invoice total; only the customer's own advances |
| SI-R12 | C9b: *Credit* only for a named customer with `sales.invoice.credit`; due date = invoice date + the customer's credit days |

---

## 3. Stock issue and COGS (Sales → Inventory, C9a)

Inventory consumes `SalesInvoicePostedV1` (idempotent by invoice id): stock document `Sale` numbered from `numbering.stock-sale.format`
(`SL/{FY:yy-yy}/{SEQ:4}`), one `SaleIssue` movement per piece at its `cost_total`, piece `Sold`, reservation closed; answers
`StockSaleRecordedV1` (document number, cost per line) or `StockSaleRefusedV1` (reason); publishes `STOCK_ISSUED_FOR_SALE` with
`CostOfSales` / `InventoryIssued` per item category (no party). C9b: `Reserve` with *take over from* moves a Stock Reservation order's
pieces to the invoice in one transaction.

---

## 4. Accounting events

### 4.1 `SALES_TAX_INVOICE_POSTED` v1 (new – `SALES_INVOICE_POSTED` v1 stays unchanged, M20)

| Component | Sides | Typical mapping |
|---|---|---|
| `MetalValue`, `ValueAddition`, `MakingCharges`, `StoneValue`, `HallmarkCharges`, `ServiceCharges` (per item category) | Cr | *Sales – jewellery* (one account by default; split per component / category without code, P4-Q13) |
| `Discount` (per item category) | Dr | *Discount allowed* or the sales account |
| `CGST`, `SGST`, `UTGST`, `IGST`, `Cess` | Cr | Output tax accounts |
| `RoundOffDebit` / `RoundOffCredit` | Dr / Cr | Round-off |
| `Gross` | Dr | *PartyControl* (customer) → **Invoice** open item, reference = the invoice number, due date |
| `Tendered` (one line per money tender, with its bank / cash account) | Dr / Cr | Dr *BankAccount* (the line's account), Cr *PartyControl* – settles the invoice item in the same journal |

Allocations (C9b): each adjusted `AR/…` with its amount, **Exact**. Document type `SalesInvoice`, party = customer (walk-in party for walk-ins),
dimensions branch, partyCategory, itemCategory, paymentMethod (of the first tender).

### 4.2 `STOCK_ISSUED_FOR_SALE` v1 (new, Inventory)

| Component | Sides | Typical mapping |
|---|---|---|
| `CostOfSales` (per item category) | Dr | Cost of goods sold |
| `InventoryIssued` (per item category) | Cr | Inventory (by category role) |

Document type `StockSale`, number = the `SL/…` document, narration *"COGS for SI/…"*.

---

## 5. API, permissions, settings, screens

| Endpoint (`/api/v1/sales/…`) | Permission |
|---|---|
| `POST price/preview` | adds `sales.invoice.create` |
| `GET invoices` (filters status / customer / dates / branch), `GET invoices/{id}`, `GET invoices/export` | `sales.invoice.view` (export `sales.invoice.export`) |
| `POST invoices`, `PUT invoices/{id}` (draft), `POST invoices/{id}/cancel` (draft) | `sales.invoice.create` |
| `POST invoices/{id}/post`, `POST invoices/{id}/retry-stock` | `sales.invoice.post` |
| `GET invoices/{id}/print` (print data) | `sales.invoice.print` |
| `GET form/walk-in?unitId`, `form/pieces?unitId&tagNo&for=invoice`, `form/bank-accounts?unitId` | `sales.invoice.view` |
| `GET form/open-advances?customerId&unitId` (C9b) | `sales.invoice.view` |
| `GET orders/{id}/print`, `GET orders/{id}/advances/{advanceId}/print` (C9b) | `sales.order.print` |
| Workflow levels of type `sales.invoice` | Workflow approver configuration |

| Setting (per company) | Default (to be confirmed by the client) |
|---|---|
| `numbering.sales-invoice.format` | `SI/{BRANCH}/{FY:yy-yy}/{SEQ:4}` |
| `sales.invoice.max-discount-percent` | 10 (% of making) |
| `sales.invoice.rate-override-tolerance-percent` | 2 |
| `sales.invoice.round-off` | false (exists) |
| `numbering.stock-sale.format` (Inventory) | `SL/{FY:yy-yy}/{SEQ:4}` |

**Screens:** *Sales → Invoices* (`/sales/invoices`, `FileDoneOutlined`): list with status, stock and accounting tags; **New sale invoice
drawer = client screen** (tag / scanner input per line, rate editable only with the key, totals from the preview, *Split payment*, *Post
invoice*); detail drawer (lines with HUID, tenders, approval, stock document, journal, *Retry stock*, *Print*); GST tax invoice PDF
(`exports.sales-invoice`, logo from `docs/reference`, amount in words). C9b: *Invoice order* on the order detail, tenders *Advance* / *Credit*,
order and advance receipt PDF. Help per screen.

---

## 6. Acceptance criteria (`SalesInvoices.Tests.ps1`)

| Id | Sub | Criterion |
|---|---|---|
| SI-00 | a | Schema (tables, checks, guards, grants), keys, settings, menu *Invoices*, Workflow type `sales.invoice`; catalogue 15 events; Inventory `Sale` document type |
| SI-01 | a | **SI-1 posted:** figures = preview = §1.3; `SI/B1/26-27/0001` then `0002` gapless; revenue journal as §1.3 with the invoice item settled; pieces `Sold`, stock document `SL/…`, COGS journal at cost; statuses *Posted / Issued / Posted* |
| SI-02 | a | Drafts: tag reserved with expiry (owner `sales.invoice`); the same tag on another draft 409; line removal and draft cancel release; lapsed reservation re-reserved at post, taken piece 409 and nothing numbered |
| SI-03 | a | Validation: walk-in name, customer rules, piece of another branch, sold piece, HUID missing 422, `rate.missing` 422, tender mismatch, account rule; fields in the 400 answers |
| SI-04 | a | Override and discount: 403 without keys; within limits posted at once (audited); over limits `PendingApproval` → approve → posted; reject → Draft with reason; no rule → automatic |
| SI-05 | a | Split tenders card + cash (two accounts → two bank lines), named B2B customer inter-state → IGST, round-off on → `RoundOff*` component |
| SI-06 | a | Immutability with direct SQL as the runtime role (posted invoice, lines, tenders); print data (HUID, HSN, GSTINs, amount in words source data) |
| SI-07 | a | Permissions on every endpoint, branch scope (404), masking of mobile / GSTIN in list, export and audit, cost never returned without `inventory.cost.view` |
| SI-08 | a | Idempotency: redelivered `SalesInvoicePostedV1` and accounting events → one stock document, one COGS journal, one revenue journal (X4) |
| SI-09 | a (outage) | Inventory stopped: add line / post 503, nothing numbered; Engine stopped: posts, accounting *Pending* → *Posted* after restart; Inventory stopped after posting: stock *Pending* → *Issued* after restart |
| SI-10 | b | Custom order: **SI-3** locked split; unfixed order at the board rate; order `PartlyInvoiced` → `Invoiced`; order-line mismatch 400; line invoiced twice 409 |
| SI-11 | b | Stock Reservation order taken over without release (no other counter can reserve meanwhile); Repair order service line with its tax code |
| SI-12 | b | **SI-2** advance adjustment: allocations exact, both ARs settled, `advance_held` reduced; above open 400; another customer's AR refused |
| SI-13 | b | Credit: named customer with the key → Invoice open item with due date; walk-in or without key refused |
| SI-14 | b (outage) | Engine stopped with advance adjustment → *Pending* → *Posted* with allocations; Inventory stopped at take-over → 503, nothing numbered |

Closed suites: **AP-17** (`SALES_TAX_INVOICE_POSTED`: per-line bank accounts, in-journal settlement; AR allocations in C9b), **AP-18**
(`STOCK_ISSUED_FOR_SALE`), EM-01 (13 → 15 definitions), `Stock` (sale document type), `SalesOrders` (C9b statuses), suites counting menu
items, permission keys or Workflow types.

---

## As-built

### C9a (Sprint 23 – counter invoices of tagged pieces)

| Id | As built | Reason |
|---|---|---|
| AB-C9a-1 | REST under `/api/v1/sales/invoices`: list, `export` (`sales.invoice.export`), get, `{id}/print` (`sales.invoice.print`), `preview`, create, update, `{id}/cancel` (`sales.invoice.create`), `{id}/post`, `{id}/retry-stock` (`sales.invoice.post`); `GET form/walk-in?unitId` and `GET form/invoice-piece?unitId&tagNo[&invoiceId]` (`sales.invoice.view`). `form/options`, `customers`, `bank-accounts` and `rates` are shared with orders: the endpoint needs a login and the service checks `sales.order.view` or `sales.invoice.view` | One drawer per document type; the counter needs the piece behind a tag (with its availability to this draft) and the branch's walk-in customer |
| AB-C9a-2 | The invoice preview is `POST invoices/preview` (`sales.invoice.create`), not `price/preview`: the same pricing as the save (board rate of the invoice date, category defaults, override, discount, GST, round-off, approval reasons) without reservations; the walk-in name and tenders are not required for a preview | The figures on the screen are the figures the save stores (§6 SI-01: preview = draft = 1,83,664.66) |
| AB-C9a-3 | Contracts: `SalesTaxInvoicePostedV1` (Inventory issues the pieces) and `SalesTaxInvoiceAccountingPostedV1` (event `SALES_TAX_INVOICE_POSTED`); `AccountingComponentLine.BankAccountId` lets each tender line name its bank / cash account, and the Engine settles the invoice's own receivable item inside the same journal (`SettleOwnItems`) | Split tenders post to several accounts in one journal; the paid part of the invoice is settled at once |
| AB-C9a-4 | Inventory: reservation rows stay immutable, so a renewal releases the old row (reason `Owner`) and writes a new one; the owner asking with expiry also puts an expiry on its own hold without one | Draft saves renew the hold; an invoice returned to Draft (AB-C9a-7) holds with expiry again (M3) |
| AB-C9a-5 | Making, wastage and hallmark come from the category defaults; `line_value` = taxable + tax; extra invoice columns `stock_status`, `stock_document_number`, `stock_message`, `accounting_status`, `journal_id`, `journal_number`, `accounting_message` (the posted-invoice guard lets only these and `modified_*` change) | Answers of Inventory and the Engine are shown on the invoice without changing its figures |
| AB-C9a-6 | *Post invoice* uses the tenders and accounts as the draft saved them (checked against the Engine at save), so an invoice posts while the Engine is down: accounting `Pending` → `Posted` when it returns (SI-09); Inventory down at posting → 503, nothing numbered | The Engine is not needed at the counter once the draft is saved; the stock check is |
| AB-C9a-7 | Approval: an approved invoice whose posting is then refused (period closed, GST changed) returns to Draft with the reason; a rejection returns to Draft with the comment; in both cases the pieces are held again with expiry. Approval reasons name the line and the limit, e.g. *Discount line 1: 17.92% of making (limit 10%)* | The cashier sees why; an abandoned rejected draft does not lock stock |
| AB-C9a-8 | Cancel releases the reservations synchronously (Inventory down → 503, nothing changes) | No draft is cancelled while its pieces stay held |
| AB-C9a-9 | Every invoice save writes the invoice row (modification stamp), so a save that changes only lines or tenders still gives a new row version (stale version → 409 `concurrency_conflict`) | Found by SI-02; lines and tenders live in their own tables |
| AB-C9a-10 | The SI-1 revenue journal has 9 lines: Cr metal value, value addition, making, hallmark (per category), Cr CGST, Cr SGST, Dr receivable, and the card tender Dr bank / Cr receivable | Components come from the `SALES_TAX_INVOICE_POSTED` mappings; totals as §1 |
| AB-C9a-11 | Screens: *Sales → Invoices* (menu `sales.invoices`, icon `FileDoneOutlined`), *New sale invoice* drawer (tag scanner, items, totals from the server preview, tenders up to 10 with *Split payment*), invoice view with *Retry stock* and *Print tax invoice* (pdfmake, export key `sales-invoice`, amount in words in lakh / crore); cost column only with `inventory.cost.view`; help page | Client screens of §5 |
| AB-C9a-12 | The Sample harness publishes `SalesTaxInvoicePostedV1` (Development) for the redelivery test SI-08 | Redelivery with a new event id cannot be produced through the API |
| AB-C9a-13 | Observation (C8 code, not changed): a sales order save that changes only its lines keeps the order's row version, so a stale order version is accepted in that case | Same cause as AB-C9a-9; fixed in C9b (AB-C9b-12) |

### C9b (Sprint 24 – order invoices, advance adjustment, credit)

| Id | As built | Reason |
|---|---|---|
| AB-C9b-1 | An invoice names its order (`orderId`; `orderNumber` stored); each line names an order line (`orderLineId`). Line kinds `Piece` (counter), `OrderPiece` (tagged piece for an order line) and `Service` (repair, no piece); a posted order line is on one posted invoice line only (`ux_sales_invoice_lines_order_line`). Invoiceable orders: `Ready`, `InProduction`, `PartlyInvoiced` (a Confirmed Stock Reservation order is first marked ready). Errors 400 `sales.invoice.order_invalid` (unknown, other branch, unnumbered), 400 `customer_invalid` (not the order's customer), 400 `order_line_mismatch` (repair line with a tag, wrong reserved piece, category / purity differ), 409 `order_line_invoiced`, 409 `sales.status_invalid` | §2.3; one source of truth for what an order line still owes |
| AB-C9b-2 | Order lines give making, wastage, hallmark, stones (unless typed), tax code and HSN. Rate-fixed orders (SI-3): `lockedWeight = min(net, locked − already invoiced)` of the purity at the lock rate, the excess at the board rate (`rateSource = Locked`, `lockedRate`, `lockedWeight` stored); a rate typed on a locked line is 400 `line_invalid` (checked after the 403 override-key check). Unfixed orders price at the board rate | §1.5; the customer's rate protection cannot be overridden at the counter |
| AB-C9b-3 | Posting marks the order lines invoiced (`invoiced_invoice_id`, `invoiced_at`, set once by trigger), adds the locked weight to `sales_order_rate_locks.invoiced_weight` (increase only, guard trigger, column grant), sets the order `PartlyInvoiced` / `Invoiced` and audits `sales.order.invoiced`; an order with an invoiced line cannot be cancelled | Order progress is derived from posted invoices only |
| AB-C9b-4 | Inventory take-over (migration `ReservationTakeOver`): reserving a piece held by another owner with `takeOverFrom` (owner type and id) releases that hold with reason `TakenOver` and writes the new one in the same transaction, so one active hold exists throughout. Order pieces are held by the invoice without expiry; removing the line or cancelling the draft hands Stock Reservation pieces back to the order (`sales.order`), others are released | No counter can reserve the piece between release and reserve (E-C9-5); reservation rows stay immutable (AB-C9a-4) |
| AB-C9b-5 | Repair orders: one `Service` line per order line at its service charge with the category's tax code; no rate, discount or piece; a repair-only invoice has stock status `None` and publishes no stock event | Inventory has nothing to issue; the invoice must not wait for an issue that never comes |
| AB-C9b-6 | Tender `Advance` (`advanceNumber`, no account): only for a named customer; the AR must be among the customer's open advances in the Engine (`GET /api/v1/sales/form/open-advances?customerId&unitId`, `sales.invoice.view`) and the advances of one AR together ≤ its open amount; 400 `advance_invalid` on `tenders[i].advanceNumber`. Posting sends them as `Allocations` of `SALES_TAX_INVOICE_POSTED` (Exact, by AR number); the revenue journal carries only money tenders (SI-2: 10 lines, one Cr customer 1,23,664.66), the advances settle through allocations | §1.4; advances were already journalled when received |
| AB-C9b-7 | On posting, each adjusted order advance gets `adjusted_amount` (increase only, trigger) and the order's `advance_held` is reduced | X8; the order shows what is still held |
| AB-C9b-8 | Tender `Credit` (no account): named customers only (400 `credit_invalid`), key `sales.invoice.credit` (403 `credit_denied`) — a draft saved by a user with the key can be posted by a clerk with the same credit amount; due date = invoice date + the customer's credit days (Party), recomputed at posting; `dueDate` on the invoice and `SALES_TAX_INVOICE_POSTED`, so the Engine's Invoice item stays open (`PartlyAllocated` when other tenders settle part of it) with that due date | M18; credit-limit check in C10 |
| AB-C9b-9 | Advance and Credit tenders are checked at draft save; posting uses the stored tenders, so an invoice with an advance adjustment posts while the Engine is down (accounting `Pending` → `Posted` with the allocations, SI-14) | Same as AB-C9a-6 |
| AB-C9b-10 | Print data `GET orders/{id}/print` and `GET orders/{id}/advances/{advanceId}/print` (`sales.order.print`, registered in C9b; 409 for an unnumbered order); client PDFs *Order* (`sales-order`) and *Advance receipt* (`sales-advance`) in `pdf-settings.json` | M30 |
| AB-C9b-11 | Screens: *Invoice order* on the order view opens the invoice drawer prefilled from the order (uninvoiced lines; tenders Advance + Cash when an advance is held), order customer read-only, tag scanner matching Custom lines by category and purity, tender modes Advance (open advances list) and Credit (only with the key); the order view shows the invoiced lines and the invoiced weight of the lock; advance column *Print* and adjusted amount; help *Invoice an order* | Client screens of §5 |
| AB-C9b-12 | AB-C9a-13 fixed: every sales order save writes the order row (`ExpectVersion` with a modification stamp), so a line-only save gives a new row version and a stale version is 409 `concurrency_conflict` (SO-02) | Approved at G3-C9a |
| AB-C9b-13 | New migrations: Sales `InvoiceOrders` (columns, checks, indexes, guard functions `guard_sales_order_line`, `guard_sales_order_rate_lock`, `guard_sales_order_advance`, grant on `invoiced_weight`), Inventory `ReservationTakeOver` | Database design §20–§21 |

---

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, mappings, making / wastage / hallmark defaults, board rates, tax rates, number formats, approval levels, discount limits or tolerances in business logic; they are mappings, category defaults, board rates, tax codes, settings and Workflow rules
- Sales never writes GL: it publishes accounting events; COGS comes from Inventory; every figure shown as a total comes from the server price engine
- Posted invoices, their lines and tenders cannot be updated or deleted (repository + DB trigger)
- GSTINs and walk-in mobile numbers are sensitive (masked in lists, exports and the audit, never logged); cost is shown only with `inventory.cost.view`

---

Author: admin@nexroa.com · © 2026 NEXORA. All rights reserved.
