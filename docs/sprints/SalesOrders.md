This file defines **Sales Orders and the Price Engine** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C8 (Sprint 21), sub-checkpoints **C8a** (Sales service, price engine + preview, sales orders, rate lock, design photos, *New order* screen) and **C8b** (booking advances, job order to Purchasing, stock reservation orders, cancellation with refund / forfeit) – `Phase4_C8_Task_Plan.md` L1 |
| Service | **Sales** (new: 7241 / 7242, `nexora_sales`, schema `sales`, gateway `/api/v1/sales/{everything}`); changes in Purchasing (job orders from sales orders), Inventory (none in code: `RateService.LockRate`, `StockService.Reserve / Release` exist), Accounting Configuration (catalogue), Accounting Engine (cancellation event, receivables lookup key), Document (owner prefix `sales.`), Identity, User Administration, Workflow; App *Sales → Orders* |
| Depends on | `Phase4_Overview.md` §4, `PartyMaster.md` (customers, walk-in customer), `TaxConfiguration.md` (`TaxService.Resolve`, direction `Outward`), `InventoryMasters.md` (categories with making basis / value, wastage %, hallmark charge, HSN / tax code; purities), `BoardRates.md` (`RateService.GetRate / LockRate`, lock idempotent per owner and purity), `StockManagement.md` (pieces, tags, reservations without expiry), `KarigarJobWork.md` (job orders), `AccountingEventMapping.md`, `DocumentManagement.md` |
| Client screens | `docs/Customer/NewOrder.png` – *New order* drawer: customer, order type *Custom Order*, booking date, promised delivery, assigned karigar, *Gold rate option: Rate-Fixed (lock today) / Unfixed (rate on delivery)* with *"22K rate on 07 Dec 2026: ₹13,260/g — will be locked for this order"*, item cards (description, category, karat, est. gross / net wt, making ₹/g 650, wastage % 8, stone details, est. stone value, design ref `YOA-D-…`, design photo / sketch upload), *Add item*, *Receive a booking advance now* (advance mode, amount, *"Suggested 25%: ₹…"*), notes. `docs/Customer/SalesInvoice.png` – the summary figures of SI-CALC-01 |
| Decisions | P4-Q9 (lock = estimated net weight + 10 % tolerance), P4-Q10 (order types), P4-Q11 (making basis), P4-Q15 (no GST on advances for goods), P4-Q16 (walk-in customer not on orders), P4-Q23 (`SO/{FY}/{seq}`); C8 decisions L1–L28 in `Phase4_C8_Task_Plan.md` §7 |
| Status | Written 2026-12-20, **approved 2026-12-20 (G1-C8)**. Physical design: `Phase4_Database_Design.md` §18–§19 |
| Not in this file | Sales invoices, invoicing of orders, the use of the locked rate and the tolerance on the invoice, rate override, discounts (C9, `SalesInvoices.md`); order and advance receipt print (C9); KYC and cash-limit rules (C10 – they will apply to advances too); order book report and overdue-orders tile (C12); old-gold exchange (C14); repair orders sent to a karigar (L4) |

---

## 1. Price engine and preview (C8a)

### 1.1 Concepts

| Term | Meaning |
|---|---|
| **Price engine** | One pure calculation in the Sales domain, used by the preview endpoint, the order estimate and (C9) the invoice and the return. The browser never computes a figure it shows as a total: every summary comes from `POST /api/v1/sales/price/preview` |
| **Rate per gram** | The board rate of the line's karat (`RateService.GetRate`, entered or derived) on the pricing date; for a rate-fixed order, the **locked** rate (§2.4) |
| **Making basis** | Category value `PerGram` (₹/g × net weight), `Fixed` (amount per piece) or `PercentOfMetal` (% of the metal value) (P4-Q11); the screen shows ₹/g for `PerGram` |
| **Value addition** | The wastage charged to the customer: metal value × wastage % (shown as *"Wastage / value addition"*) |

### 1.2 Formula (per jewellery line)

Money is rounded to 2 decimals **per component**, weights to 3 decimals, both `MidpointRounding.AwayFromZero`:

```
fine_wt        = net_wt × purity % ÷ 100                                  (3 dp – display only)
metal_value    = net_wt × rate_per_g                                       (2 dp)
value_addition = metal_value × wastage % ÷ 100                             (2 dp)
making         = PerGram: net_wt × making_value · Fixed: making_value × pieces · PercentOfMetal: metal_value × making_value ÷ 100   (2 dp)
stones         = stone value entered                                       (2 dp)
hallmarking    = hallmark charge × pieces                                  (2 dp; 0 when the category has no charge)
line_value     = metal_value + value_addition + making + stones + hallmarking
taxable        = Σ line_value
tax            = TaxService.Resolve(Outward, seller branch, customer state / registration type, lines[tax code or HSN, line_value])
                 intra-state CGST = SGST = taxable × rate ÷ 2 each rounded · inter-state IGST = taxable × rate (rounding by TaxService)
total          = taxable + tax (+ round-off to the rupee when sales.invoice.round-off = true; default false)
```

A **Repair** line (category kind `Service`) has no weight pricing: `line_value` = the service charge entered; tax by its tax code.

### 1.3 Worked example SI-CALC-01 (client invoice screen – exit criterion X1)

| Input | Value |
|---|---|
| Line | 22K jewellery, net **12.400 g**, purity 91.6 %, **2 pieces**, category making `PerGram` **450**, wastage **5 %**, hallmark charge **45**, tax code GST 3 % |
| Rate | 22K board rate **₹13,260/g** |
| Customer | same state as the branch (intra-state) |

| Result | Amount |
|---|---|
| Fine weight | **11.358 g** (12.400 g net · 11.358 g fine) |
| Metal value | 12.400 × 13,260 = **1,64,424.00** |
| Value addition (5 %) | **8,221.20** |
| Making (450 × 12.400) | **5,580.00** |
| Hallmarking (45 × 2) | **90.00** |
| Taxable | **1,78,315.20** |
| CGST 1.5 % / SGST 1.5 % | **2,674.73** each |
| **Total** | **₹1,83,664.66** |

Inter-state customer: IGST 3 % = **5,349.46**, total **₹1,83,664.66** (same total, one component).

### 1.4 Business rules

- The preview takes the branch, the customer (optional: own state when empty), the pricing date (default today), an optional order id
  (then the order's locked rates) and lines; it never stores anything and never numbers anything.
- Pricing defaults come from the category (making basis / value, wastage %, hallmark charge, HSN / tax code); a line may send its own
  making value and wastage % – on orders only with `sales.order.override-pricing` (§2.3).
- A line whose karat has no board rate on the pricing date → 422 `rate.missing` (field `lines[i].purityId`); a category without a tax
  code or HSN default → 422 `tax.code_missing`. Inventory or Accounting Configuration unavailable → 503, nothing stored.
- Validation (400 with field paths): unit, at least one line, category active and of kind `Jewellery` / `Metal` (weight lines) or `Service`
  (repair lines), purity of the category's metal, `net_wt > 0` and `net_wt ≤ gross_wt`, `pieces ≥ 1`, amounts `≥ 0`, wastage 0–30 %.

---

## 2. Sales orders (C8a – C8b)

### 2.1 Key Entities

| Entity | Content |
|---|---|
| `SalesOrder` | branch, customer (snapshot: name, code, state, registration type, GSTIN masked, mobile), order type, booking date, promised delivery, assigned karigar (optional), rate option, status, number, estimate (taxable, tax, total), suggested advance, advance held, job-order link, notes, cancellation (reason, refund, forfeit, approval) |
| `SalesOrderLine` | stable id, line no., description, category, karat (purity), est. gross / net weight, pieces, making basis / value, wastage %, hallmark charge, stone details, est. stone value, design ref, tag no. / piece id (stock reservation), service charge (repair), estimate components, design photos (Document service, owner = line) |
| `SalesOrderRateLock` | per purity of a rate-fixed order: Inventory lock id, rate per gram, locked at, **locked net weight** = Σ est. net × (1 + tolerance %) (P4-Q9) |
| `SalesOrderAdvance` (C8b) | advance receipt `AR/…`: date, mode, bank / cash account, amount, accounting status, journal |

### 2.2 Workflow / Process

1. *Sales → Orders → New order* opens the drawer (client screen). Selecting a category fills making / wastage / hallmark defaults; the
   rate line shows today's rate of the karat with *"— will be locked for this order"* (Rate-Fixed) or *"indicative – the rate of the
   delivery date applies"* (Unfixed). The summary (estimate, suggested advance) refreshes from the preview endpoint.
2. **Save draft** (`sales.order.create`): validation, customer and karigar checks, estimate; status `Draft`, reference `DRAFT-…`. Choosing
   a design photo on an unsaved order saves the draft first.
3. **Confirm** (`sales.order.confirm`), in one transaction after the remote checks: re-validation and re-estimate; **rate lock** per purity
   for Rate-Fixed (`RateService.LockRate`, owner `sales.order` / order id, idempotent); **reservation** of the tagged pieces for Stock
   Reservation (C8b, `StockService.Reserve`, no expiry); number `SO/{FY:yy-yy}/{SEQ:4}` (gapless, `numbering.sales-order.format`); status
   `Confirmed`; outbox `SalesOrderConfirmedV1` (C8b) and, when *Receive a booking advance now* is ticked (C8b), the first advance.
4. **Production** (C8b): a Custom order with a karigar → Purchasing creates a **Draft job order** linked to the order (§3); when Purchasing
   confirms it the order becomes `InProduction`; when the job order completes (all pieces received) the order becomes `Ready`. Orders
   without a job order are set `Ready` by **Mark ready** (`sales.order.edit`).
5. **Advance** (C8b): `POST orders/{id}/advance` (`sales.order.advance`) on a `Confirmed` / `InProduction` / `Ready` order → advance receipt
   `AR/{FY:yy-yy}/{SEQ:4}`, event `CUSTOMER_ADVANCE_RECEIVED` → Engine journal (Dr bank / cash, Cr customer) and an **Advance** open
   item whose reference is the AR number.
6. **Cancel** (reason required): a draft is cancelled at once (`sales.order.edit`, C8a); a confirmed order (C8b, `sales.order.cancel`)
   without advance is cancelled at once; with advance the user splits the advance held into **refund** (mode, account) and **forfeit**, and the cancellation goes through
   Workflow `sales.order.cancel`. On approval: status `Cancelled`, reservations released, `SalesOrderCancelledV1` to Purchasing, accounting
   event `SALES_ORDER_CANCELLED` (§4.2). Rejection: the order keeps its status.
7. Invoicing (`Invoiced`, `Closed`) is C9.

Status machine: `Draft` → `Confirmed` → `InProduction` → `Ready` → (C9) `Invoiced` → `Closed`; `Draft` / `Confirmed` / `InProduction` /
`Ready` → `CancelPending` (approval, C8b) → `Cancelled`; `CancelPending` → previous status on rejection.

### 2.3 Business Rules

| # | Rule |
|---|---|
| SO-R1 | Customer: party type `Customer` / `Both`, active, **not** the walk-in customer (P4-Q16) → 400 `sales.customer_invalid` (field `customerId`); branch restriction of the party respected |
| SO-R2 | Booking date ≤ today and inside an open financial year (`PeriodService`); promised delivery ≥ booking date → 400 `sales.order.dates_invalid` (field `promisedDate`) |
| SO-R3 | **Rate-Fixed** needs booking date = today (company time zone) at confirmation → 400 `sales.order.lock_date` (field `bookingDate`); Repair orders have no rate option (`NotApplicable`) |
| SO-R4 | Assigned karigar (optional, Custom orders only): supplier type `JobWorker`, active → 400 `sales.karigar_invalid` (field `karigarId`); a karigar on a Repair / Stock Reservation order → 400 |
| SO-R5 | Lines: Custom – categories of kind `Jewellery`; Stock Reservation – a tag no. of an `InStock` piece of the branch (weights, category and purity from the piece, not editable); Repair – categories of kind `Service` with a service charge > 0 and an optional customer-piece description / weight |
| SO-R6 | Making value and wastage % different from the category default need `sales.order.override-pricing` → 403 `sales.pricing_override_denied` (field `lines[i].makingValue`); overrides are audited |
| SO-R7 | Estimate = price engine on est. net weights at the lock (Rate-Fixed, after confirmation) or today's rate (draft, Unfixed); **suggested advance** = estimated total × `sales.order.suggested-advance-percent` ÷ 100 (2 dp) |
| SO-R8 | Confirmed orders: lines, customer, type and rate option are frozen; promised delivery, notes and design photos stay editable (`sales.order.edit`, audited); everything frozen once `Cancelled` (DB guard) |
| SO-R9 | Rate lock: one Inventory lock per distinct purity; locked net weight = Σ est. net × (1 + `sales.order.rate-lock-tolerance-percent` ÷ 100) (3 dp). The lock never changes when the board rate changes; it is not released on cancellation (Inventory keeps it as history) |
| SO-R10 | Design photos: Document service owner type `sales.order-line`, owner id = the line id (stable across draft saves); upload while the order is not `Cancelled`; a draft line with photos cannot be removed → 409 `sales.order.line_has_photos` |
| SO-R11 (C8b) | Advance: amount > 0; mode `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque`; a `Cash` mode needs a cash account, the others a bank account (Engine `BankAccountLookup`) → 400 `sales.advance.account_invalid`; no GST (P4-Q15); advance date = today, in an open period |
| SO-R12 (C8b) | Cancellation with advance: refund + forfeit = advance held (exact) → 400 `sales.order.cancel_split_invalid`; a refund needs mode and account (SO-R11); an order with an invoice (C9) cannot be cancelled |
| SO-R13 (C8b) | Stock Reservation: pieces reserved at confirmation (no expiry, owner `sales.order`); a piece reserved elsewhere → 409 `stock.piece_reserved` (field `lines[i].tagNo`); released at cancellation |
| SO-R14 | Optimistic concurrency (`xmin`) → 409 `concurrency.conflict`; branch scope: another branch's order → 404 |

### 2.4 Worked example WO-1 (order from the client screen)

Custom Order, Rate-Fixed, necklace category *Necklaces* (making `PerGram` 650, wastage 8 %, hallmark 45, GST 3 %), 22K at **₹13,260/g**,
est. gross 42.500 g, est. net **40.000 g**, 1 piece, est. stone value **25,000.00**:

| Component | Amount |
|---|---|
| Metal value 40.000 × 13,260 | 5,30,400.00 |
| Value addition 8 % | 42,432.00 |
| Making 650 × 40.000 | 26,000.00 |
| Stones | 25,000.00 |
| Hallmarking 45 × 1 | 45.00 |
| Taxable | 6,23,877.00 |
| CGST / SGST 1.5 % | 9,358.16 each |
| **Estimated total** | **₹6,42,593.32** |
| Suggested advance 25 % | **₹1,60,648.33** |
| Locked net weight (22K) | 40.000 × 1.10 = **44.000 g** at ₹13,260/g |

---

## 3. Job order from a sales order (C8b – Sales → Purchasing)

| Step | Rule |
|---|---|
| Publish | Confirming a Custom order with a karigar publishes `SalesOrderConfirmedV1` (order id, number, branch, booking / promised date, karigar, customer name, lines: line id, category, purity, design ref, description, stone details, est. gross / net, pieces) |
| Create | Purchasing creates a **Draft job order** (`KarigarJobWork.md` §1.2) for the karigar with one line per order line; **karigar terms** (wastage allowance %, making ₹/g) from the category defaults – the customer's making / wastage are not the karigar's; note *"For SO/…"*; idempotent per sales order (unique link) |
| Answer | `SalesJobOrderCreatedV1` (job order id, number reference `DRAFT-…`) or `SalesJobOrderRefusedV1` (reason: karigar no longer a job worker, category inactive …) → order shows *Job order: Created / Failed* with the message and **Retry job order** (`sales.order.confirm`) |
| Progress | Purchasing publishes `JobOrderStatusChangedV1` for linked job orders: `Open` (confirmed, number `JO/…`) → order `InProduction`; `Completed` → order `Ready`; `Cancelled` by Purchasing → the order shows the job order as cancelled (no status change) |
| Cancel | `SalesOrderCancelledV1` → Purchasing cancels the linked job order when it is `Draft` / `Open` without receipts; otherwise it stays and Purchasing answers `JobOrderStatusChangedV1` with *"not cancelled: pieces received"* shown on the order |

Every consumer uses the inbox, `processed_integration_events` and a row lock on the document (F-C6b-3 pattern).

---

## 4. Accounting events (Sales → Accounting Engine, C8b)

### 4.1 `CUSTOMER_ADVANCE_RECEIVED` v1 (exists – Sales is its first publisher)

| Component | Sides | Typical mapping |
|---|---|---|
| `Amount` | Dr / Cr | Dr *BankAccount* (the advance's bank / cash account), Cr *PartyControl* (customer) → **Advance** open item, reference = `AR/…` |

Document type `SalesAdvance`, party = customer, bank account and payment method from the advance; narration *"Advance AR/26-27/0001 for
SO/26-27/0001 – {customer}"*. Dimensions branch, partyCategory, paymentMethod.

### 4.2 `SALES_ORDER_CANCELLED` v1 (new)

| Component | Sides | Typical mapping |
|---|---|---|
| `AdvanceRefunded` | Dr | Dr *PartyControl*, Cr *BankAccount* (refund account) |
| `AdvanceForfeited` | Dr | Dr *PartyControl*, Cr *Forfeited advances* (fixed-account rule – income account chosen by the company) |

Allocations by document reference: each advance receipt `AR/…` of the order with its amount, **exact** → the advance open items close in
the same journal (missing / short target → posting exception `allocation.target_missing` / `allocation.exceeds_open`, reprocessable).
GST on a forfeited advance is **not** computed (accountant to confirm – plan §17; a tax code can be added later without code). Document type
`SalesOrderCancellation`, number = the order number.

---

## 5. API, permissions, settings, screens

| Endpoint (`/api/v1/sales/…`) | Permission |
|---|---|
| `POST price/preview` | `sales.order.create` or `sales.order.edit` (C9 adds `sales.invoice.create`) |
| `GET orders` (list, filters status / type / customer / dates / karigar), `GET orders/{id}`, `GET orders/export` | `sales.order.view` (export `sales.order.export`) |
| `POST orders`, `PUT orders/{id}` (draft), `POST orders/{id}/cancel` (draft) | `sales.order.create` / `sales.order.edit` |
| `POST orders/{id}/confirm`, `POST orders/{id}/retry-job-order` (C8b) | `sales.order.confirm` |
| `PUT orders/{id}/schedule` (promised delivery, notes), `POST orders/{id}/ready` | `sales.order.edit` |
| `POST orders/{id}/advance` (C8b) | `sales.order.advance` |
| `POST orders/{id}/cancel` (confirmed, C8b) | `sales.order.cancel` |
| `GET form/customers`, `form/karigars`, `form/categories`, `form/purities`, `form/rates?unitId&date`, `form/pieces?unitId&tagNo`, `form/bank-accounts?unitId` | `sales.order.view` |
| Workflow levels of type `sales.order.cancel` (C8b) | Workflow approver configuration |

| Setting (per company) | Default |
|---|---|
| `sales.order.suggested-advance-percent` | 25 |
| `sales.order.rate-lock-tolerance-percent` | 10 |
| `sales.invoice.round-off` | false (read by the preview) |
| `numbering.sales-order.format` | `SO/{FY:yy-yy}/{SEQ:4}` |
| `numbering.sales-advance.format` (C8b) | `AR/{FY:yy-yy}/{SEQ:4}` |

**Screens:** menu group *Sales* (`ShopOutlined`) with *Orders* (`/sales/orders`, `SolutionOutlined`). List with status / type / rate option
tags and the karigar; **New order drawer = client screen** (item cards, *Add item*, upload per card, advance block with *Suggested x %* –
C8b); detail drawer (estimate, locks, job order, advances, accounting status, *Mark ready*, *Receive advance*, *Cancel order*). Help per
screen. Customer GSTIN masked without `parties.taxid.reveal`.

---

## 6. Acceptance criteria (`SalesOrders.Tests.ps1`)

| Id | Sub | Criterion |
|---|---|---|
| SO-00 | a | Sales service healthy through the gateway; schema (tables, checks, guards, grants), keys, settings, menu, Document owner prefix `sales.`; catalogue unchanged in C8a |
| SO-01 | a | **SI-CALC-01** from the preview: fine 11.358, metal 1,64,424.00, VA 8,221.20, making 5,580.00, hallmarking 90.00, taxable 1,78,315.20, CGST = SGST 2,674.73, total **1,83,664.66**; inter-state → IGST 5,349.46; making `Fixed` / `PercentOfMetal`; midpoint rounding; `rate.missing` 422; validation 400 with fields |
| SO-02 | a | Drafts: customer rules (walk-in, supplier-only, inactive), dates, karigar rules, category defaults, override-pricing 403 / allowed with the key (audited), net ≤ gross, update / cancel draft, estimate = preview (WO-1 ₹6,42,593.32, suggested ₹1,60,648.33) |
| SO-03 | a | Confirm Rate-Fixed: `SO/26-27/0001` gapless, Inventory lock per purity (owner `sales.order`), locked net 44.000 g at ₹13,260; a later board-rate change does not change the order; booking date ≠ today refused; confirm twice → 409 |
| SO-04 | a | Unfixed and Repair orders; frozen lines after confirmation; schedule edit audited; *Mark ready*; guards with direct SQL as the runtime role (no DELETE of orders, no change of a cancelled order) |
| SO-05 | a | Design photos: upload to a line through the Document service, list / download with `sales.order.view`, refused for another branch and without permission; line with photos not removable |
| SO-06 | a | Permissions on every endpoint, branch scope (404), GSTIN masking in list / export / audit, export columns |
| SO-07 | a (outage) | Inventory stopped: preview / confirm 503, nothing numbered, no lock; Accounting Configuration stopped: preview 503 |
| SO-08 | b | Advances: at confirmation and later; `AR/26-27/0001`, journal Dr bank Cr customer, Advance open item with reference AR, accounting status Posted with journal number; mode / account rule; suggested advance shown |
| SO-09 | b | Job order: confirm with karigar → Draft job order linked in Purchasing (lines, karigar terms from category, note); redelivery creates no second job order; Purchasing confirms → `InProduction`; job-work receipt completes → `Ready`; refusal → *Failed* + retry |
| SO-10 | b | Stock Reservation: tags reserved at confirmation (no expiry), reserved piece refused for another order, released on cancellation |
| SO-11 | b | Cancellation: draft / no advance at once; with advance → Workflow (no rule: automatic; rule: approve / reject); refund 45,000 + forfeit 15,000 of 60,000 → journal with both components, both advance open items fully allocated; job order cancelled, or kept with *"pieces received"* |
| SO-12 | b (outage) | Engine stopped: advance and cancellation post, accounting *Pending* → *Posted* after restart; Purchasing stopped: job order created after restart |

Closed suites: **AP-16** (`SALES_ORDER_CANCELLED` with allocations; `CUSTOMER_ADVANCE_RECEIVED` from Sales), EM-01 (12 → 13 definitions),
`JobWork` (job order columns), `Documents` (owner prefix `sales.`), suites counting menu groups, permission keys or Workflow types.

---

## As-built

### C8a (Sprint 21 – sales orders and price engine)

| Id | As built | Reason |
|---|---|---|
| AB-C8a-1 | REST under `/api/v1/sales/orders` (list, `export`, get, create, update, `{id}/cancel`, `{id}/confirm`, `{id}/schedule`, `{id}/ready`), `/api/v1/sales/price/preview` and `/api/v1/sales/form/options`, `customers`, `karigars`, `rates`; `form/options` returns branches, categories (with their defaults), purities, today (company time zone), the suggested-advance and rate-lock-tolerance settings and `canOverridePricing` in one answer instead of separate `form/categories` / `form/purities`; the gateway route `sales/{everything}` is Development only (L28) | One round trip opens the *New order* drawer |
| AB-C8a-2 | The order's customer snapshot has no mobile number; the screens show name, code, state, registration type and the (masked) GSTIN | The Party lookup (gRPC) returns no contact details; keeping them in the Party service avoids a second copy of personal data. To be added with a lookup field if the client needs it on the order (open point for G3-C8a) |
| AB-C8a-3 | `sales_order_lines.photo_count`, kept by the `document.attached` / `document.removed` events of owner type `sales.order-line`; the line guard trigger lets a confirmed line change only this column; a line with photos cannot be removed (409 `sales.order.line_has_photos`) | L15 needs the check without a call to the Document service on every save |
| AB-C8a-4 | Cancelling a draft needs `sales.order.create` (spec §2.2: edit) and a reason (≤ 300, required) | Approved with the plan: whoever books drafts discards them; `edit` governs confirmed orders (schedule, ready) |
| AB-C8a-5 | Confirmation saves twice in one transaction: first the estimate at the locked rates, then the status, number and locks | The line guard trigger refuses line changes once the order is no longer `Draft` |
| AB-C8a-6 | A draft's estimate uses the board rate in force at the end of its booking date (company time zone); a booking date without a rate gives 422 `rate.missing` (rates are not carried forward, BR-04) | The drawer shows *"22K rate on {booking date}"*; Rate-Fixed orders are booked today anyway (SO-R3) |
| AB-C8a-7 | On an unsaved item the card shows *Upload*, which saves the draft first; the photo panel opens once the line has its id | Spec §2.2; photos belong to the stable line id (L15) |

**Tests (C8a):** `SalesOrders.Tests.ps1` SO-00..SO-07. SO-00 inserts the 22K rate of the two previous days directly (as BR-03 does) for the drafts booked in the past. The Sales `DocumentOwner` gRPC service is exercised through the Document API (SO-05) instead of a new `GrpcProbe sales` command; the `Documents` suite is unchanged (the `sales.` prefix is covered by SO-00 / SO-05); no other closed suite counts services, menu groups or keys.

### C8b (Sprint 22 – advances, job orders, stock reservations, cancellation)

| # | As built | Reason |
|---|---|---|
| AB-C8b-1 | `POST /orders/{id}/advance` (`sales.order.advance`) and an optional `advance` in the body of `{id}/confirm` (needs `sales.order.advance` as well as `sales.order.confirm`, else 403); `GET form/bank-accounts?unitId` and `GET form/pieces?unitId&tagNo` (`sales.order.view`); `POST {id}/retry-job-order` (`sales.order.confirm`) | One drawer confirms and takes the advance; the forms need the branch's accounts and the piece behind a tag |
| AB-C8b-2 | An advance needs the period of its date open: 422 `period.not_open` (and `period.not_found` without a year); nothing is numbered | The receipt is dated today and posted at once; a closed period would only fail later in the Engine |
| AB-C8b-3 | Bank and cash accounts come from the Engine's `BankAccountLookup` (now also allowed with `accounts.receivables.lookup`); Sales needs `Sales:EngineAddress` (appsettings, required). Cash goes to a cash account, card / UPI / transfer / cheque to a bank account (400 `sales.advance.account_invalid` on `bankAccountId` or `refundBankAccountId`) | The account list belongs to the Engine (L19); the mode rule keeps receipts on the right ledger |
| AB-C8b-4 | `POST {id}/cancel` is guarded by `sales.order.view`; the service checks the status first (409 `sales.status_invalid` for a cancelled or pending order), then the key: `sales.order.create` for a draft, `sales.order.cancel` for a confirmed order | One endpoint for both cancellations, each with its own key (AB-C8a-4); a closed order answers its state, not a permission error |
| AB-C8b-5 | Stock reservation lines name a tag only: category, karat, weights, one piece and the description come from the piece (400 `sales.order.line_invalid` without a tag, for an unknown tag or a piece of another branch; 409 `stock.piece_reserved` for a reserved or sold piece). Pieces are reserved in Inventory before the confirmation is saved (owner `sales.order`, no expiry) and released by Sales consuming its own `SalesOrderCancelledV1` | Durable release with the bus retries (L25); the `nexora-sales` client needs `inventory.stock.view` (GetPieces) as well as `inventory.stock.reserve`. The request validator asks for a category only on untagged lines; a tag on another order type is 400, and the price preview (which never looks up pieces) still needs the category, which the drawer fills in from the piece |
| AB-C8b-6 | The job order is a Purchasing draft with the category's wastage and per-gram making, one line per metal line, note *"For SO/… - customer"*; a sales order mixing metals is refused (`jobwork.metal_mixed`), shown as *Not created* with the reason and *Retry job order* | One job order is of one metal (KarigarJobWork.md); the refusal stays visible and retryable |
| AB-C8b-7 | Every cancellation publishes `SalesOrderCancelledV1`; Purchasing cancels a linked Draft (or Open without receipts) job order and otherwise keeps it with a message on the sales order | One event for all cancellations (L24); Purchasing ignores orders without a job order |
| AB-C8b-8 | `SALES_ORDER_CANCELLED` allocations are Exact by AR number; the Engine allocates per party line, so a refund line spanning two advances gives two allocation rows (AP-16: 40,000 + 5,000 + 15,000) | Engine behaviour since C6a; both advances end Settled |
| AB-C8b-9 | Known limitation: editing a linked Draft job order in Purchasing rebuilds its lines without `sales_order_line_id` | The link of the job order to its sales order stays; only the line link is lost. To be closed when job orders are edited from the sales order |
| AB-C8b-10 | Screens: *Advance at confirmation* block in the New order drawer (optional, only with both keys); order detail with advances (journal numbers), job order status, *Receive advance*, *Retry job order* and *Cancel order* (refund entered, forfeit = advance held − refund); list columns *Advance* and the job order tag; Stock reservation items find the piece by tag | Client screens of §5 |

**Tests (C8b):** `SalesOrders.Tests.ps1` SO-08..SO-11 and outage SO-12; `AutoPosting.Tests.ps1` AP-16; `EventMapping.Tests.ps1` EM-01 counts 13 events. SO-02 and SO-04 now expect the C8b answers (a stock reservation line without a tag 400; a confirmed order cancelled without `sales.order.cancel` 403).

---

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, mappings, making / wastage / hallmark defaults, board rates, tax rates, number formats, approval levels, tolerances or suggested percentages in business logic; they are mappings, category defaults, board rates, tax codes, settings and Workflow rules
- Sales never writes GL: it publishes accounting events; every figure shown as a total comes from the server price engine
- Posted advances, confirmed order lines and cancelled orders cannot be updated or deleted (repository + DB trigger)
- GSTINs are sensitive (masked in lists, exports and the audit, never logged); customer mobile numbers are shown only on the order screens

---

Author: admin@nexroa.com · © 2026 NEXORA. All rights reserved.
