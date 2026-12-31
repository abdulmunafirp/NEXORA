# Phase 4 – Checkpoint C6 Execution Task Plan: Supplier Payments and Purchase Returns

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 19, **C6** – sub-checkpoints **C6a** (supplier payments) and **C6b** (purchase returns), Z1 |
| Status | **G1-C6 approved 2026-12-19** (snapshot `YOA-pre-P4-C6a-20261219-222335.zip`). Gates: **G1-C6** (this plan with decisions Z1–Z24 and cross-service changes E-C6-1..14 in §7, **and** the sprint file `SupplierPayments.md`, `SupplierBills.md` §2 and `Phase4_Database_Design.md` §14–§15 written with it) → C6a implementation → **G3-C6a** → C6b implementation → **G3-C6b** |
| Specification | `docs/sprints/SupplierPayments.md` (new), `docs/sprints/SupplierBills.md` §2 (new), `Phase4_Database_Design.md` §14–§15, `ReceivablesPayables.md` §1.3–§1.4, `CashAndBank.md`, `AccountingEventMapping.md`, `StockManagement.md` |
| Depends on | C5 (G3-C5 approved 2026-12-19: Purchasing, posted bills as payable open items with our number as document ref); C4 (lots, pieces, pool, issues); Phase 2B open items, allocations (P2B-Q5), bank accounts, posting exceptions; Workflow (2A) |
| Scope | **C6a:** Engine allocation by document ref inside event postings, `OpenItems.ListForParty` and `BankAccountLookup` gRPC, `SUPPLIER_PAYMENT_MADE`, supplier payments (money, early discount, advance, cash limit, approval, numbering) and the client's *Supplier payment* screen. **C6b:** purchase returns (debit notes) against posted bills, Inventory `PurchaseReturn` stock document, `PURCHASE_RETURN_POSTED` with stock value and price variance, `CreditNote` open item with `UpToOpen` allocation; fix F-C5-3. **Not in C6:** settlement in fine gold weight (C7), payment cancellation / reversal in Purchasing (Z20), TDS, cheque printing, Docker / IIS wiring (Z24) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-19, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Engine `VoucherAllocations.ApplyAtPostingAsync` runs only for journal types `Receipt` / `Payment` and reads proposals by **open-item id** from `voucher_allocations`; `AccountingEventPayload` and the source-event contracts carry **no allocations** | New event-allocation step for Auto journals (Z4, E-C6-3) |
| F2 | Nothing finds an open item by `document_ref`; `engine.open_items` has no index on it; refs are not unique (an opening item may share one) | Lookup rule and partial index (Z4, §15) |
| F3 | `VoucherAllocations.PairWithTarget` pairs every proposal with the **first** new open item; an event with two party lines (`Paid`, `EarlyDiscount`) creates two open items | Pairing split across the journal's new items in line order (Z4) |
| F4 | `OpenItemWriter.Kind`: every non-invoice-side party line of an **Auto** journal becomes `Advance` | A debit note needs `CreditNote` → optional party open-item kind on the source document (Z14, E-C6-2) |
| F5 | `AutoPostingPipeline.Failure` turns every code except period / party codes into `payload.invalid`; `ExceptionReprocessor` runs under the user's data scope and does not catch `DataScopeDeniedException` | Pass `allocation.*` codes through; reprocess maps a scope refusal to a failure (E-C6-3) |
| F6 | `allocation.exceeds_open`, `allocation.target_missing` exist (`AllocationErrors`); `ck_allocations_source` allows `Manual` / `Voucher` with `(source = 'Voucher') = (journal_id IS NOT NULL)` | Event allocations use `Voucher` + the Auto journal, no constraint change (Z4) |
| F7 | No `OpenItems` or bank-account gRPC; open items and bank accounts are REST only (`accounts.party.view`, `accounts.bank.view`); service-token gRPC pattern: `PartyMigrationGrpcService` (`ServiceIdentity.EnsureServicePermission` + `IgnoreDataScope`) | Two RPCs with a new service key (Z5, E-C6-4) |
| F8 | Catalogue has `SUPPLIER_ADVANCE_PAID` (Amount Dr / Cr, roles `PartyControl`, `BankAccount`); no `SUPPLIER_PAYMENT_MADE`, `PURCHASE_RETURN_POSTED`, no *discount received* or *variance* role; the Engine resolver sends `paymentMethod` from the document and requires active Engine bank accounts for `BankAccount` (`bank_account.unknown`) | Two new catalogue codes; fixed-account rules for discount and variance (Z3, Z14) |
| F9 | `PartyLookup` returns `terms.early_discount_percent / days` and `default_payment_mode`, but Purchasing's `SupplierFacts` maps only credit days | Adapter change only (no proto change) |
| F10 | Purchasing: `purchase_bill_sequences` has no document type; `purchase_accounting_events.bill_id` is NOT NULL; approval handlers filter `IsBillType`; accounting answers look up the bill's event; `PurchasingAudit` hard-codes `SupplierBill`; one handler class per message type (F-C4-1) | Generic sequences and event owner columns (§14.5); shared answer dispatchers (Z22) |
| F11 | Inventory has no issue / return document type (`Receipt`, `Tagging`, `Transfer`, `Adjustment`, `Melt`, `Count`); `MovementTypes` already declares `PurchaseReturn`; piece statuses have no "returned to supplier"; `IssueAsync` values average lots at the pool average and specific lots at their cost share | New type `PurchaseReturn`, piece status, no accounting event from Inventory (Z12) |
| F12 | `StockService.GetLots` filters by location / metal / category only; `StockPiece` has no source lot | Additive `lot_ids` filter and `source_lot_id` (E-C6-9) |
| F13 | `StockReceiptRecordedV1` is matched by `SourceModule = "Purchasing"` in Purchasing's bill handler | Returns use their own events `StockReturnRecordedV1` / `StockReturnRefusedV1` (Z12) |
| F14 | **Defect F-C5-3:** `PurchaseReceipts` sends the bill line's gross weight with **no stone weight**, so an untagged jewellery lot with stones gets fine = gross × purity (bill: net × purity) | Fix in C6b S0 (Z21) |
| F15 | Workflow types are configuration (`Workflow:TransactionTypes`); an unknown type is auto-rejected | Add `purchasing.payment`, `purchasing.return` (E-C6-11) |
| F16 | Phase 2B payment vouchers (Engine) already pay suppliers with allocations by open-item id (type `accounts.voucher.payment`) | Both stay; Purchasing's payment is the operational document (Z2) |

## 1. Deliverables

**C6a**
1. Engine: event allocations by document ref (`Exact` / `UpToOpen`), party open-item kind hint, reason pass-through, `OpenItems.ListForParty`,
   `BankAccountLookup.List`, `SUPPLIER_PAYMENT_MADE` payload and handler, partial index.
2. Accounting Configuration: catalogue entry `SUPPLIER_PAYMENT_MADE` v1.
3. Purchasing: supplier payments (drafts, preview, early discount, cash limit, validation, lists, exports, option endpoints, approval,
   numbering, posting, accounting answers), migration `SupplierPayments`, shared answer dispatchers.
4. App: *Purchasing → Supplier payments* (list, client modal, detail), help, routes.
5. Tests: `SupplierPayments.Tests.ps1` SP-00..SP-11, AP-12, closed-suite updates; GrpcProbe `payables`.

**C6b**
6. Inventory: `PurchaseReturn` stock document from `PurchaseReturnPostedV1`, piece status `ReturnedToSupplier`, answers, additive
   `StockService` fields, F-C5-3 fix.
7. Accounting: catalogue entry `PURCHASE_RETURN_POSTED` v1; Engine payload and handler (`CreditNote`, `UpToOpen`).
8. Purchasing: purchase returns (drafts, remaining quantities, tax shares, stock checks, approval, numbering, posting, stock and
   accounting answers, *Retry stock issue*), migration `PurchaseReturns`; bill view lists returns.
9. App: *Purchasing → Purchase returns* (list, drawer, detail), *Return…* on the bill view, help, routes.
10. Tests: `PurchaseReturns.Tests.ps1` PR-00..PR-10, AP-13, closed-suite updates.
11. Docs (each sub-checkpoint): as-built notes, overview change log, `Local_Development_Setup.md` (none expected), plan §19.

## 2. Design

### 2.1 Engine: allocations by document ref (Z4)

```
AccountingEventPayload (+ Allocations [{DocumentRef, Amount}], AllocationMode Exact | UpToOpen, PartyItemKind?)   ← stored in exceptions too
PostingRoutine.PostAsync (Auto journal, same transaction)
  1. journal + lines posted; OpenItemWriter creates the party open items (kind: hint or the existing rule)
  2. EventAllocations.ApplyAsync(journal, created, payload)
       targets = open_items WHERE org, party, ledger_account of the PartyControl lines, side opposite, status Open|PartlyAllocated,
                 document_ref = ref  ORDER BY due_date, document_date, journal_number          (ix_open_items_document_ref)
       lock targets + created items FOR UPDATE in id order (AllocationRules.LockAsync)
       pair each allocation with the created items in line order, split across them; Allocation.Apply(source Voucher, journal id)
       Exact: missing → allocation.target_missing; short → allocation.exceeds_open   (ConflictException → posting exception)
       UpToOpen: min(amount, open), nothing open → skip
  3. JournalPostedV1, ledger feed, OpenItemChangedV1 / AllocationChangedV1 (existing change feed), audit accounts.allocation.created
```
`AutoPostingPipeline.Failure` keeps `allocation.target_missing` / `allocation.exceeds_open` as reason codes; `ExceptionReprocessor` maps
`DataScopeDeniedException` to a failure instead of a retry storm. Phase 2B voucher allocations are unchanged (separate path).

### 2.2 Supplier payment: save, preview, post (C6a)

```
Preview / Save (user token)
  PartyLookup.Get(supplier) → type, branches, payable account, early discount terms
  BankAccountLookup.List(org, unit) → account kind (mode rule), name
  OpenItems.ListForParty(org, party, Cr, user's units) → outstanding per ref (save: every ref must be listed)
  PeriodService.GetPeriodForDate → year, period status
  totals: discount proposal (Z7), allocations, advance; cash-limit sum (posted + submitted cash payments of the party and day)
Post → Submitted → ApprovalRequestedV1(purchasing.payment) → answer (system actor): re-check (above, allocations ≤ current outstanding
       → 409 allocation.exceeds_open at request time / Rejected at the answer) → number PP/… FOR UPDATE → Posted, accounting Pending
       → outbox: SupplierPaymentAccountingPostedV1 (SUPPLIER_PAYMENT_MADE, components Paid / EarlyDiscount, BankAccountId, PaymentMethod,
         Allocations Exact) + purchase_accounting_events row + audit; one SaveChanges
Engine answer → accounting Posted (journal) / Failed (reason, e.g. allocation.exceeds_open)
```

### 2.3 Purchase return (C6b)

```
Save / Preview: bill FOR UPDATE (Posted, user's branch) → remaining per bill line (Σ live returns) → stock check via StockService
  (GetLots lot_ids / GetPieces with source_lot_id, InStock, bill branch) → tax shares of the bill line → totals
Post → Submitted → ApprovalRequestedV1(purchasing.return) → answer: re-check (bill lock) → number DN/… → Posted
   stock lines:  outbox PurchaseReturnPostedV1 → Inventory PurchaseReturn document (PRS/…), issue lot / pieces (ReturnedToSupplier),
                 StockReturnRecordedV1 [line → cost value] → Purchasing: stock Issued, stock_value → PurchaseReturnAccountingPostedV1
                 StockReturnRefusedV1 → stock Failed (no accounting); Retry stock issue republishes
   value only:   PurchaseReturnAccountingPostedV1 at posting
PURCHASE_RETURN_POSTED: Dr PartyControl Gross; Cr inventory (stock value, category lines); Cr Stone / Service (amount); variance Dr / Cr;
   Cr input taxes; round-off; Document.PartyItemKind = CreditNote; Allocations [{bill number, Gross}] UpToOpen
```

### 2.4 Permissions and gRPC

| Endpoint / RPC | Permission |
|---|---|
| Payments list / detail / preview, `form/open-items`, `form/bank-accounts` | `purchasing.payment.view` |
| Create / update / cancel payment draft | `purchasing.payment.create` |
| Post payment / change discount / export / Workflow levels | `purchasing.payment.post` / `.discount` / `.export` / `.approve` |
| Returns list / detail / preview, `bills/{id}/returnable` | `purchasing.return.view` |
| Create / update / cancel return; post (incl. *Retry stock issue*); export; Workflow levels | `purchasing.return.create` / `.post` / `.export` / `.approve` |
| Engine `OpenItems.ListForParty`, `BankAccountLookup.List` | service token with `accounts.payables.lookup` (user tokens refused) |
| Inventory `StockService.GetLots` / `GetPieces` | `inventory.stock.view` (service token; existing) |

Payments and returns are `IUnitScoped`; answers run under the system actor with `IgnoreDataScope`. Purchasing passes the user's branch ids
to `ListForParty` (the Engine does not see the user).

### 2.5 Frontend

`domains/purchasing`: `SupplierPaymentsPage` + `SupplierPaymentModal` laid out as the client screen (*Supplier / karigar* with balance,
*Date*, *Pay from*, *Mode*, instrument fields by mode; grid *Bill · Due · Outstanding · Early discount · Allocate* with the supplier bill
no. under our number, *Allocate all*, totals; *Paying ₹…*, advance note; *Cancel*, *Save draft*, **Post payment**), `SupplierPaymentView`.
The allocation grid reuses the 2B `allocationRules.ts` helpers (oldest-first suggestion, rounding) – moved to a shared module if both
domains need them (no copy). `PurchaseReturnsPage`, `PurchaseReturnDrawer` (bill picker, remaining per line, gross / tags / amount, tax shares,
reason, totals), `PurchaseReturnView`; *Return…* on `SupplierBillView`. Figures from the preview endpoints; help per screen; permission-driven
actions; 403 / 404 / 409 / 422 / 503 handling.

## 3. Code affected

### 3.1 Within C6
`Api/src/Services/Purchasing/*` (payments, returns, dispatchers, migrations), `App/src/domains/purchasing/*`, help content, new test suites,
GrpcProbe command `payables`.

### 3.2 Changes outside C6 scope – **each needs its own approval** (§7)

| Item | Where | Change | Sub |
|---|---|---|---|
| **E-C6-1** | Contracts | `AccountingSourceEvents.cs`: `AccountingAllocation(DocumentRef, Amount)`; optional `Allocations`, `AllocationMode`, `PartyItemKind` on the new events (`SupplierPaymentAccountingPostedV1`, `PurchaseReturnAccountingPostedV1`); `Purchasing/PurchasingEvents.cs`: `PurchaseReturnPostedV1`; `Inventory/InventoryEvents.cs`: `StockReturnRecordedV1`, `StockReturnRefusedV1`; protos `accounts/v1/open_items.proto` (`OpenItems.ListForParty`), `accounts/v1/bank_account_lookup.proto` (`BankAccountLookup.List`); `inventory/v1/stock_service.proto`: `GetLotsRequest.lot_ids`, `StockPiece.source_lot_id` (additive) | a / b |
| **E-C6-2** | Engine – open items | `OpenItemWriter.Kind` honours `PartyItemKind` (`CreditNote`, `Advance`) for Auto journals; default rule unchanged | b |
| **E-C6-3** | Engine – posting | `AccountingEventPayload` (+ allocations, mode, kind; JSON of stored exceptions stays readable – old payloads have none); `EventAllocations` after `OpenItemWriter` in `PostingRoutine`; `Failure` passes `allocation.*`; `ExceptionReprocessor` scope refusal → failure; migration `OpenItemDocumentRef` (partial index) | a |
| **E-C6-4** | Engine – gRPC | `OpenItemsGrpcService`, `BankAccountLookupGrpcService` (service token, `accounts.payables.lookup`, `IgnoreDataScope`, unit filter from the request); new key in `EnginePermissions.Catalog` | a |
| **E-C6-5** | Engine – events | Codes and `From(...)` for `SUPPLIER_PAYMENT_MADE` (C6a) and `PURCHASE_RETURN_POSTED` (C6b); handlers `SupplierPaymentAccountingPostedHandler`, `PurchaseReturnAccountingPostedHandler` | a / b |
| **E-C6-6** | Accounting Configuration (data) | `accounting-events.json`: `SUPPLIER_PAYMENT_MADE` v1 (`Paid` Dr/Cr, `EarlyDiscount` Dr/Cr; roles `PartyControl`, `BankAccount`; dimensions branch, partyCategory, paymentMethod); `PURCHASE_RETURN_POSTED` v1 (§2 table of `SupplierBills.md`; `Gross` Dr required; roles `PartyControl`; dimensions branch, partyCategory, itemCategory) | a / b |
| **E-C6-7** | Inventory – returns | Type `PurchaseReturn` (constraint migration `PurchaseReturns`), `numbering.stock-purchase-return.format` (`PRS/{FY:yy-yy}/{SEQ:4}`), piece status `ReturnedToSupplier` (gone set, constraint), `PurchaseReturnPostedHandler` → `StockPostingCore` (no accounting event), answers; `StockService` additive fields | b |
| **E-C6-8** | Inventory – F-C5-3 | `PurchaseReceipts` passes the bill line's stone weight (lot fine = net × purity); existing lots unchanged (development data only) | b (S0) |
| **E-C6-9** | Identity (configuration) | Client `nexora-purchasing` gains `accounts.payables.lookup` (C6a) and `inventory.stock.view` (C6b) | a / b |
| **E-C6-10** | User Administration | Menu items `purchasing.payments` (*Supplier payments*, `WalletOutlined`, 20) and `purchasing.returns` (*Purchase returns*, `RollbackOutlined`, 30) under *Purchasing*; owner pairs; no role carry-over, no seed roles | a / b |
| **E-C6-11** | Workflow (configuration) | `Workflow:TransactionTypes`: `"purchasing.payment": "Supplier payment"`, `"purchasing.return": "Purchase return"` | a / b |
| **E-C6-12** | App (outside `domains/purchasing`) | Both `routes.json`, route config, menu icons, help registry; shared allocation helpers if moved | a / b |
| **E-C6-13** | Closed suites | `AutoPosting.Tests.ps1` **AP-12** (C6a) / **AP-13** (C6b); suites that count menu items, permission keys, catalogue events (`EventMapping` EM-01 → 8 then 9 definitions), stock types; `PurchaseBills` (returns on the bill view; F-C5-3) | a / b |
| **E-C6-14** | Wiring | Runner: suites `SupplierPayments`, `PurchaseReturns`, outage cases; GrpcProbe `payables`; `Phase4_Overview.md` C6 row (C6a / C6b) | a / b |

**No user action expected** (no new database, port or secret). Identity picks up the client permission change at restart (the runner restarts it).

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C6a-*`; baseline build 0 / 0; complete-suite baseline taken from G3-C5 | – |
| S1 | Contracts (E-C6-1, C6a part), Engine allocations by ref + reason pass-through + index (E-C6-3), gRPC (E-C6-4), payment event (E-C6-5/6); AP-12; `AutoPosting`, `EventMapping`, 2B `Allocations` / `Vouchers` / `Parties` suites green | – |
| S2 | Purchasing payments: migration `SupplierPayments` (sequence rename, owner columns), domain, drafts, preview, discount, cash limit, option endpoints, dispatchers (Z22); `PurchaseBills` green | – |
| S3 | Payment posting, approval (E-C6-11), numbering, accounting answers; Identity client (E-C6-9) | – |
| S4 | Menu (E-C6-10), App payments screen (E-C6-12) | – |
| S5 | `SupplierPayments.Tests.ps1`, GrpcProbe `payables`, closed suites (E-C6-13/14); builds, frontend checks, complete suite with outage tests, docs | **G3-C6a** |
| S6 | Snapshot `YOA-pre-P4-C6b-*`; F-C5-3 (E-C6-8); Inventory return document, piece status, answers, `StockService` fields (E-C6-7); `Stock` green | – |
| S7 | Engine kind hint (E-C6-2), return event (E-C6-5/6); AP-13 | – |
| S8 | Purchasing returns: migration `PurchaseReturns`, domain, remaining quantities, tax shares, stock checks, posting, answers, retry; bill view | – |
| S9 | App returns screens; `PurchaseReturns.Tests.ps1`, closed suites; builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C6b** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `SupplierPayments.Tests.ps1` | SP-00..SP-11 (`SupplierPayments.md` §1.8; SP-10 Engine stopped, SP-11 Purchasing stopped) |
| `PurchaseReturns.Tests.ps1` | PR-00..PR-10 (`SupplierBills.md` §2.6; PR-10 Inventory stopped) |
| `AutoPosting.Tests.ps1` | **AP-12:** `SUPPLIER_PAYMENT_MADE` – Exact allocation across `Paid` + `EarlyDiscount` party lines, `target_missing` and `exceeds_open` recorded as posting exceptions with their reason, reprocess after fixing; **AP-13:** `PURCHASE_RETURN_POSTED` – `CreditNote` item, `UpToOpen` partial and no-target cases |
| 2B suites | `Allocations`, `Vouchers`, `Parties`, `Posting` unchanged and green (voucher allocations by id untouched) |
| complete suite | every suite with `-IncludeOutageTests` at G3-C6a and G3-C6b |

GrpcProbe `payables`: `OpenItems.ListForParty` / `BankAccountLookup.List` with the Purchasing service token (allowed), a user token
(`Unauthenticated`, as AB-5 of C5) and a service token without the key (`PermissionDenied`).

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`; the suites
above; complete suite with outage tests (all green or each failure explained) at each G3. No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| Z1 | Checkpoint size | **Two sub-checkpoints in one plan: C6a payments (with the Engine allocation work), C6b returns**, each with its own G3; one G1 for both | One checkpoint C6 (as C5) – larger review, a late failure holds both |
| Z2 | Payments vs 2B payment vouchers | **Purchasing owns the operational supplier payment (`SUPPLIER_PAYMENT_MADE`); Engine payment vouchers stay for accountants** (other payees, corrections) | Remove supplier payments from the Engine voucher screen |
| Z3 | Payment event | **New code `SUPPLIER_PAYMENT_MADE` v1: `Paid` (Dr PartyControl / Cr BankAccount), `EarlyDiscount` (Dr PartyControl / Cr fixed *Discount received*); one event for allocated and advance money**; `SUPPLIER_ADVANCE_PAID` stays for 2B | Two events (payment + advance) |
| Z4 | Allocation by ref in the Engine | **Generic step after the open items are written, same transaction; targets by party + control account + opposite side + open status + `document_ref`, oldest due first; split across the journal's new items; modes `Exact` (payments – failure is a posting exception with the allocation reason) and `UpToOpen` (debit notes); source `Voucher` with the Auto journal** | New allocation source `Event` (constraint migration and Reporting check) |
| Z5 | Engine reads for the screen | **`OpenItems.ListForParty` and `BankAccountLookup.List`, service token with new key `accounts.payables.lookup`; Purchasing checks the user and passes the user's branches** | Forward the user token and check `accounts.party.view` / `accounts.bank.view` (purchase officers would need accounting keys) |
| Z6 | Stale allocation | **Purchasing re-checks at the request (409, nothing numbered) and at the approval answer (Rejected); a change after that is a posting exception (*Accounting failed*, reprocess)** | Engine allocates what is still open and leaves the rest as advance (no exception, silent) |
| Z7 | Early discount | **Proposed per line when paid within the party's discount days and settled in full: round(outstanding × % / 100, 2); editable with `purchasing.payment.discount`; never above the outstanding; no GST adjustment (accountant to confirm)** | Discount on partial payments too (pro rata) |
| Z8 | Cash limit | **`purchasing.payment.cash-limit` per party per payment date (posted + submitted cash payments), default 10 000.00 (to be confirmed by the client), 0 = none; refused 422 and audited** (P4-Q18/Q19) | Per payment only; warn instead of refuse |
| Z9 | Modes and accounts | **`BankTransfer`, `Cheque`, `Cash`, `Upi`; `Cash` ⇔ cash account; cheque needs no. + date (`purchasing.payment.max-cheque-days` 90); mode = mapping dimension `paymentMethod`** | Mode free text |
| Z10 | Numbers | **`PP/{FY:yy-yy}/{SEQ:4}` (payments), `DN/{FY:yy-yy}/{SEQ:4}` (debit notes), Inventory `PRS/{FY:yy-yy}/{SEQ:4}`; one `document_sequences` table with a document type (rename of the bill table, values kept)** | Separate sequence tables per document |
| Z11 | Return scope | **One posted bill per return; lines refer to bill lines; gross weight and amount limited by what is left; amount proportional by default, editable down; Stone / Service lines value-only** | Returns across several bills; returns without a bill |
| Z12 | Return stock | **Inventory `PurchaseReturn` document from `PurchaseReturnPostedV1` (idempotent, source = return), lot issue or tagged pieces from the bill's lot → `ReturnedToSupplier`; no accounting from Inventory; answers with the stock value; a refusal (race) leaves stock `Failed`, no accounting, *Retry stock issue*** | Reuse an Adjustment Out (writes pieces off, posts `STOCK_ADJUSTMENT_POSTED`, needs a reason) |
| Z13 | Debit-note tax | **Shares of the bill line's own tax components (the bill's rates), remainder to the last return; no `TaxService` call** | Re-resolve tax at the return date |
| Z14 | Debit-note accounting | **`PURCHASE_RETURN_POSTED` v1 published after the stock answer: inventory credited at Inventory's stock value, difference to the bill price on *Purchase price variance*, input tax reversed, party Dr as `CreditNote`, `UpToOpen` allocation to the bill** | Credit inventory at the bill price (inventory GL drifts from Inventory's valuation for metal) |
| Z15 | Supplier balance and projection | **No party projection (Y16 continues): balance from `OpenItems.ListForParty` totals** | Consume `PartySnapshotV1` and keep balances in Purchasing |
| Z16 | Fine gold weight toggle | **Not shown in C6; added in C7** | Shown disabled |
| Z17 | Available credit | **Advances / credit notes shown as information on the payment; applying them to bills stays the Engine's manual allocation** | Net them on the payment screen (allocation between two Engine items driven from Purchasing) |
| Z18 | Payment / return lifecycle | **As bills: *Post* = save + submit; Workflow types `purchasing.payment`, `purchasing.return`, `ApprovalRequiredWithoutRule = false`; failed re-check at the answer → Rejected** | Post without Workflow |
| Z19 | Permission keys | **`purchasing.payment.view|create|post|discount|export|approve`, `purchasing.return.view|create|post|export|approve`** | Plan lists `purchasing.return.*` loosely |
| Z20 | Correcting a posted payment | **Not in C6: reverse the allocations and the journal in the Engine (existing functions); Purchasing shows the payment unchanged** | Purchasing *Cancel payment* publishing a reversal event (new Engine reversal path) |
| Z21 | F-C5-3 | **Fix in C6b S0: receipt sends the stone weight; lots already created stay (development data)** | Fix at once as a C5 follow-up before C6a |
| Z22 | Answer handlers | **One dispatcher per message type in Purchasing (approval completed / rejected, accounting completed / failed) routing to bills, payments or returns by approval type / accounting-event owner** (F-C4-1, one handler per message) | One handler per document type and message (several handlers per message) |
| Z23 | Attachments | **None on payments and returns in C6** | `purchasing.payment` / `purchasing.return` owner types now |
| Z24 | Deployment wiring | **Local Development only** (as Y23) | Docker and production gateway now |

## 8. Risks

| Risk | Mitigation |
|---|---|
| The Engine allocation change disturbs Phase 2B voucher allocations | Separate step; voucher path untouched; 2B suites in S1 |
| A document ref matches an unexpected item (opening item with the same text) | Same party, control account and side required; oldest due first; AP-12 covers a shared ref |
| Payment posted while a bill is settled elsewhere | Re-check at request and answer; posting exception with reprocess; *Accounting failed* on the payment |
| Metal return value differs from the bill price | Variance component (Z14); mapping to be confirmed by the accountant (P4-Q8) |
| Stock gone between re-check and Inventory | `StockReturnRefusedV1`, no accounting, retry; C11 reconciliation |
| Missing mappings for the new events at a client company | Posting exception (reprocessable); seed mapping set in C11 |
| Cash limit default not confirmed | Setting, default flagged *to be confirmed by the client* (P4-Q18) |
| Large checkpoint | Z1 split with two G3 gates |

## 9. Close-out

Stop for **G3-C6a** after S5 and for **G3-C6b** after S9 with results, deviations and remaining risks. C7 is not started without the
user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
