This file defines **Supplier Payments** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C6 (Sprint 19), sub-checkpoint **C6a** (Z1) |
| Service | **Purchasing** (supplier payments); changes in the Accounting Engine (allocation by document ref in event postings, `OpenItems` / `BankAccountLookup` gRPC), Accounting Configuration (catalogue), Identity, Workflow, User Administration; App *Purchasing → Supplier payments* |
| Depends on | `SupplierBills.md` (posted bills = payable open items with our bill number as document ref), `PartyMaster.md` (terms: credit days, early discount % / days, default payment mode), `ReceivablesPayables.md` (open items, allocations, advances – P2B-Q5), `CashAndBank.md` (bank / cash accounts), `AccountingEventMapping.md`, `ApprovalWorkflow.md`, `Phase4_Overview.md` §4 |
| Client screen | `docs/Customer/SuppliersPayment.png` – *Supplier payment* (*Settle in money, or in pure fine gold weight for job-work dues*) |
| Decisions | P4-Q18 / P4-Q19 (cash limit as a setting, over-limit refused and audited), P4-Q23 (`PP/{FY}/{seq}`); C6 decisions Z1–Z24 in `Phase4_C6_Task_Plan.md` §7 |
| Status | Written 2026-12-19, **approved 2026-12-19 (G1-C6)**. Physical design: `Phase4_Database_Design.md` §14–§15 |
| Not in this file | Settlement in **fine gold weight** (C7 with the karigar metal account – the toggle is not shown in C6, Z16); purchase returns / debit notes (`SupplierBills.md` §2, C6b); cancelling or reversing a posted payment (Z20); TDS (plan §1.3); cheque printing |

---

## 1. Supplier Payments

### 1.1 Supplier payment (header)

#### Key Entities
- **Supplier payment:** company, branch, supplier / karigar (party), **payment date**, **pay from** (an Accounting Engine bank or cash
  account), **mode** (`BankTransfer`, `Cheque`, `Cash`, `Upi`), instrument no. / date (cheque, transfer reference), note, our
  **number** (assigned at posting) and draft reference, status, approval fields, accounting status and journal, totals
  (*Paying* = money that leaves the bank, discount total, allocated total, advance).
- **Allocation line:** a supplier open item chosen on the screen (identified by its **document ref** – our bill number such as
  `PB/26-27/0076` – and shown with the supplier's bill no., due date and outstanding), **early discount** and **allocate** amount.

#### Business Rules
- The party must be an active supplier, karigar or `Both` party of the company, usable in the payment's branch (as bills).
- *Pay from* lists the company's **active** Engine bank accounts usable in the branch (`BankAccountLookup`, Z5); mode `Cash` requires a
  `Cash` account, every other mode a `Bank` account → 400 `payment.mode_account_mismatch`. `Cheque` requires instrument no. and
  date; instrument date not more than the setting `purchasing.payment.max-cheque-days` (90) away from the payment date.
- Payment date inside an **Open** period of the financial year (`PeriodService`), else 422 `period.not_open` / `period.not_found`.
- *Paying* > 0, or *Paying* = 0 with discount only when every allocated line is settled by discount (Z7); amounts 2 decimals.
- **Cash limit (P4-Q18 / P4-Q19):** when mode is `Cash`, the sum of this payment and the party's other posted or submitted cash
  payments on the same payment date must not exceed `purchasing.payment.cash-limit` (company setting, default **10 000.00 –
  to be confirmed by the client**; 0 = no limit) → 422 `payment.cash_limit_exceeded`, audited `purchasing.payment.cash-limit-refused`.
- The supplier's **balance** in the drop-down (*Ratnam Gems & Pearls · ₹8,28,267*) is Σ open payable items − Σ open advances /
  credit notes from the Engine (Z15); it is not stored in Purchasing.

### 1.2 Allocation grid

#### Workflow / Process
1. Choosing the supplier (and branch) loads the supplier's **open credit items** on the payable control account(s) through
   `OpenItems.ListForParty` (Engine gRPC, Z5): document ref, supplier bill no. (from Purchasing when the ref is one of its bills),
   document date, due date, original and **outstanding** amount, kind (`Invoice`, `Opening`). Items outside the user's branches are
   not shown. Advances and credit notes (debit side) are listed below the grid as *Available credit* for information (applying them
   to bills stays the Engine's manual allocation, `ReceivablesPayables.md` §1.4).
2. **Early discount** is proposed per line when the payment date ≤ document date + party `early_discount_days` and the
   line is settled in full: discount = round(outstanding × `early_discount_percent` / 100, 2) (Z7). Changing it needs
   `purchasing.payment.discount`; it can never exceed the outstanding.
3. **Allocate** per line: 0 ≤ allocate + discount ≤ outstanding. *Allocate all* fills lines oldest due first (then document date,
   then journal number) until *Paying* is used up; with *Paying* empty it settles every line and *Paying* becomes the sum.
4. Footer: outstanding total, allocated total (Σ allocate + discount), *Paying* = Σ allocate + **advance** (the part of *Paying* that
   is not allocated – P2B-Q5). An advance is allowed and shown as *Advance ₹…*.
5. All figures come from `POST …/payments/preview` (server-side), debounced, as bills.

#### Business Rules
- At most `Allocations:MaxPerRequest` (200) lines; one line per document ref; refs must be open credit items of the same supplier
  and company **when the payment is saved** (400 `payment.allocation_unknown`) and **when it is posted** (409
  `allocation.exceeds_open` with the ref, the payment is not posted – re-check, Z6).
- The Engine re-checks at posting time inside its own transaction (§1.5); a change between Purchasing's re-check and the Engine posting
  becomes a **posting exception** (reprocessable), shown on the payment as *Accounting failed – allocation.exceeds_open* with a link
  to the Engine's posting exception.

### 1.3 Lifecycle, approval, numbering

```
Draft ──(Post payment)──▶ Submitted ──Workflow (type purchasing.payment; no rule → approved)──▶ Posted
  │                           └──── rejected / re-check failed at the approval answer ─────────▶ Rejected
  └─(Cancel)─▶ Cancelled
```
- *Post payment* on the screen = save + submit (as *Post bill*, Y13). *Save draft* keeps a draft.
- Approval through Workflow, type `purchasing.payment`, `ApprovalRequiredWithoutRule = false` (a rule, e.g. amount > limit, makes
  it wait for an approver; `RequireIndependentApprover` as configured). Re-check at the approval answer; a failure → `Rejected`
  with the reason `code: message` (as bills, AB-7).
- Number at posting: `numbering.supplier-payment.format` = `PP/{FY:yy-yy}/{SEQ:4}`, gapless per company (or branch when the
  format has `{BRANCH}`) + financial year (shared `DocumentNumber`).
- Posted payments are immutable (guard trigger); a wrong payment is corrected in the Engine (allocation reversal + reversal of the
  journal) – no Purchasing function in C6 (Z20).

### 1.4 Accounting event `SUPPLIER_PAYMENT_MADE` v1 (Z3)

| Component | Side | Account (mapping) | Amount |
|---|---|---|---|
| `Paid` | Dr | role `PartyControl` (supplier payable) | *Paying* |
| `Paid` | Cr | role `BankAccount` (the *pay from* account) | *Paying* |
| `EarlyDiscount` | Dr | role `PartyControl` | Σ discount |
| `EarlyDiscount` | Cr | fixed account rule (*Discount received*) | Σ discount |

- Dimensions: `branch`, `partyCategory`, `paymentMethod` (= mode). Zero components are omitted.
- Document: source `Purchasing` / `SupplierPayment` / payment id / `PP/…`, payment date, party, bank account id, payment method;
  narration *Supplier payment PP/… – {supplier} – {mode} {instrument no.}*.
- **Allocations by document ref:** `[{ DocumentRef: "PB/26-27/0076", Amount: allocate + discount }]`, mode `Exact` (§1.5).
- GST on the early discount is **not** adjusted (a post-supply discount without a GST credit note – to be confirmed by the client's
  accountant; a GST credit-note path would come with purchase returns' tax rules).

### 1.5 Engine: allocation by document ref inside the posting (Z4)

#### Workflow / Process
1. The event payload carries `Allocations [{DocumentRef, Amount}]` and an allocation mode (`Exact` – supplier payments; `UpToOpen` –
   debit notes, `SupplierBills.md` §2). The stored posting-exception payload keeps them (reprocess posts the same).
2. After the journal and its open items are written (same transaction), the Engine finds each target: open items of the
   company, the event's party, the party control account of the journal's `PartyControl` lines, on the **opposite side**, status
   `Open` / `PartlyAllocated`, `document_ref` = the ref (case-sensitive, trimmed). Several matches (e.g. an opening item and a bill
   with the same ref) are used oldest due first.
3. Targets and the journal's own new party open items are locked `FOR UPDATE` in id order (existing `AllocationRules`); each
   allocation is paired with the journal's new open items **in line order, split across them** (the `Paid` and `EarlyDiscount`
   party lines are two open items).
4. `Exact`: no target → `allocation.target_missing`; target outstanding < amount → `allocation.exceeds_open`; both are posting
   exceptions with that reason (not `payload.invalid`), reprocessable. `UpToOpen`: allocates min(amount, outstanding); no target or
   nothing open → no allocation, no error.
5. Allocations use source `Voucher` with the Auto journal as `journal_id` (meaning "applied when journal X posted"; no constraint
   change), audited `accounts.allocation.created`, published through the existing `AllocationChangedV1` feed (Reporting unchanged).
6. The unallocated rest of the payment's party lines stays open as the **advance** (`Advance` kind – existing rule for Auto journals).

### 1.6 Engine gRPC for the screen (Z5)

| RPC | Caller / permission | Returns |
|---|---|---|
| `OpenItems.ListForParty(org, party, side, unit_ids[], as_of)` | service token with `accounts.payables.lookup` (client `nexora-purchasing`); Purchasing checks `purchasing.payment.view` and passes the user's branch ids | open items (id, document ref, journal no., document / due date, kind, side, original, open), totals per side |
| `BankAccountLookup.List(org, unit_id)` | service token with `accounts.payables.lookup` | active bank / cash accounts usable in the branch: id, name, kind, masked number, ledger account |

### 1.7 API, permissions, settings, screens

| Endpoint | Permission |
|---|---|
| `GET /api/v1/purchasing/payments` (list, filters: status, accounting status, supplier, branch, dates, mode), `GET …/{id}`, `GET …/export` | `purchasing.payment.view` / `.export` |
| `POST …/payments/preview`, `GET /api/v1/purchasing/form/open-items?partyId&unitId&date`, `GET …/form/bank-accounts?unitId` | `purchasing.payment.view` |
| `POST …/payments`, `PUT …/{id}`, `POST …/{id}/cancel` | `purchasing.payment.create` |
| `POST …/{id}/post` | `purchasing.payment.post` |
| early discount different from the proposal | `purchasing.payment.discount` |
| Workflow levels of type `purchasing.payment` | `purchasing.payment.approve` |

- Settings: `numbering.supplier-payment.format` (`PP/{FY:yy-yy}/{SEQ:4}`), `purchasing.payment.cash-limit` (10 000.00, 0 = none),
  `purchasing.payment.max-cheque-days` (90).
- Audit: `purchasing.payment.created|updated|cancelled|submitted|posted|rejected|discount-overridden|cash-limit-refused`.
- Screen *Purchasing → Supplier payments*: list (shared `DataTable`, status / accounting tags, export) and the client modal
  *Supplier payment*: *Supplier / karigar* (with balance), *Date*, *Pay from*, *Mode*, instrument fields (by mode), grid *Bill ·
  Due · Outstanding · Early discount · Allocate* (bill = our number with the supplier bill no. below), *Allocate all*, totals,
  *Paying ₹…* (editable; advance shown when larger than the allocations), *Cancel*, *Save draft*, **Post payment**. Detail view with
  allocations, journal link, approval and accounting status. The *Money | Fine gold weight* toggle comes with C7 (Z16).

### 1.8 Acceptance criteria (`SupplierPayments.Tests.ps1`)

| # | Criterion |
|---|---|
| SP-00 | Schema: tables, checks, indexes, guard triggers, grants; `purchasing.payment.*` keys; settings; menu item; Engine `ix_open_items_document_ref` |
| SP-01 | Draft create / update / cancel; validation codes with field names (mode / account, cheque fields, allocation unknown, allocate + discount > outstanding); stale row version 409 |
| SP-02 | Open items and bank accounts through Purchasing (`form/open-items`, `form/bank-accounts`): only the supplier's open credit items of the user's branches; inactive bank accounts hidden; supplier balance |
| SP-03 | Early discount: proposed within the discount days for a full settlement, none after the days; changing it 403 without `purchasing.payment.discount`, audited with it |
| SP-04 | Posting settles two bills (one in full with early discount, one partly) and leaves an advance: one Auto journal (Dr payable, Cr bank, Cr discount received), allocations `Voucher` with the Auto journal, bill open items `Settled` / `PartlyAllocated`, advance open item open; number `PP/yy-yy/0001` gapless |
| SP-05 | Payment with no allocation = advance only; payment of an opening item by its ref |
| SP-06 | Over-allocation: outstanding reduced (manual allocation in the Engine) after the draft → posting refused 409 `allocation.exceeds_open`, nothing numbered; a change after the re-check (event delayed) → posting exception `allocation.exceeds_open`, payment *Failed*, reprocess after the cause is fixed posts it |
| SP-07 | Cash limit: cash over the limit for the day 422 `payment.cash_limit_exceeded` (audited); under the limit posts; limit 0 = none |
| SP-08 | Approval: amount rule → Submitted, approver posts it; rejection → Rejected, nothing posted; re-check failure at the answer → Rejected with the reason |
| SP-09 | Permissions and scope: viewer cannot create (403); outsider 403; another branch's payment 404; `OpenItems` / `BankAccountLookup` refuse a user token and a service token without `accounts.payables.lookup` |
| SP-10 (outage) | Accounting Engine stopped: the screen's open-item list answers 503; a payment posted before the stop is posted after the restart |
| SP-11 (outage) | Purchasing stopped: payment endpoints 502 / 503; the Engine's answer waits in the queue |

Closed suites: **AP-12** (`AutoPosting.Tests.ps1`: `SUPPLIER_PAYMENT_MADE` with allocations by ref – Exact success, `target_missing`,
`exceeds_open` as posting exceptions with their reason), Phase 2B `Allocations` / `Vouchers` suites unchanged.

## As-built (C6a, 2026-12-19)

Implemented as planned in `docs/implementation/Phase4_C6_Task_Plan.md` (steps S0–S5, E-C6-1..13 C6a parts approved at G1-C6). Points where
the build differs from or adds to the plan:

| # | As built | Reason |
|---|---|---|
| AB-1 | REST under `/api/v1/purchasing/payments` (list, `export`, get, create, update, `{id}/cancel`, `{id}/post`, `preview`) and `/api/v1/purchasing/form` (`open-items`, `bank-accounts`, plus **`payment-options`** – branches, modes, today, cash limit, cheque days, discount permission – and **`payment-suppliers`**); all under `purchasing.payment.view`; the existing gateway catch-all `/api/v1/purchasing/{everything}` serves them | The modal needs the settings and the supplier search without the bill permissions |
| AB-2 | `OpenItems` and `BankAccountLookup` are two services in one proto file (`accounts/v1/open_items.proto`), implemented in `PayablesLookupGrpcService.cs` (`OpenItemsGrpcService`, `BankAccountLookupGrpcService`); sides are `Dr` / `Cr`, account kinds `Bank` / `Cash` | One payables contract for Purchasing; E-C6-4 unchanged otherwise (service token with `accounts.payables.lookup`, user tokens refused) |
| AB-3 | `SupplierPaymentAccountingPostedV1` carries `Allocations` only; the allocation mode is not a contract field – the Engine sets it per event type (`Exact` for `SUPPLIER_PAYMENT_MADE`; `UpToOpen` stays for the C6b return event) | The source module cannot choose a weaker mode; one place decides |
| AB-4 | Accounting answers (`AccountingPostingCompletedV1` / `FailedV1`) are dispatched by the owner of the `purchase_accounting_events` row (`bill_id` or `payment_id`, check `num_nonnulls = 1`) to one interface `IAccountingAnswered`; Workflow answers stay in the bill handlers and dispatch by type (`purchasing.bill` / `purchasing.payment`) | Wolverine runs one handler per message type in a service |
| AB-5 | `purchase_bill_sequences` is renamed `document_sequences` with `document_type` (`PurchaseBill`, `SupplierPayment`; existing rows `PurchaseBill`); one `IDocumentSequences` serves bills and payments | Database design §14 (planned); bill numbering unchanged (PB-06) |
| AB-6 | The Engine settles each ref from the event's party lines in line order (`Paid`, then `EarlyDiscount`); what is left open on those lines is the advance and may sit on both open items (the payment screen shows both as available credit) | Totals are exact: open debit = paid − allocated money (SP-04) |
| AB-7 | The cash limit is checked at save, at posting and when the approval completes; a refusal is audited (`purchasing.payment.cash-limit-refused`) in its own transaction before the 422 | The refusal stays on record although nothing is saved |
| AB-8 | SP-06 holds the payment event in the Engine with a temporarily inactive `Paid` credit mapping (posting exception), reduces the outstanding with a manual allocation, then reprocesses (`allocation.exceeds_open`) and reprocesses again after reversing it | A deterministic "delayed event" without stopping a service |
| AB-9 | App: the allocation helper `suggestOldestFirst` takes any item with id, dates, journal number and open amount (`OldestFirstItem`); `SupplierSelect` takes an optional search source | Shared by the voucher screen and the payment modal |
| AB-10 | Sample harness (Development) publishes `SupplierPaymentAccountingPostedV1` | AP-12 |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, mappings, tax rates, number formats, approval thresholds or limits in business logic; they are mappings, tax codes, Workflow rules and settings
- Purchasing never writes GL: it publishes accounting events; the Accounting Engine posts them and applies the allocations
- Bank account numbers are masked (last 4); GSTINs are sensitive: masked in lists, exports and the audit, never logged
