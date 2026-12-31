# Phase 4 – Checkpoint C10 Execution Task Plan: Customer Receipts, Refunds, Sales Returns and Sales Controls

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 22, **C10** – sub-checkpoints **C10a** (customer receipts with allocation, customer refunds of advances / credit notes, credit-limit check, KYC and cash-limit rules on invoices, advances and receipts) and **C10b** (sales returns / GST credit notes against posted invoices: pieces back to stock at their cost, COGS reversal, refund or credit, credit-note adjustment on later invoices), N1 |
| Status | **Approved at G1-C10 2026-12-24; G3-C10a approved 2026-12-24; G3-C10b approved 2026-12-24 – C10 closed.** Gates: **G1-C10** (this plan with decisions N1–N34 and cross-service changes E-C10-1..12 in §3.2 / §7, **and** the sprint file `SalesReturnsAndReceipts.md` and `Phase4_Database_Design.md` §22–§23 written with it) → C10a implementation → **G3-C10a** → C10b implementation → **G3-C10b** |
| Specification | `docs/sprints/SalesReturnsAndReceipts.md` (new), `Phase4_Database_Design.md` §22–§23, plan §7.4 / §7.5 / §8.2 / §8.3 / §9 / §15 (P4-Q6, P4-Q18, P4-Q19), `SalesInvoices.md` (invoices, tenders, SI-R7), `SalesOrders.md` (advances, cancellation refund), `SupplierPayments.md` (allocation model, cash limit), `SupplierBills.md` §2 (debit-note model), `PartyMaster.md` §1.4 / §1.5 (credit limit, KYC), `StockManagement.md`, `ReceivablesPayables.md` |
| Depends on | C1 (Party terms: credit limit / credit days, KYC records, `PartyLookup.has_verified_kyc`), C4 (pieces, movement type `SaleReturn` already in the model), C6 (Engine allocations by document ref, `UpToOpen`, party item kind `CreditNote`, `OpenItems.ListForParty` with `open_debit` / `open_credit`), C8 (advances `AR/…`), C9 (invoices, tenders, `SettleOwnItems`, sale issue and COGS; **G3-C9b approved 2026-12-24**); Workflow (2A); accounting events (2B) |
| Scope | **C10a:** *Customer receipt* (named customer, mode, bank / cash account, amount, allocation grid of the customer's open debit items, settlement discount, rest on account as an advance; approval; `CR/{FY:yy-yy}/{SEQ:4}`; `CUSTOMER_RECEIPT_RECEIVED`), *Customer refund* (pays back open credit items – advances `AR/…`, on-account receipts `CR/…`, credit notes `CN/…` (C10b) – `RF/{FY:yy-yy}/{SEQ:4}`; `CUSTOMER_REFUND_PAID`), **credit-limit check** on Credit tenders (Warn / Block / Approve, P4-Q6), **KYC rule** (verified KYC above `sales.kyc.threshold-amount` on invoices and advances, P4-Q18 / P4-Q19), **cash limit** (cash from one customer per day on invoices, advances and receipts, P4-Q18 / P4-Q19), receipt and refund prints. **C10b:** *Sales return* against one posted invoice (whole piece lines, invoice prices – no re-pricing, tax at the invoice's components), GST credit note `CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}`, refund tenders and / or credit (named customers), approval, `SALES_RETURN_POSTED`, Inventory sale return (`SaleReturn` stock document, piece back `InStock` at its cost) with `STOCK_RETURNED_FROM_SALE` (COGS reversal), credit-note adjustment on later invoices (tender *Advance* extended), credit-note print. **Not in C10:** return of repair / service lines (N22), exchange of a returned piece in the same document (a return plus a new invoice), old-gold exchange (C14), sales register / GST summary / credit-note register (C12), reconciliation of documents ↔ journals (C11), Docker / IIS wiring (N34) |
| Closes | Plan §7.4 (sales return, customer receipt), §9.1 `sales.invoice` reason *credit over limit*, P4-Q6 / P4-Q18 / P4-Q19 for Sales; the C8 / C9 deferrals (*"KYC and cash-limit rules (C10 – they will apply to advances too)"*, *"refunds of unused advances (C10)"*, *"credit-limit check in C10"*, SI-R7 *"corrections by sales return (C10)"*) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-24, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Catalogue holds **15** event definitions; no `CUSTOMER_RECEIPT_RECEIVED`, `CUSTOMER_REFUND_PAID`, `SALES_RETURN_POSTED` or `STOCK_RETURNED_FROM_SALE` (plan §8.2 lists the first and third as "new") | Four new codes, all v1 (E-C10-2): 17 after C10a, 19 after C10b; EM-01 count updated |
| F2 | Engine payload already supports `Allocations` with `Exact` / `UpToOpen`, `PartyItemKind` (`CreditNote` / `Advance`, non-invoice side only – `OpenItemWriter.Kind`) and `SettleOwnItems` (in-journal settlement, then allocations) | Receipts reuse the supplier-payment shape (Exact); refunds use Exact against credit items; the credit note uses `PartyItemKind = CreditNote` + `SettleOwnItems` (refund tenders) + `UpToOpen` to the invoice – **handler code only, no Engine model change** (E-C10-3) |
| F3 | `IsCustomerEvent` lists `CUSTOMER_ADVANCE_RECEIVED`, `SALES_INVOICE_POSTED`, `SALES_ORDER_CANCELLED`, `SALES_TAX_INVOICE_POSTED` | The three new Sales events are added (receivable account) |
| F4 | `OpenItems.ListForParty` returns items (kind, side, document ref, due date, open amount) and `open_debit` / `open_credit`; Sales already calls it (`form/open-advances`, C9b) with `accounts.receivables.lookup` | Receipt grid, refund grid and the **credit exposure** (open debit − open credit, every branch) come from it without a new key |
| F5 | Party: terms hold `credit_limit` (null = unlimited) and `credit_days`; KYC records with verification; `PartyLookup` returns `credit_limit`, `credit_days`, `has_verified_kyc`, `is_walk_in`; walk-in customers cannot have credit or KYC | Credit-limit and KYC rules need **no Party change** (E-C10-12 check only) |
| F6 | Sales settings: no `sales.kyc.*`, `sales.cash.*`, `sales.credit.*`, `sales.return.*`; Purchasing implements `purchasing.payment.cash-limit` (sum of the party's cash on the day, refusal audited in its own transaction, AB-7 of C6a) | Sales settings added (N29); cash-limit check mirrors the Purchasing pattern |
| F7 | Inventory: movement type `SaleReturn` exists (C4, unused); stock document types end with `Sale` (C9a); piece statuses have no transition `Sold → InStock`; pieces keep `cost_total` after the sale | New stock document type `SaleReturn`, piece transition `ReturnFromSale`, consumer and COGS-reversal event (E-C10-4) |
| F8 | Sales invoice lines store `tax` per line; the header stores `cgst` / `sgst` / `utgst` / `igst` / `cess`; invoice and lines are immutable (trigger) | Credit-note tax = the returned lines' tax split in the invoice's component proportions, the last return taking the remainder (N18) – no `TaxService` call |
| F9 | Tender `Advance` (C9b) lists the customer's **Advance** open items (`form/open-advances`) and allocates them Exact by AR number | Extended to **CreditNote** items (credit notes and on-account receipts are adjustable on a new invoice, N26) |
| F10 | Workflow refuses transaction types not in `Workflow:TransactionTypes` (has `sales.invoice`, `sales.order.cancel`) | `sales.receipt`, `sales.refund`, `sales.return` added (E-C10-8) |
| F11 | Order advances (C8b) accept `Cash` with a cash account; no KYC / cash rule | C10a applies both rules to advances (N10, N12) |
| F12 | Number formats support `{BRANCH}` and per-branch sequences (C9a) | `CN/{BRANCH}/…` without new code; `CR/…`, `RF/…` per company |

## 1. Deliverables

1. **Customer receipts** (`SalesReturnsAndReceipts.md` §2): drafts, allocation grid, settlement discount, on-account rest, approval, posting,
   accounting answer, list, export, print (C10a).
2. **Customer refunds** (§3): pay back open Advance / on-account / credit-note items of a customer, approval, posting, print (C10a; credit notes
   become refundable when C10b lands).
3. **Sales controls** (§4): credit-limit check (Warn / Block / Approve), KYC rule, cash limit – on invoices, order advances and receipts (C10a).
4. **Sales returns / credit notes** (§5): drafts against a posted invoice, returnable lines, refund / credit tenders, approval, posting,
   stock and accounting answers, credit-note adjustment on new invoices, print (C10b).
5. **Accounting**: catalogue entries (E-C10-2), Engine handlers (E-C10-3), AP cases.
6. **Inventory**: sale-return consumer, stock document `SaleReturn`, piece `ReturnFromSale`, `STOCK_RETURNED_FROM_SALE` (C10b).
7. **App**: *Sales → Receipts* (tabs *Receipts* / *Refunds*), *New receipt* drawer (layout of the client's *Supplier payment* screen), refund
   drawer, *Sales → Returns*, *Sales return* drawer (from the list or *Return…* on the invoice detail), credit-limit / KYC / cash messages in the
   invoice and advance drawers, PDFs (receipt, refund, credit note), help.
8. **Tests**: `CustomerReceipts.Tests.ps1` CR-00..CR-11, `SalesReturns.Tests.ps1` SR-00..SR-10, AP-19..AP-22, closed-suite updates.
9. **Docs**: as-built notes, overview change log, `Local_Development_Setup.md`, plan §19.

## 2. Design

### 2.1 Layers (Sales)

| Layer | Content |
|---|---|
| Domain | `CustomerReceipt` + `CustomerReceiptAllocation`; `CustomerRefund` + `CustomerRefundAllocation`; `SalesReturn` + `SalesReturnLine` + `SalesReturnTender`; status machines (`SalesReturnsAndReceipts.md` §2.3 / §3 / §5.3); `SalesControls` value objects (credit exposure, cash-of-day, KYC decision); error codes `sales.receipt.*`, `sales.refund.*`, `sales.return.*`, `sales.credit_limit_exceeded`, `sales.kyc_required`, `sales.cash_limit_exceeded` |
| Application | Commands create / update / cancel / post per document; approval and accounting answer handlers (shared consumers extended, as C8b / C9); `SalesControls` service (one place for the three rules, used by invoices, advances, receipts); `ReturnPricing` (shares from the invoice); stock answer handlers (C10b); queries (lists, details, exports, print data, form options: open debit items, open credit items, returnable lines, credit status) |
| Infrastructure | EF mappings (§22), repositories, sequences `CustomerReceipt` / `CustomerRefund` / `SalesReturn`, guard-trigger migrations, Engine `OpenItems` adapter (exists), Wolverine routing |
| Api | `CustomerReceiptsController`, `CustomerRefundsController`, `SalesReturnsController`, `SalesFormController` additions |

### 2.2 Customer receipt (C10a)

- Header: branch, **named** customer (Customer / Both, active, not walk-in), date (today, company time zone), mode (`Cash` / `Card` / `Upi` /
  `BankTransfer` / `Cheque`), bank / cash account (cash → cash account; others → bank account, as SO-R11), reference, cheque number / date
  (Cheque), amount, notes.
- Allocation grid = the customer's **open debit items** (Invoice, Opening debit) of the user's branches from the Engine, oldest due first;
  per row *Allocate* and *Discount*; Σ allocated + Σ discount ≤ each item's open amount; Σ allocated ≤ amount; the rest = **on account**
  (becomes an Advance open item with the receipt number). Discount needs `sales.receipt.discount` (audited); no automatic early discount
  for customers (N6).
- Approval: Workflow `sales.receipt` (configured rules, e.g. amount or discount); no rule → approved at once.
- Posting (one transaction + outbox): re-check open items (Engine) and the cash limit, number `CR/…`, `Posted`, audit, outbox
  `CustomerReceiptAccountingPostedV1` (`CUSTOMER_RECEIPT_RECEIVED`: `Received` Dr bank / Cr party; `Discount` Dr *Discount allowed* /
  Cr party; allocations Exact by document ref). Over-allocation after a race → posting exception `allocation.exceeds_open` in the Engine (as SP-06).

### 2.3 Customer refund (C10a)

- Header: branch, named customer, date (today), mode / account / reference (money modes), reason (required), allocation grid = the customer's
  **open credit items** (Advance `AR/…` / `CR/…` on account, CreditNote `CN/…`) with *Refund* per row; Σ = amount.
- Workflow `sales.refund` (no rule → approved). Posting: number `RF/…`, outbox `CustomerRefundAccountingPostedV1` (`CUSTOMER_REFUND_PAID`:
  `Refunded` Dr party / Cr bank; allocations Exact). An order's `AR/…` refunded here reduces that order's `advance_held` (N8).
- Cash refunds are not limited by the receipt cash limit (that limit is on money received, N13); refund of a credit note in cash is limited by
  N25 when the credit note itself is refunded on the return.

### 2.4 Sales controls (C10a)

| Control | Where | Rule |
|---|---|---|
| **Credit limit** (P4-Q6) | Invoice with a *Credit* tender (save, post, approval answer) | exposure = Engine `open_debit − open_credit` of the customer (all branches) + Σ Credit tenders of the customer's posted invoices whose accounting is still `Pending` + this invoice's Credit; limit = Party `credit_limit` (null = unlimited, 0 = no credit). Exposure > limit → `sales.credit.limit-action`: **Warn** (default – posted, the drawer and detail show *"Credit limit exceeded: exposure ₹x of ₹y"*, audited `sales.invoice.credit-limit-warned`), **Block** (422 `sales.credit_limit_exceeded`), **Approve** (approval reason `CreditLimit` → Workflow `sales.invoice`). Engine down → 503 at save / post (no credit decision without the balance) |
| **KYC** (P4-Q18 / Q19) | Invoice (total), order advance (amount) | total / amount ≥ `sales.kyc.threshold-amount` (0 = off) → the customer must be named **and** have a verified KYC record (`PartyLookup.has_verified_kyc`); otherwise 422 `sales.kyc_required` (walk-in: *"record the sale against a named customer with verified KYC"*), audited `sales.kyc-refused` in its own transaction |
| **Cash limit** (P4-Q18 / Q19) | Cash tenders of invoices, cash order advances, cash customer receipts | Σ cash received from the customer on that date (posted and pending documents of the three kinds, this one included) ≥ `sales.cash.limit-amount` (0 = off) → 422 `sales.cash_limit_exceeded` with the day's total, audited `sales.cash-limit-refused` in its own transaction. Walk-in: per walk-in mobile when given, else per invoice |

Checked at save (early message), at posting and at the approval answer (re-check failure → `Rejected` with the reason, as SP-08).

### 2.5 Sales return / credit note (C10b)

- Against **one posted invoice** of the user's branches, stock status `Issued` (or `None` – no piece lines, nothing to return, N22); return date
  (today) ≤ invoice date + `sales.return.max-days` (default 30; 0 = no window) → else 422 `sales.return.window_closed`.
- Lines: the invoice's `Piece` / `OrderPiece` lines not yet on a posted / pending return; **whole lines only** (a piece cannot be partly
  returned); values copied from the invoice line (metal, value addition, making, discount, stones, hallmarking, taxable, tax) – no re-pricing,
  no board rate (plan §7.4). Tax components: N18. Round-off: when `sales.invoice.round-off` is on, the credit note total is rounded to the
  rupee (`RoundOff*` component), else none.
- Settlement of the credit note total: **refund tenders** (`Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` with account) and / or **Credit**
  (left open as a `CreditNote` item, named customers only). Walk-in → refund in full. Before refunds, the credit note settles what is still open
  on the invoice (credit sales): refund ≤ total − invoice open (read from the Engine at save and post); cash refund ≤ the invoice's cash tenders
  (N25).
- Approval: Workflow `sales.return` (configured rules); no rule → approved at once.
- Posting (one transaction + outbox): re-check (window, lines free – `FOR UPDATE` on the invoice row, invoice open amount), number
  `CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}`, `Posted`, stock `Pending`, accounting `Pending`; outbox `SalesReturnPostedV1` (pieces → Inventory) and
  `SalesReturnAccountingPostedV1` (`SALES_RETURN_POSTED`).
- Accounting (`SALES_RETURN_POSTED` v1): revenue components per item category **Dr** (mirror of the invoice), `Discount` **Cr**, output taxes
  **Dr**, `RoundOffDebit` / `RoundOffCredit`, `Gross` **Cr** party (kind `CreditNote`, ref `CN/…`), one `Refunded` line per money tender
  (Dr party / Cr the tender's bank / cash account). Engine: `SettleOwnItems` (refund lines settle the credit-note item), then allocation
  `[{ invoice number, rest }]` **UpToOpen**; whatever remains stays an open `CreditNote` item.
- Inventory consumer `SalesReturnPostedV1` (idempotent): stock document `SaleReturn` (`SRN/{FY:yy-yy}/{SEQ:4}`), `SaleReturn` movement per piece
  **at the cost of its sale issue** into the piece's last location (the sale branch), piece `Sold → InStock` (HUID, tag unchanged); outbox
  `StockReturnedFromSaleV1` (`STOCK_RETURNED_FROM_SALE`: `InventoryReturned` Dr / `CostOfSalesReversed` Cr per item category) and the answer
  `StockSaleReturnRecordedV1` / `StockSaleReturnRefusedV1` (stock status `Failed` + *Retry stock*, as M27).
- Order lines are not reopened by a return; the order stays `Invoiced` and its rate lock is not given back (N23).

### 2.6 Permissions and gRPC

| Key | Use |
|---|---|
| `sales.receipt.view|create|post|export|print` | receipts (`create` drafts / cancels own drafts; `post` submits and posts) |
| `sales.receipt.discount` | discount on a receipt allocation |
| `sales.receipt.refund` | create and post customer refunds (viewed with `sales.receipt.view`) |
| `sales.return.view|create|post|export|print` | sales returns / credit notes |

Client `nexora-sales` adds no key (receivables lookup, stock view exist). Inventory's consumer needs no key. Engine: no new key.

### 2.7 Frontend

`App/src/domains/sales/*`: `ReceiptsPage` (tabs *Receipts* / *Refunds*, filters, export), `NewReceiptDrawer` (layout of `docs/Customer/SuppliersPayment.png`
for a customer: customer, date, mode, account, reference, amount; grid *Document, Date, Due, Open, Allocate, Discount*; *Allocate oldest first*;
summary *Allocated, Discount, On account*; *Post receipt*), `RefundDrawer`, `ReturnsPage`, `SalesReturnDrawer` (invoice summary, returnable
lines with checkbox, totals, refund tenders / credit, reason, *Post return*), detail drawers with journal, stock document, *Retry stock*,
*Print*; invoice drawer: credit status line (*Exposure ₹x of limit ₹y*), KYC / cash messages; order advance drawer: KYC / cash messages; tender
*Advance* shows credit notes and on-account receipts. PDFs `receiptPrint.ts` (`exports.sales-receipt`), refund (`exports.sales-refund`),
credit note (`exports.sales-credit-note`, GST credit note with the original invoice number / date). Functions ≤ 30 lines, no new npm packages.

## 3. Code affected

### 3.1 Within C10
`Api/src/Services/Sales/*` (receipts, refunds, returns, controls), `App/src/domains/sales/*`, help content, two new test suites.

### 3.2 Changes outside C10 scope – **each needs its own approval** (§7)

| Item | Where | Change | Sub |
|---|---|---|---|
| **E-C10-1** | Contracts | `AccountingSourceEvents.cs`: `CustomerReceiptAccountingPostedV1`, `CustomerRefundAccountingPostedV1` (a), `SalesReturnAccountingPostedV1`, `StockReturnedFromSaleV1` (b) – all `(Document, Lines, Allocations)` as the existing Sales events; `Sales/SalesEvents.cs`: `SalesReturnPostedV1` (b); `Inventory/…`: `StockSaleReturnRecordedV1`, `StockSaleReturnRefusedV1` (b) | a / b |
| **E-C10-2** | Accounting Configuration (data) | `accounting-events.json`: `CUSTOMER_RECEIPT_RECEIVED` v1 (`Received` Dr/Cr, `Discount` Dr/Cr; roles `PartyControl`, `BankAccount`; dims branch, partyCategory, paymentMethod), `CUSTOMER_REFUND_PAID` v1 (`Refunded` Dr/Cr; same roles / dims) (a); `SALES_RETURN_POSTED` v1 (mirror of `SALES_TAX_INVOICE_POSTED` with opposite sides + `Refunded`; dims + itemCategory), `STOCK_RETURNED_FROM_SALE` v1 (`InventoryReturned` Dr, `CostOfSalesReversed` Cr; dims branch, itemCategory) (b) | a / b |
| **E-C10-3** | Accounting Engine | Codes and `From(...)`: receipt (Exact), refund (Exact), return (`PartyItemKind = CreditNote`, `SettleOwnItems = true`, `UpToOpen`), stock return (no party); handlers; `IsCustomerEvent` adds the three Sales codes. No model / schema change (F2) | a / b |
| **E-C10-4** | Inventory | Consumer `SalesReturnPostedV1` → stock document type `SaleReturn` (setting `numbering.stock-sale-return.format` = `SRN/{FY:yy-yy}/{SEQ:4}`), movement `SaleReturn` at the sale issue's cost, piece `ReturnFromSale` (`Sold → InStock`, only for a piece sold on that invoice); outbox `StockReturnedFromSaleV1`, answers; migration `SaleReturnDocuments` (`ck_stock_documents_type` + `SaleReturn`) | b |
| **E-C10-5** | Party | **No code change expected** (F5); verified in S1 | – |
| **E-C10-6** | Identity (configuration) | None expected (§2.6); re-checked in S1 | – |
| **E-C10-7** | User Administration | Menu `sales.receipts` (*Receipts*, `WalletOutlined`) (a) and `sales.returns` (*Returns*, `RollbackOutlined`) (b) in group *Sales* after *Invoices* | a / b |
| **E-C10-8** | Workflow (configuration) | `Workflow:TransactionTypes`: `"sales.receipt": "Customer receipt"`, `"sales.refund": "Customer refund"` (a), `"sales.return": "Sales return"` (b) | a / b |
| **E-C10-9** | Wiring | No new service; gateway `/api/v1/sales/{everything}` covers the new routes; runner suites `CustomerReceipts`, `SalesReturns` with outage cases; `Local_Development_Setup.md` | a / b |
| **E-C10-10** | App (outside `domains/sales`) | Both `routes.json`, route config, menu icons, help registry, `pdf-settings.json` `exports.sales-receipt`, `exports.sales-refund` (a), `exports.sales-credit-note` (b) | a / b |
| **E-C10-11** | Closed suites | `AutoPosting` **AP-19** (`CUSTOMER_RECEIPT_RECEIVED`: two invoices allocated, discount, rest Advance), **AP-20** (`CUSTOMER_REFUND_PAID`: AR refunded Exact) (a), **AP-21** (`SALES_RETURN_POSTED`: refund settled in-journal, rest `UpToOpen` to a credit invoice, CreditNote rest), **AP-22** (`STOCK_RETURNED_FROM_SALE`) (b); `EventMapping` EM-01 (15 → 17 → 19); `SalesInvoices` (tender *Advance* with a credit note – SI-12 unchanged); `SalesOrders` (advance KYC / cash rules – SO case added only if a count changes); `Stock` (type list); suites counting menu items, permission keys or Workflow types; Sample harness publishes the new events | a / b |
| **E-C10-12** | Sales (C9 code) | `form/open-advances` returns Advance **and** CreditNote items (N26); invoice posting runs the C10a controls; order advance posting runs KYC / cash rules | a / b |

**No user action expected** (no new database, secret or Identity client key); Identity restart not needed unless E-C10-6 finds a gap.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C10a-*`; baseline build 0 / 0; complete-suite baseline 706/706 from G3-C9b | – |
| S1 | Contracts (E-C10-1 a); catalogue (E-C10-2 a); Engine receipt / refund handlers (E-C10-3 a); AP-19 / AP-20; `AutoPosting`, `EventMapping` green; E-C10-5 / E-C10-6 checks | – |
| S2 | Sales migration `ReceiptsAndRefunds` (§22 C10a); receipts and refunds (drafts, grids, approval – E-C10-8 a, posting, answers, lists, export, print data) | – |
| S3 | Settings (N29); `SalesControls` (credit limit, KYC, cash limit) wired into invoices, advances, receipts (E-C10-12 a) | – |
| S4 | Menu (E-C10-7 a), App *Receipts* / *Refunds*, drawers, control messages, PDFs, help (E-C10-10 a) | – |
| S5 | `CustomerReceipts.Tests.ps1` CR-00..CR-11, closed suites (E-C10-11 a); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C10a** |
| S6 | Snapshot `YOA-pre-P4-C10b-*`; contracts / catalogue / Engine (E-C10-1..3 b), AP-21 / AP-22; Inventory sale return (E-C10-4) | – |
| S7 | Sales migration `SalesReturns` (§22 C10b); returns (returnable lines, shares, tenders, approval, posting, answers, retry stock), credit-note adjustment (E-C10-12 b) | – |
| S8 | App *Returns*, drawer, *Return…* on the invoice detail, credit-note PDF (E-C10-10 b); `SalesReturns.Tests.ps1` SR-00..SR-10, closed suites (E-C10-11 b); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C10b** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `CustomerReceipts.Tests.ps1` | CR-00..CR-11 (C10a; CR-11 outage) – `SalesReturnsAndReceipts.md` §7.1. Worked examples: **CR-1** receipt allocating two credit invoices with a discount and an on-account rest; **CR-2** refund of an order's unused advance |
| `SalesReturns.Tests.ps1` | SR-00..SR-10 (C10b; SR-10 outage) – §7.2. Worked examples: **SR-1** return of one piece of SI-1 (card refund); **SR-2** return against a credit invoice (credit note settles the open invoice, rest refunded) |
| `AutoPosting.Tests.ps1` | AP-19 / AP-20 (a), AP-21 / AP-22 (b) – each idempotent on redelivery (X4) |
| closed suites | E-C10-11 |
| complete suite | every suite with `-IncludeOutageTests` at G3-C10a and G3-C10b |

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`; the suites above;
complete suite with outage tests (all green or each failure explained) at each G3. No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| N1 | Checkpoint size | **C10a (receipts, refunds, credit limit, KYC, cash limit) and C10b (sales returns / credit notes, stock return, COGS reversal)**, each with its own G3; one G1 | One checkpoint C10; returns first |
| N2 | Receipt customer | **Named customers only** (walk-in sales are always paid in full, M18) | Receipts from walk-ins |
| N3 | Receipt date | **Today (company time zone), not editable** | Back-dating with a permission |
| N4 | Allocation targets | **The customer's open debit items (Invoice, Opening) of the user's branches**, by document ref, Exact | Any branch's items |
| N5 | Unallocated rest | **Stays on account as an Advance open item with the receipt number** (adjustable on invoices, refundable) | Refuse unallocated amounts |
| N6 | Receipt discount | **Manual settlement discount per allocation with `sales.receipt.discount`, audited; no automatic early discount for customers** | Early discount from Party terms (as suppliers) |
| N7 | Refund document | **Separate *Customer refund* (`RF/…`) paying back open credit items (AR, on-account CR, CN) Exact** | Negative receipts; refund only through order cancellation |
| N8 | Refund of an order advance | **Allowed for open AR amounts; the order's `advance_held` is reduced; the order itself is not cancelled** | Only by cancelling the order (C8b) |
| N9 | Credit-limit action (P4-Q6) | **Setting `sales.credit.limit-action` Warn / Block / Approve, default Warn**; exposure as §2.4 (Engine balance + pending credit invoices + this credit) | Always block |
| N10 | KYC rule (P4-Q18 / Q19) | **Invoice total or advance amount ≥ `sales.kyc.threshold-amount` (default 2,00,000.00 – to be confirmed by the client) needs a named customer with a verified KYC record; refused and audited otherwise** | Warn only; PAN on the party instead of a KYC record |
| N11 | KYC aggregation | **Per document** (invoice total / advance amount) | Per customer per day |
| N12 | Cash limit (P4-Q18 / Q19) | **Σ cash received from one customer on one day (invoices, advances, receipts; posted and pending) must stay below `sales.cash.limit-amount` (default 2,00,000.00 – to be confirmed by the client; 0 = off); refused 422 and audited** | Per document; warn only |
| N13 | Cash limit scope | **Money received only** (refunds in cash are not counted) | Count refunds too |
| N14 | Walk-in cash aggregation | **Per walk-in mobile when given, else the invoice alone** | Refuse cash ≥ limit for walk-ins without mobile |
| N15 | Return scope | **One posted invoice per return; whole `Piece` / `OrderPiece` lines; several returns per invoice until every piece line is returned** | Partial lines; several invoices per return |
| N16 | Return window | **`sales.return.max-days` (default 30; 0 = no window) from the invoice date** | No window |
| N17 | Return value | **The invoice line's figures exactly (no re-pricing, plan §7.4)** | Re-price at today's board rate |
| N18 | Credit-note tax | **Each invoice tax component (CGST / SGST / UTGST / IGST / Cess) × Σ returned lines' tax ÷ Σ invoice lines' tax, rounded to 2 decimals per component (away from zero); the last return of an invoice takes the remainder of every component** (SR-1: CGST / SGST 1,337.37 each, the second return 1,337.36 each) | Re-resolve tax through `TaxService` |
| N19 | Credit-note numbering | **`CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}` (setting `numbering.sales-return.format`), gapless per branch and year, at posting** | Per company |
| N20 | Return settlement | **Credit note first settles what is still open on the invoice (UpToOpen); then refund tenders and / or Credit (CreditNote item) for named customers; walk-in refunded in full** | Always refund in full |
| N21 | Stock of returned pieces | **Back `InStock` in the piece's last location (sale branch) at the cost of its sale issue; COGS reversed by Inventory's own event `STOCK_RETURNED_FROM_SALE`** | Return to a chosen location; COGS reversal inside the credit-note journal |
| N22 | Service / repair lines | **Not returnable in C10** (a repair is done work; corrections by a later document) | Value-only return of service lines |
| N23 | Returned order pieces | **The order stays `Invoiced`; the rate lock is not given back** | Reopen the order line |
| N24 | Return approval | **Workflow `sales.return` (configured rules); no rule → automatic** | Every return approved |
| N25 | Cash refund on a return | **≤ the cash tenders of the original invoice** (no conversion of card / UPI payments into cash) | No limit |
| N26 | Credit-note adjustment | **Tender *Advance* lists Advance and CreditNote items (AR, CR on account, CN), Exact by number** | Separate tender mode *Credit note* |
| N27 | Returned piece re-sale | **Normal stock again (new invoice; HUID / tag unchanged)** | Quarantine status before re-sale |
| N28 | Permission keys | **§2.6 (`sales.receipt.*`, `sales.receipt.discount`, `sales.receipt.refund`, `sales.return.*`)** | Separate `sales.refund.*` keys |
| N29 | Settings (data, defaults to be confirmed by the client) | **`numbering.customer-receipt.format` (`CR/{FY:yy-yy}/{SEQ:4}`), `numbering.customer-refund.format` (`RF/{FY:yy-yy}/{SEQ:4}`), `numbering.sales-return.format` (`CN/{BRANCH}/{FY:yy-yy}/{SEQ:4}`), `sales.credit.limit-action` (Warn), `sales.kyc.threshold-amount` (200000), `sales.cash.limit-amount` (200000), `sales.return.max-days` (30); Inventory `numbering.stock-sale-return.format` (`SRN/{FY:yy-yy}/{SEQ:4}`)** | Other defaults |
| N30 | Accounting event identity | **Four new codes v1 (F1)**: `CUSTOMER_RECEIPT_RECEIVED`, `CUSTOMER_REFUND_PAID`, `SALES_RETURN_POSTED`, `STOCK_RETURNED_FROM_SALE` | Refunds through `SALES_ORDER_CANCELLED` |
| N31 | Posted document changes | **Receipts, refunds, returns, their lines / allocations / tenders immutable (repository + trigger)**; drafts cancellable; corrections by a new document (or a manual Engine allocation) | Cancel with reversal |
| N32 | Stock refusal after a return | **Stock status *Failed* with the reason and *Retry stock*; the credit note stays posted** (as M27) | Hold the credit note until the stock answer |
| N33 | Prints | **Client-side PDFs: receipt, refund voucher, GST credit note (original invoice number / date, reason, HSN, taxes, amount in words, logo from `docs/reference`)** | Server-side PDF |
| N34 | Deployment wiring | **Local Development only** (as M32) | Docker and production gateway now |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Legal thresholds (KYC, cash) differ from the client's reading of the law | Settings with defaults *to be confirmed by the client*; 0 switches a rule off; no code change |
| Credit exposure stale while the Engine lags behind | Pending credit invoices of Sales added to the Engine balance; Engine down → 503 (no decision without data) |
| Credit note settles a credit invoice that was paid meanwhile | `UpToOpen`: the rest stays a CreditNote item; refunds limited to total − invoice open at posting; AP-21 |
| Piece sold again before the return's stock answer | Inventory refuses (piece not `Sold` on that invoice) → stock *Failed* + *Retry stock*; SR case |
| Cost of the returned piece differs from the COGS posted | Return at the cost of the sale issue (Inventory knows it); AP-22 / SR case compares COGS and its reversal |
| Engine handler changes touch other events | New codes only; existing payload features (F2); full `AutoPosting` suite at S1 / S6 |
| Large checkpoint | N1 split with two G3 gates |

## 9. Close-out

Stop for **G3-C10a** after S5 and for **G3-C10b** after S8 with results, deviations and remaining risks. C11 is not started without the user's
go-ahead.

---

© 2026 NEXORA. All rights reserved.
