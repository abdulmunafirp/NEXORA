This file defines **Sales Returns, Customer Receipts, Customer Refunds and Sales Controls** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C10 (Sprint 22), sub-checkpoints **C10a** (customer receipts with allocation, customer refunds, credit-limit check, KYC and cash-limit rules) and **C10b** (sales returns / GST credit notes, stock return, COGS reversal, credit-note adjustment) – `Phase4_C10_Task_Plan.md` N1 |
| Service | **Sales** (existing, 7241 / 7242, `nexora_sales`); changes in Inventory (sale return, COGS reversal event), Accounting Configuration (catalogue), Accounting Engine (handlers only), Workflow and User Administration (configuration / seed) |
| Depends on | `Phase4_Overview.md` §4, `SalesInvoices.md` (invoices, tenders, SI-R7), `SalesOrders.md` (advances `AR/…`), `PartyMaster.md` §1.4 / §1.5 (credit limit, credit days, KYC), `SupplierPayments.md` (allocation model, cash limit), `SupplierBills.md` §2 (debit-note model), `StockManagement.md` (pieces, movements, valuation), `AccountingEventMapping.md`, `ReceivablesPayables.md` (open items, allocations) |
| Client screens | No client screen for these documents; the *New receipt* drawer follows the layout of `docs/Customer/SuppliersPayment.png` (party, date, mode, account, reference, amount, allocation grid, summary) |
| Decisions | P4-Q6 (credit limit Warn / Block / Approve), P4-Q18 / P4-Q19 (KYC and cash thresholds as settings; over-limit refused and audited), P4-Q23 (numbering); C10 decisions N1–N34 in `Phase4_C10_Task_Plan.md` §7 |
| Status | Written 2026-12-24, approved at G1-C10 (2026-12-24); **closed 2026-12-24** (G3-C10a and G3-C10b approved). Physical design: `Phase4_Database_Design.md` §22–§23 |
| Not in this file | Return of repair / service lines (N22); exchange in one document; old-gold exchange (C14); sales register, GST summary, credit-note register (C12); reconciliation (C11) |

---

## 1. Concepts and worked examples

### 1.1 Concepts

| Term | Meaning |
|---|---|
| **Customer receipt** (`CR/…`) | Money received from a named customer against open invoices (credit sales, opening balances); the unallocated rest stays **on account** (an Advance open item with the receipt number) |
| **Customer refund** (`RF/…`) | Money paid back to a customer against open credit items: unused advances (`AR/…`), on-account receipts (`CR/…`), credit notes (`CN/…`) |
| **Sales return / credit note** (`CN/…`) | Return of sold pieces against one posted invoice at the invoice's prices; a GST credit note; pieces back to stock; refund and / or credit |
| **Credit exposure** | The customer's receivable balance in the Engine (open debit − open credit, all branches) + credit of posted invoices whose journal is still pending + the credit asked for |
| **Cash of the day** | Cash received from one customer on one date through invoices, order advances and receipts (posted and pending documents) |

### 1.2 Worked example CR-1 (receipt with allocation, discount and on-account rest)

Named customer C2 with credit invoices `SI/B1/26-27/0010` (open ₹50,000.00, due 10 days ago) and `SI/B1/26-27/0012` (open ₹30,000.00).
Receipt by bank transfer ₹79,500.00: allocate ₹50,000.00 to `/0010`; allocate ₹29,500.00 and discount ₹500.00 to `/0012`. On account: 0.00.
Journal (`CUSTOMER_RECEIPT_RECEIVED`): Dr bank 79,500.00 / Cr C2 79,500.00; Dr *Discount allowed* 500.00 / Cr C2 500.00; both invoice items
`Settled`. A receipt of ₹85,000.00 with the same allocations leaves ₹5,500.00 on account (Advance item `CR/26-27/0001`).

### 1.3 Worked example CR-2 (refund of an unused advance)

Order SO-1 holds `AR/26-27/0001` ₹40,000.00; the invoice adjusted ₹25,000.00 (C9b); ₹15,000.00 stays open. Refund `RF/26-27/0001` by cash
₹15,000.00 against `AR/26-27/0001`: journal Dr C2 15,000.00 / Cr cash 15,000.00; the AR item `Settled`; the order's `advance_held` 0.00.

### 1.4 Worked example SR-1 (return of one piece of SI-1, card refund)

SI-1 (`SalesInvoices.md` §1.3, two chains, total ₹1,83,664.66, card) – the customer returns one chain within the window:

| Figure | Amount |
|---|---|
| Metal value (6.200 g net) | 82,212.00 |
| Wastage / value addition | 4,110.60 |
| Making charges | 2,790.00 |
| Hallmarking (HUID) | 45.00 |
| Taxable value | 89,157.60 |
| CGST / SGST (invoice component × ½, N18) | 1,337.37 / 1,337.37 |
| **Credit note total** | **91,832.34** |

Refund *Card* ₹91,832.34. Journal (`SALES_RETURN_POSTED`): Dr sales components 89,157.60, Dr output CGST / SGST 2,674.74, Cr walk-in customer
91,832.34 (CreditNote item `CN/B1/26-27/0001`); Dr walk-in customer 91,832.34 / Cr card bank 91,832.34 – settled in the journal. Inventory: the
chain `InStock` again, `SRN/…` document, `STOCK_RETURNED_FROM_SALE` Dr inventory / Cr cost of sales at the chain's cost. Returning the second
chain later gives CGST / SGST 1,337.36 each (remainder) – the two credit notes total exactly ₹1,83,664.66.

### 1.5 Worked example SR-2 (return against a credit invoice)

Credit invoice `SI/B1/26-27/0020` ₹1,00,000.00, ₹60,000.00 still open (a receipt paid ₹40,000.00). A return worth ₹70,000.00: refund at most
₹10,000.00 (70,000 − 60,000 open). With refund ₹10,000.00 cash (the invoice had no cash tender → refused by N25; by bank transfer allowed):
the credit note settles the invoice's ₹60,000.00 (UpToOpen), the refund ₹10,000.00 settles the rest in the journal; nothing stays open.
With no refund: invoice settled ₹60,000.00, CreditNote item ₹10,000.00 stays open (refundable or adjustable on a new invoice).

---

## 2. Customer receipts (C10a)

### 2.1 Key entities

| Entity | Content |
|---|---|
| **Customer receipt** | Branch, named customer (snapshot), date, year, number (at posting), draft ref, status, mode, bank / cash account, reference, cheque number / date, amount, Σ allocated, Σ discount, on account, approval fields, accounting status / journal |
| **Receipt allocation** | Open item id and document ref (as listed by the Engine), document date, due date, open amount when chosen, allocated amount, discount |

### 2.2 Business rules

| # | Rule |
|---|---|
| CR-R1 | Customer: named (Customer / Both), active, not walk-in (400 `sales.receipt.customer_invalid`) |
| CR-R2 | Date = today (company time zone); open period (422 `period.closed`) |
| CR-R3 | Mode `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque`; cash → cash account, others → bank account (400 `sales.receipt.account_invalid`); cheque number required for `Cheque` |
| CR-R4 | Allocation targets: the customer's open **debit** items (Invoice, Opening) of the user's branches, by document ref (400 `sales.receipt.allocation_invalid` for an unknown / foreign item); per item allocated + discount ≤ open; Σ allocated ≤ amount (400 `sales.receipt.over_allocated`) |
| CR-R5 | Discount only with `sales.receipt.discount` (403 `sales.receipt.discount_denied`), audited `sales.receipt.discount-given` |
| CR-R6 | On account = amount − Σ allocated (≥ 0) → Advance open item with the receipt number |
| CR-R7 | Cash limit (§4.3) for cash receipts |
| CR-R8 | Posted receipts and their allocations cannot be updated or deleted (repository + trigger) |

### 2.3 Lifecycle

```
Draft ──post──► Submitted ──(Workflow sales.receipt; no rule → approved)──► Posted
  │                                       └── rejected / re-check failed ──► Rejected (reason)
  └──cancel──► Cancelled
Posted: accounting Pending → Posted (journal) | Failed (posting exception in the Engine)
```

Posting (one transaction + outbox): re-check CR-R1..R7 (open items re-read from the Engine), number `CR/{FY:yy-yy}/{SEQ:4}`, `Posted`, audit
`sales.receipt.posted`, outbox `CustomerReceiptAccountingPostedV1`.

### 2.4 Accounting event `CUSTOMER_RECEIPT_RECEIVED` v1 (new)

| Component | Sides | Typical mapping |
|---|---|---|
| `Received` | Dr / Cr | Dr *BankAccount* (the receipt's account), Cr *PartyControl* (customer) |
| `Discount` | Dr / Cr | Dr *Discount allowed* (fixed account), Cr *PartyControl* |

Allocations: each allocated document ref with allocated + discount, **Exact**. The unallocated rest of `Received` stays an Advance item with
the receipt number. Document type `CustomerReceipt`, dimensions branch, partyCategory, paymentMethod.

---

## 3. Customer refunds (C10a)

| # | Rule |
|---|---|
| RF-R1 | Named customer; date today; money mode with account (as CR-R3); reason required (3–500) |
| RF-R2 | Targets: the customer's open **credit** items – Advance (`AR/…`, `CR/…` on account) and CreditNote (`CN/…`, C10b) – of the user's branches; per item refund ≤ open; Σ = amount (400 `sales.refund.allocation_invalid` / `sales.refund.amount_mismatch`) |
| RF-R3 | Key `sales.receipt.refund` for create and post; Workflow `sales.refund` (no rule → approved) |
| RF-R4 | Refunding an order's `AR/…` reduces the order's `advance_held` at posting (audited `sales.order.advance-refunded`); the order is not cancelled |
| RF-R5 | Number `RF/{FY:yy-yy}/{SEQ:4}`; posted refunds immutable; lifecycle as §2.3 |

Accounting `CUSTOMER_REFUND_PAID` v1 (new): `Refunded` Dr *PartyControl* / Cr *BankAccount*; allocations Exact by document ref. Document type
`CustomerRefund`.

---

## 4. Sales controls (C10a)

### 4.1 Credit limit (P4-Q6)

- Applies to invoices with a *Credit* tender – at draft save (message), posting and the approval answer.
- Exposure (§1.1) compared with Party `credit_limit` (null = unlimited; 0 = no credit allowed).
- Over the limit, by `sales.credit.limit-action`: **Warn** (default) – posted; drawer / detail show *"Credit limit exceeded: exposure ₹x of ₹y"*;
  audited `sales.invoice.credit-limit-warned`. **Block** – 422 `sales.credit_limit_exceeded`. **Approve** – approval reason `CreditLimit` (with
  the figures) → Workflow `sales.invoice`.
- Engine unavailable → 503 (no credit decision without the balance). `GET form/credit-status?customerId` shows limit, exposure and the action.

### 4.2 KYC (P4-Q18 / P4-Q19)

- Invoice total ≥ `sales.kyc.threshold-amount`, or an order advance amount ≥ it (0 = rule off) → the customer must be named **and** hold a
  verified KYC record (`PartyLookup.has_verified_kyc`).
- Otherwise 422 `sales.kyc_required` (walk-in: *"Record the sale against a named customer with verified KYC"*; named: *"Verify the customer's
  KYC before this sale"*); refusal audited `sales.kyc-refused` in its own transaction.

### 4.3 Cash limit (P4-Q18 / P4-Q19)

- Cash of the day (§1.1) including this document ≥ `sales.cash.limit-amount` (0 = rule off) → 422 `sales.cash_limit_exceeded` with the day's
  total; refusal audited `sales.cash-limit-refused` in its own transaction.
- Named customers: per customer id; walk-ins: per walk-in mobile when given, else the invoice alone.
- Applies to cash tenders of invoices, cash order advances and cash receipts; refunds are not counted (N13).

---

## 5. Sales returns / credit notes (C10b)

### 5.1 Key entities

| Entity | Content |
|---|---|
| **Sales return** | Branch (= the invoice's), the posted invoice (id, number, date), customer snapshot (from the invoice), return date, year, number (at posting), draft ref, status, reason (3–500), totals (components, taxable, CGST / SGST / UTGST / IGST / Cess, round-off, total), Σ refunded, credit (left open), invoice open amount at posting, approval fields, stock status / document, accounting status / journal |
| **Return line** | The invoice line (unique among posted / pending returns), piece id / tag / HUID, category, purity, weights, figures copied from the invoice line |
| **Return tender** | Mode `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` (with account and reference) or `Credit` |

### 5.2 Business rules

| # | Rule |
|---|---|
| SR-R1 | Invoice `Posted`, of the user's branches, stock `Issued`; return date ≤ invoice date + `sales.return.max-days` (422 `sales.return.window_closed`). The return date is the company's business date of the action: today on draft save and preview, and **reset to the day of *Post* and again to the posting day at the approval** – the window and the open period are re-checked against that day, so a draft saved inside the window cannot be posted, nor an approval answered, after the window has closed (G3-C10b decision 1, AB-C10b-17) |
| SR-R2 | Lines: `Piece` / `OrderPiece` lines of that invoice, whole, not on another posted / pending return (409 `sales.return.line_returned`); service lines refused (400 `sales.return.line_invalid`) |
| SR-R3 | Values = the invoice line's figures; tax per component as N18; round-off only when `sales.invoice.round-off` is on |
| SR-R4 | Σ tenders = total (400 `sales.return.tender_mismatch`); Σ refund tenders ≤ total − invoice open amount (422 `sales.return.refund_exceeds`) |
| SR-R5 | `Credit` only for named customers; walk-in returns are refunded in full (400 `sales.return.credit_invalid`) |
| SR-R6 | Cash refund ≤ the invoice's cash tenders (422 `sales.return.cash_refund_exceeds`) |
| SR-R7 | Workflow `sales.return` (no rule → approved); re-check failure at the answer → `Rejected` with the reason |
| SR-R8 | Posted returns, lines and tenders immutable (repository + trigger); the invoice never changes – its detail lists its returns |
| SR-R9 | An order piece returned leaves the order `Invoiced`; the rate lock is not given back |

### 5.3 Lifecycle, stock and accounting

```
Draft ──post──► Submitted ──(Workflow sales.return)──► Posted ──► stock Pending → Returned | Failed (Retry stock)
  └──cancel──► Cancelled                └─ rejected ──► Rejected        accounting Pending → Posted | Failed
```

Posting (one transaction + outbox): re-check SR-R1..R6 against the posting day (invoice row `FOR UPDATE`, invoice open amount from the
Engine), the return dated the posting day (its year from that day), number `CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}`, `Posted`, audit
`sales.return.posted`, outbox `SalesReturnPostedV1` (pieces) and `SalesReturnAccountingPostedV1`.

Inventory consumer `SalesReturnPostedV1` (idempotent by return id): stock document `SaleReturn` (`SRN/{FY:yy-yy}/{SEQ:4}`), one `SaleReturn`
movement per piece at the cost of its sale issue into the piece's last location, piece `Sold → InStock` (only a piece sold on that invoice);
outbox `StockReturnedFromSaleV1` and `StockSaleReturnRecordedV1`; or `StockSaleReturnRefusedV1` (reason) → stock `Failed`, *Retry stock*
(`sales.return.post`).

### 5.4 Accounting events

**`SALES_RETURN_POSTED` v1 (new)**

| Component | Sides | Typical mapping |
|---|---|---|
| `MetalValue`, `ValueAddition`, `MakingCharges`, `StoneValue`, `HallmarkCharges` (per item category) | Dr | *Sales – jewellery* (or *Sales returns*), as the invoice |
| `Discount` (per item category) | Cr | as the invoice |
| `CGST`, `SGST`, `UTGST`, `IGST`, `Cess` | Dr | Output tax accounts |
| `RoundOffDebit` / `RoundOffCredit` | Dr / Cr | Round-off |
| `Gross` | Cr | *PartyControl* → **CreditNote** item, ref `CN/…` |
| `Refunded` (one line per money tender, with its account) | Dr / Cr | Dr *PartyControl*, Cr *BankAccount* (the line's account) – settles the credit-note item in the journal |

Engine: `SettleOwnItems`, then allocation `[{ invoice number, Gross − Σ Refunded }]` **UpToOpen**; any rest stays an open CreditNote item.
Document type `SalesReturn`, narration *"Credit note CN/… – {customer} – against SI/…"*.

**`STOCK_RETURNED_FROM_SALE` v1 (new, Inventory)**: `InventoryReturned` Dr (inventory by category role) / `CostOfSalesReversed` Cr (cost of
goods sold) per item category; document type `StockSaleReturn`, narration *"COGS reversal for CN/…"*.

### 5.5 Credit-note adjustment on invoices

Tender *Advance* (C9b) lists the customer's open Advance **and** CreditNote items (`AR/…`, `CR/…`, `CN/…`); allocation Exact by number
(SI-R11 unchanged otherwise).

---

## 6. API, permissions, settings, screens

| Endpoint (`/api/v1/sales/…`) | Permission |
|---|---|
| `GET receipts`, `GET receipts/{id}`, `GET receipts/export` | `sales.receipt.view` (export `.export`) |
| `POST receipts`, `PUT receipts/{id}`, `POST receipts/{id}/cancel` | `sales.receipt.create` |
| `POST receipts/{id}/post` | `sales.receipt.post` |
| `GET receipts/{id}/print` | `sales.receipt.print` |
| `GET refunds`, `GET refunds/{id}`, `GET refunds/{id}/print` | `sales.receipt.view` / `.print` |
| `POST refunds`, `PUT refunds/{id}`, `POST refunds/{id}/cancel`, `POST refunds/{id}/post` | `sales.receipt.refund` |
| `GET form/open-debits?customerId&unitId`, `form/open-credits?customerId&unitId` | `sales.receipt.view` |
| `GET form/credit-status?customerId` | `sales.invoice.view` |
| `GET returns`, `GET returns/{id}`, `GET returns/export`, `GET invoices/{id}/returnable` | `sales.return.view` (export `.export`) |
| `POST returns`, `PUT returns/{id}`, `POST returns/{id}/cancel` | `sales.return.create` |
| `POST returns/{id}/post`, `POST returns/{id}/retry-stock` | `sales.return.post` |
| `GET returns/{id}/print` | `sales.return.print` |
| Workflow levels of types `sales.receipt`, `sales.refund`, `sales.return` | Workflow approver configuration |

| Setting (per company) | Default (to be confirmed by the client) |
|---|---|
| `numbering.customer-receipt.format` | `CR/{FY:yy-yy}/{SEQ:4}` |
| `numbering.customer-refund.format` | `RF/{FY:yy-yy}/{SEQ:4}` |
| `numbering.sales-return.format` | `CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}` |
| `sales.credit.limit-action` | `Warn` (`Warn` / `Block` / `Approve`) |
| `sales.kyc.threshold-amount` | 200000 (0 = off) |
| `sales.cash.limit-amount` | 200000 (0 = off) |
| `sales.return.max-days` | 30 (0 = no window) |
| `numbering.stock-sale-return.format` (Inventory) | `SRN/{FY:yy-yy}/{SEQ:4}` |

Audit: `sales.receipt.created|updated|cancelled|submitted|posted|rejected|discount-given`, `sales.refund.*` (same verbs),
`sales.return.*` (same verbs), `sales.invoice.credit-limit-warned`, `sales.kyc-refused`, `sales.cash-limit-refused`,
`sales.order.advance-refunded`, Inventory `inventory.sale-return.posted`.

**Screens:** *Sales → Receipts* (`/sales/receipts`, `WalletOutlined`; tabs *Receipts* / *Refunds*), *New receipt* drawer (§2), refund drawer
(§3), *Sales → Returns* (`/sales/returns`, `RollbackOutlined`), *Sales return* drawer (from the list – choose a posted invoice – or *Return…* on
the invoice detail), detail drawers (allocations / lines, tenders, approval, journal, stock document, *Retry stock*, *Print*); invoice drawer
credit status and KYC / cash messages; advance drawer KYC / cash messages; PDFs *Receipt* (`sales-receipt`), *Refund voucher*
(`sales-refund`), *GST credit note* (`sales-credit-note`). Help per screen.

---

## 7. Acceptance criteria

### 7.1 `CustomerReceipts.Tests.ps1` (C10a)

| # | Criterion |
|---|---|
| CR-00 | Schema (tables, checks, guards, grants), keys, settings, menu *Receipts*, Workflow types `sales.receipt` / `sales.refund`; catalogue 17 events |
| CR-01 | **CR-1**: allocations to two invoices with discount → journal as §1.2, both items settled; `CR/26-27/0001` then `0002` gapless; on-account rest → Advance item with the receipt number |
| CR-02 | Drafts and validation: walk-in / inactive customer, account rule, cheque number, foreign / unknown item, over-allocation, discount without key (403); stale row version 409 |
| CR-03 | Approval: rule → Submitted, approver posts; rejection → Rejected; re-check failure at the answer (item settled meanwhile) → Rejected with the reason |
| CR-04 | Over-allocation race: item reduced in the Engine after the re-check → posting exception `allocation.exceeds_open` (reprocessable) |
| CR-05 | **CR-2** refund of an order's unused advance: AR settled, `advance_held` reduced; refund of an on-account receipt; refund > open 400 |
| CR-06 | Credit limit: Warn (posted, warning and audit), Block (422), Approve (PendingApproval with reason `CreditLimit` → posted after approval); limit null = unlimited; 0 = no credit; pending credit invoices counted |
| CR-07 | KYC: invoice ≥ threshold for walk-in → 422; named without verified KYC → 422; with verified KYC posted; advance ≥ threshold same; threshold 0 = off; refusals audited |
| CR-08 | Cash limit: invoice cash + advance cash + receipt cash of one customer on one day reaching the limit → 422 with the total; under the limit posted; walk-in per mobile; limit 0 = off; refusals audited |
| CR-09 | Immutability with direct SQL as the runtime role (receipts, refunds, allocations); print data |
| CR-10 | Permissions on every endpoint, branch scope (404), masking in list / export / audit; idempotency of the accounting events (one journal each, X4) |
| CR-11 (outage) | Engine stopped: open-item lists and credit status 503, credit invoice save 503; a receipt posted before the stop is journalled after the restart |

### 7.2 `SalesReturns.Tests.ps1` (C10b)

| # | Criterion |
|---|---|
| SR-00 | Schema, keys, settings, menu *Returns*, Workflow type `sales.return`; catalogue 19 events; Inventory type `SaleReturn` |
| SR-01 | **SR-1**: figures as §1.4, `CN/B1/26-27/0001`, journal with the refund settled in it, piece `InStock` with `SRN/…`, COGS reversal = the piece's COGS; second return takes the tax remainder (totals = invoice) |
| SR-02 | **SR-2**: credit invoice partly paid – credit note settles the open rest (UpToOpen), refund ≤ total − open (422 above), Credit leaves a CreditNote item |
| SR-03 | Validation: invoice not posted / other branch, window closed (422), service line 400, line returned twice 409, tender mismatch, walk-in Credit 400, cash refund over the invoice's cash 422 |
| SR-04 | Parallel returns of the same line → one posted, the other 409 |
| SR-05 | Approval and rejection (type `sales.return`); re-check failure at the answer → Rejected |
| SR-06 | Credit-note adjustment: tender *Advance* on a new invoice with `CN/…` → allocation Exact, CreditNote item settled; refund of a credit note through `RF/…` |
| SR-07 | Returned piece sold again on a new invoice (HUID, tag unchanged); returned order piece leaves the order `Invoiced` |
| SR-08 | Stock refusal (piece no longer `Sold` on that invoice) → stock `Failed`, *Retry stock* after correction; immutability with direct SQL; print data |
| SR-09 | Permissions, branch scope, masking; idempotency (redelivered `SalesReturnPostedV1` and accounting events → one stock document, one journal each, X4) |
| SR-10 (outage) | Inventory stopped after posting: stock `Pending` → `Returned` after restart; Engine stopped: invoice open amount 503 at save, accounting `Pending` → `Posted` after restart |

Closed suites: **AP-19..AP-22** (`AutoPosting.Tests.ps1`), `EventMapping` EM-01 (15 → 17 → 19), `SalesInvoices` (tender *Advance* with credit
notes), `SalesOrders` (advance KYC / cash), `Stock` (type list), suites counting menu items, permission keys or Workflow types.

## 8. As-built notes

### C10a (Sprint 25 – customer receipts, refunds, credit limit, KYC, cash limit)

| # | As built | Reason |
|---|---|---|
| AB-C10a-1 | *Post* always submits to Workflow (`ApprovalRequestedV1`, types `sales.receipt` / `sales.refund`, `ApprovalRequiredWithoutRule: false`): `POST receipts/{id}/post` answers `Submitted`; the document is numbered (`CR/…`, `RF/…`) and posted when Workflow answers — at once without a rule, so clients and tests poll for `Posted` | One path for approved and unapproved documents; numbering stays gapless because only an approved document takes a number |
| AB-C10a-2 | Re-check at *Post* and again at the approval answer: the customer is still an active named customer, the period of the date is open and each **stored** allocation is still open in the Engine for its settled amount (allocated + discount). A failure at the answer sets `Rejected` with `"<code>: <message>"` (e.g. `allocation.exceeds_open: …`); a dependency outage is retried | The Engine may have settled the item while the document waited (CR-03); the stored allocations are what the journal will carry |
| AB-C10a-3 | A reduction in the Engine after the re-check is caught by the Engine itself: the receipt's journal becomes the posting exception `allocation.exceeds_open` (Exact allocations), reprocessable after the cause is fixed (CR-04) | Sales cannot lock Engine open items across services |
| AB-C10a-4 | On-account rest of a receipt: the Engine keeps the unallocated party credit as `Advance` open items with the receipt number as their ref (Auto journal, non-invoice side; one item per party line, so a receipt with a discount may leave two items, e.g. 2,400 + 100 for a 2,500 rest); refunds and later invoices use it like an AR advance | §2.4 without a new Engine item kind |
| AB-C10a-5 | KYC and cash checks also run at invoice **draft save** (early message), at *Post invoice* and at the approval answer; the credit check runs at save too (`Block` refuses the save; the *Approve* / *Warn* outcome is only used at posting) | The counter learns of a refusal before scanning more pieces; posting stays the authoritative check |
| AB-C10a-6 | Credit under `Approve`: when Workflow has already approved the invoice, the re-run at the answer stores a credit **warning** instead of asking again | Avoids an approval loop for an approval just given |
| AB-C10a-7 | KYC and cash refusals are audited (`sales.kyc-refused`, `sales.cash-limit-refused`) through an isolated scope (`IIsolatedAudit`), not the failed request's unit of work | The request is rolled back; saving the audit through it would also bump the invoice's row version |
| AB-C10a-8 | Cash of the day: cash tenders of Posted / PendingApproval invoices, cash advances of the customer's orders and Submitted / Posted cash receipts, every branch, the document itself left out; walk-ins counted per mobile, a walk-in without a mobile counts the document alone; refunds are not subtracted; the limit is reached at `total ≥ limit` | §4.3; a refund pays money out and does not undo cash taken in |
| AB-C10a-9 | Defaults `sales.kyc.threshold-amount` and `sales.cash.limit-amount` = 2,00,000 apply to companies without a value: existing companies get the rule at deployment (0 switches a rule off). Closed suite SalesInvoices: SI-00 verifies the KYC of customer C1 (SI-10 invoices 7,27,636.50) and sets the cash limit of its company to 0, because the SI-10..SI-12 stories take more than 2,00,000 cash from C1 in a day (the rule itself is covered by CR-08) | Settings, never code (CLAUDE rule); test data now complies with the rule instead of switching it off |
| AB-C10a-10 | Allocation `document_date` is nullable on receipt and refund allocations | The Engine lookup returns the document date as optional (`CustomerOpenItem.DocumentDate`) |
| AB-C10a-11 | The order drawer's account lookup (`form/bank-accounts`) also accepts `sales.receipt.view` | The receipt and refund drawers use the same branch accounts |
| AB-C10a-12 | Cheque numbers are masked in the audit values; lists and exports do not carry them; the detail shows them to users with `sales.receipt.view` | §6 masking rule (lists, exports, audit) |
| AB-C10a-13 | User Administration seeds the menu *Sales → Receipts* (`WalletOutlined`, order 30) and the placeholder permission `sales.receipt.view` (menu FK) before Sales registers its catalogue; the route is in both `routes.json` files | A first start-up failed on the menu FK without the placeholder |
| AB-C10a-14 | Engine handlers for `CustomerReceiptAccountingPostedV1` / `CustomerRefundAccountingPostedV1` (Exact allocations by document ref); both contracts added to the Development harness of the Sample service (AP-19, AP-20) | Same pipeline as the C6a / C8b events |
| AB-C10a-15 | CR-09 checks immutability with the administrator role: the guards are triggers and apply to every role; the runtime role's grants are checked in CR-00 | The test kit has no password for `nexora_sales_app` |
| AB-C10a-16 | Closed suites: EventMapping EM-01 and SalesInvoices SI-00 catalogue 15 → 17; SalesOrders SO-00 table list (+4 tables); AutoPosting AP-19 / AP-20; SalesInvoices SI-00 C1 KYC (AB-C10a-9) | §7 closed-suite list |
| AB-C10a-17 | Screens: *Sales → Receipts and refunds* (tabs Receipts / Refunds), the New receipt / New refund drawer (layout of `SuppliersPayment.png`: customer, amount, mode, account, open items grid with *Allocate all*, totals), detail view with print (`sales-receipt`, `sales-refund` in `pdf-settings.json`), credit-status line in the invoice drawer and the credit warning on a posted invoice; KYC and cash refusals show the server message | Client screens of §6 |

### C10b (Sprint 25 – sales returns / GST credit notes)

| # | As built | Reason |
|---|---|---|
| AB-C10b-1 | `POST /api/v1/sales/returns/preview` (`sales.return.create`) returns the credit note figures of the ticked lines with `invoiceOpen`, `refundableMax` and `cashRefundable`; the drawer shows them and never computes figures. `GET /api/v1/sales/invoices/{id}/returnable` (`sales.return.view`) lives in its own controller class (`SalesInvoiceReturnsController`) | §6 *no re-pricing in the browser*; the invoices controller keeps `sales.invoice.*` only |
| AB-C10b-2 | Tax of a partial return (N18): each component = `Money(component × taxable share)`; the return is the **last** one when its lines plus the lines of the invoice's **Submitted / Posted** returns cover every invoice line, and then takes `component − Σ earlier`. Drafts, rejected and cancelled returns are not counted | Totals of all returns equal the invoice exactly; an unposted draft must not fix another return's figures |
| AB-C10b-3 | The figures are computed again at *Post* and at the approval answer; when they differ (another return was posted or cancelled meanwhile) the answer is 409 `sales.return.figures_changed` (at the answer: `Rejected` with `"code: message"`); the user saves the draft again | Stored figures are what the journal carries (AB-C10a-2 pattern) |
| AB-C10b-4 | Invoice open amount is read from the Engine (Dr `Invoice` item of the invoice number) only for invoices with a Credit tender; other invoices are fully paid at posting (open 0). 422 `sales.return.invoice_pending` while that invoice's own journal is not posted yet | Avoids an Engine call for counter sales; an unposted invoice has no open item to settle |
| AB-C10b-5 | Refund limits: refunds ≤ max(0, total − invoice open); cash refunds ≤ the invoice's cash tenders − cash refunded by its other Submitted / Posted returns (cumulative) | §5.2; several returns of one cash invoice cannot pay out more cash than was taken |
| AB-C10b-6 | 422 `sales.return.invoice_not_issued` when the invoice's stock is not `Issued` (no pieces, issue pending or refused) | A piece can only come back after Inventory issued it |
| AB-C10b-7 | The unique index `ux_sales_invoice_lines_piece` is replaced by the non-unique `ix_sales_invoice_lines_piece` (posted lines) and a check in `guard_sales_invoice_line()`: a piece may be on another posted invoice line only when that line is on a posted, active return line, else `stock.piece_reserved` (409). Closed suite SalesInvoices SI-00 asserts the index and the guard text instead of the unique index (SR-07) | A returned piece must be sellable again |
| AB-C10b-8 | One active return per invoice line: `ux_sales_return_lines_invoice_line` unique WHERE `is_active`; cancelled and rejected returns set their lines inactive (`Release`), so the line is free again; 409 `sales.return.line_returned` | Parallel returns of one line (SR-04) are settled by the database |
| AB-C10b-9 | Return lines also store `invoice_line_no`, `purity_code` and `hsn_code` (credit note print), and `cost` set once from Inventory's answer (`StockSaleReturnRecordedV1`); no unique index on (return_id, line_no) | The credit note prints without reading the invoice again |
| AB-C10b-10 | `form/open-advances` also returns open `CreditNote` items (field `kind`); a credit note is adjusted on an invoice with tender *Advance* and its CN number, and refunded through *Receipts and refunds* (`form/open-credits` already listed credit notes) | §5.5 without a new tender mode |
| AB-C10b-11 | Inventory: document type `SaleReturn` (`SRN/{FY:yy-yy}/{SEQ:4}`), consumer `inventory.sales-return-posted`; every piece must be on the posted `Sale` document of the return's invoice, else `StockSaleReturnRefusedV1` (`stock.piece_not_sold`) and nothing is created; one document per return (a repeated event answers again) | §5.3; idempotent (X4) |
| AB-C10b-12 | Engine: `SalesReturnAccountingPostedV1` posts Gross (Cr party → `CreditNote` item, ref CN number) and one `Refunded` line per money tender (Dr party / Cr the tender's account), the refund items settled in the journal; the rest settles the invoice `UpToOpen` when it had something open. The refund lines appear as settled Dr items under the CN number | §5.4 |
| AB-C10b-13 | User Administration seeds the menu *Sales → Returns* (`RollbackOutlined`, order 40) and the placeholder permission `sales.return.view`; Workflow type `sales.return` in its `appsettings.json`; route `/sales/returns` in both `routes.json` files | As AB-C10a-13 |
| AB-C10b-14 | Runtime tests SR-00..SR-10: SR-08 provokes the refusal by holding Inventory's consumer back (INSERT on `inventory.stock_documents` revoked until the message is dead-lettered, then granted back) and asking the same return through the Development harness with a piece of another invoice; Retry stock then returns the real pieces; the dead letter is replayed and changes nothing. The four parts of §7.2 first left uncovered (window closed, service line, re-check failure at the approval answer, returned order piece) are covered since the G3-C10b verification by SR-11 / SR-12 (AB-C10b-16); the seven later gaps TC-C10b-1..7 are closed by SR-14..SR-19 and the browser checklist (AB-C10b-17, `Phase4_Test_Coverage_Plan.md`) | Reported transparently; the rules are in `ReturnService` / `SalesReturn` |
| AB-C10b-15 | Screens: *Sales → Returns* (list with export, *New return* with an invoice picker), the return drawer (returnable lines with ticks, server figures and refund limits, *Settled by* rows, reason, *Post return*), detail view with *Retry stock* and *Print credit note* (`sales-credit-note` in `pdf-settings.json`), *Return…* and the list of returns on the invoice detail, credit notes in the invoice's advance tender | Client screens of §6 |
| AB-C10b-16 | G3-C10b verification, runtime tests added (test code only, no product change): **SR-11** a repair-order invoice of a service line plus a counter chain – the service line is listed *Service line* and not returnable, a return naming it is 400 `sales.return.line_invalid` (alone or with the chain), the chain returns; a Stock Reservation order piece invoiced and returned goes back in stock with its SRN while the order stays `Invoiced` with its line invoiced and no hold is restored. **SR-12** the return window: the invoice date is moved back 40 days in the database (the guard `sales_invoices_guard` is disabled and re-enabled inside one transaction, the Audit suite's tamper technique; other sessions wait on the table lock and never see it off) → window shown closed, preview / create 422 `sales.return.window_closed`, *Post* of a draft saved inside the window 422 and still a draft; with a `sales.return` rule a return Submitted inside the window and approved after it closed is `Rejected` by the re-check at the answer with `"sales.return.window_closed: …"`, not numbered, audited; the date is put back. **SR-13** gapless CN numbers under concurrency: six returns posted at once (one `HttpClient`, all requests in flight together), one failing inside its posting transaction after taking its number (test-only trigger on `sales.sales_returns`) → five consecutive numbers without duplicates, the failed one `Submitted` and unnumbered, the sequence not advanced by its attempts (rolled back); its approval answer is dead-lettered, replayed after the trigger is dropped → the next number, one journal, one SRN; every CN number of the branch contiguous from 0001; a duplicate number set by SQL is refused by `ux_sales_returns_number` | Gaps of AB-C10b-14 closed where feasible; remaining gaps in `Phase4_Test_Coverage_Plan.md` |
| AB-C10b-17 | G3-C10b coverage gaps closed (user decisions of 2026-12-24). **Product change – return date (decision 1):** `SalesReturnPreparation.RecheckAsync` checks the window and the open period against the company's business date of today (no longer the draft's date) and returns it; *Post* stamps that date and its year on the return (`SalesReturn.Submit`), and the approval posting stamps the posting day again (`SalesReturn.Post`, the number formatted with that date); the guard trigger already lets a `Submitted` return change, so no migration. **Test seam (decision 2):** `Sales:Testing:ClockOffsetDays` (0–3650, default 0) moves the Sales *business date* (`SalesSettings.LocalDate`, every Sales date rule) forward by whole days; timestamps, tokens, audit times and messaging keep the real clock (a service-wide `TimeProvider` offset would have expired every token). Development only: `EnsureSalesTestSeamsAllowed` runs first in `Program` and refuses to start in any other environment (Reporting:Testing:* pattern). **Runtime tests:** **SR-14** figures changed – lines of one tax code always split exactly (each line's tax is twice its CGST) and two shares always add up (complementary rounding), so the case only arises with three or more returns on an invoice of mixed rates: two chains (GST 3 %) and a bangle under a GST 3 % + cess 1 % code, the trio whose three shares miss the invoice by a paisa found by invoice preview among the candidate weights; a return drafted as the last one while the two others waited is `Rejected` with `figures_changed` after one of them is rejected, and a draft by share is refused 409 at *Post* after another return is submitted, then saved again with the remainder; the three credit notes add up to the invoice. **SR-15** two returns of one invoice posted at once and approved at once: never a wrong total (posted ones consecutive; any refusal or rejection only `figures_changed`); the posted credit notes add up to the invoice. **SR-16** cumulative cash: 40,000 cash taken, the first return refunded in cash, the early draft's cash refused at *Post* by the re-check, one paisa above the rest 422, exactly the rest posted. **SR-17** a Karnataka registered customer from the Kerala branch under GST 3 % + cess 1 %: IGST and cess by share, a part with round-off on (`RoundOffDebit` / `RoundOffCredit` in the journal), the last part the remainder. **SR-18** Sales restarted with the clock offset +2 / +5 days and a 3-day window: a day-0 draft posted on day 2 and a day-0 submission approved on day 2 are dated day 2 (journal too); on day 5 preview, create and *Post* of a day-0 draft are 422 `window_closed` and an approval is `Rejected`, no number taken; Sales back on the real date; the setting refused in Production with a clear message. **SR-19** the captured `ApprovalCompletedV1` of a posted return published again (same event under a new message id, and as a new event) → consumed, nothing posted again. **TC-C10b-7:** `Phase4_C10b_Browser_Checklist.md` | Gaps TC-C10b-1..7 of `Phase4_Test_Coverage_Plan.md` closed |

---

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, mappings, KYC or cash thresholds, credit-limit actions, return windows, number formats or approval levels in business logic; they are mappings, Party terms, settings and Workflow rules
- Sales never writes GL: it publishes accounting events; COGS and its reversal come from Inventory; returns use the invoice's stored figures (no re-pricing in the browser or the server)
- Posted receipts, refunds, returns and their allocations, lines and tenders cannot be updated or deleted (repository + DB trigger)
- GSTINs, KYC numbers, walk-in mobile numbers and bank numbers are sensitive (masked in lists, exports and the audit, never logged); cost is shown only with `inventory.cost.view`

---

Author: admin@nexroa.com · © 2026 NEXORA. All rights reserved.
