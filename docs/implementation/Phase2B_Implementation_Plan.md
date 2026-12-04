# Phase 2B – Vouchers, Cash/Bank, AR/AP, Accounting Events: Implementation Plan

| Item | Value |
|---|---|
| Phase | 2B – Vouchers, cash and bank, party sub-ledger (AR/AP), opening balances, accounting event definitions and mappings, automatic posting pipeline, period and year-end close (`NEXORA_Implementation_Plan.md` §9, Sprints 10–12, ~6 weeks) |
| Status | **Decisions accepted 2026-11-25** (all proposed defaults P2B-Q1..Q16 accepted by the user) · sprint files and database design written 2026-11-25 (`docs/sprints/Phase2B_Overview.md` and the files it lists), **awaiting review**; new question P2B-Q17 (service identity for message consumers) raised there |
| Sources | `docs/requirements/BaseWorkflow.md` §2.2, §5.7, §6.1–6.3, §7, §8, §10.4–10.6 · `NEXORA_Implementation_Plan.md` §5 (services), §7.2, §7.4, §7.5, §8, §9 (WP 2.8–2.14), §14 · `docs/sprints/Phase2A_Overview.md` (conventions carried over) · `docs/implementation/Phase2A_Accounting_Services.md` (what exists) · `CLAUDE.md` |
| Decisions applied (final) | **D3** years/periods in Accounting Configuration · **D4** the Engine validates accounts, periods and now mappings by gRPC only (no local replica) · **D10** `numeric(19,4)` amounts, one base currency per organisation · **D11** gapless numbering per organisation + voucher type + financial year, assigned at posting · **D12** no automated unit tests; runtime suites only · Phase 2A conventions (P2A-Q1..Q15) unchanged |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Goal and scope

Turn the Phase 2A accounting core into a working day-to-day ledger: typed vouchers for receipts, payments and
transfers; bank and cash accounts with reconciliation; customers and suppliers with open items, advances and
allocation; a balanced opening-balance cut-over; a configurable accounting-event catalogue with ledger mappings that
lets future operational modules post **without ever writing GL themselves**; a reliable automatic posting pipeline
with an exceptions queue; and the year-end close into Retained Earnings.

### 1.1 In scope (work packages from the master plan)

| WP | Work package | Service |
|---|---|---|
| 2.8 | Vouchers: Receipt, Payment, Contra and Journal vouchers as typed journals with their own numbering and print layout | Engine (+ Workflow transaction types) |
| 2.9 | Cash and bank: bank / cash accounts as control ledgers with bank details, bank reconciliation (manual statement lines; file import later) | Engine (+ Accounting Configuration flags) |
| 2.10 | Party sub-ledger (AR/AP): lightweight customers / suppliers, open items, advances, allocation of receipts and payments to invoices, party ledger | Engine |
| 2.11 | Opening balances: one opening journal per organisation (cut-over), incl. party open items and bank balances; difference to a flagged Opening Balance Difference account | Engine |
| 2.12 | Accounting event definitions and mappings: event catalogue, mapping rules with dimension priority, "simulate posting" tool, `MappingResolver` gRPC | Accounting Configuration |
| 2.13 | Automatic posting pipeline: event consumer, idempotency, posting exceptions queue + UI, reprocess, `AccountingPostingCompletedV1` / `FailedV1`, reconciliation job; tested with a **test-harness publisher** | Engine (+ harness) |
| 2.14 | Period and year-end close: close checklist, closing journal to Retained Earnings, opening balances of the next year | Accounting Configuration + Engine |

### 1.2 Not in scope (later phases)

| Item | Phase |
|---|---|
| Customer / Supplier master services (the 2B parties migrate to them through events), Sales / Purchasing / Inventory documents and their real events | 4 |
| Financial statements, AR/AP ageing and party statements as reports, registers, Reporting projections | 3 |
| Bank statement file import (CSV / MT940 / camt.053), payment gateway | later / 5 |
| Attachments on vouchers (Document Service), approval e-mails (Notification Service) | 3 |
| Tax engine (GST / VAT codes and returns); the mapping dimension `tax code` is reserved only | later |
| Multi-currency activation (foreign-currency parties and banks, revaluation) | 5 |
| Docker / Compose / CI entries for the services (deferred with the rest of the Docker work) | – |

---

## 2. Entry conditions (Phase 2A status)

Phase 2A passes all ten exit criteria as automated runtime tests (complete suite with outage tests **237/237**,
2026-11-23); the next_step.md round (2026-11-24, C1–C3) closed at **247/249** (only the accepted AZ-07 / AZ-14
precondition stops). Still open: the Phase 1 browser run (`docs/phase1_chk.md`), Docker work
(deferred), the chart cache for the trial balance. **Proposal (P2B-Q16):** write and approve the Phase 2B sprint files
now; start code after the user's go-ahead (as for Phase 2A).

---

## 3. Services, databases, ports

**No new service.** Phase 2B extends the three Phase 2A services, as the master plan assigns (§5): event definitions
and mappings belong to **Accounting Configuration**; vouchers, parties, open items, bank reconciliation, opening
balances, the posting pipeline and the closing journal belong to the **Accounting Engine**; voucher approvals reuse the
**Workflow** service with new transaction types. The only new runnable piece is a **development-only test-harness
publisher** (P2B-Q13).

| Service | New gateway routes |
|---|---|
| Accounting Configuration (7151 / 7152) | `/api/v1/accounts/events/*` (catalogue, mappings, simulate), `/api/v1/accounts/years/{id}/close*` |
| Accounting Engine (7161 / 7162) | `/api/v1/accounts/vouchers/*`, `/api/v1/accounts/parties/*`, `/api/v1/accounts/open-items/*`, `/api/v1/accounts/allocations/*`, `/api/v1/accounts/bank-accounts/*`, `/api/v1/accounts/bank-reconciliations/*`, `/api/v1/accounts/opening-balances/*`, `/api/v1/accounts/posting-exceptions/*`, `/api/v1/accounts/posting-reconciliation` |
| Workflow (7171 / 7172) | none (new transaction types only) |
| Test harness (Sample service, Development only) | `/api/v1/dev/accounting-events` (not routed through the production gateway profile) |

### 3.1 Service interactions (new arrows in bold)

```
 Test harness / later Sales, Purchasing ── **CustomerAdvanceReceivedV1, SalesInvoicePostedV1, …** ──▶ Accounting Engine
 Accounting Engine ── **MappingResolver.Resolve** (gRPC, one batched call per event) ──▶ Accounting Configuration
 Accounting Engine ── **AccountingPostingCompletedV1 / FailedV1** ──▶ source modules (harness in 2B)
 Accounting Configuration ── **YearCloseRequestedV1** (command) ──▶ Accounting Engine ── **YearClosingPostedV1** ──▶ Accounting Configuration
 Accounting Configuration ── PostingStatus.GetPendingForPeriod (**+ open exceptions, unprocessed events**) ──▶ Engine
 Engine ── ApprovalRequestedV1 (**transaction types accounts.voucher.***) ──▶ Workflow (unchanged otherwise)
```

---

## 4. Accounting Configuration Service

### 4.1 Entities and tables (outline – details in the sprint files)

| Table | Key columns | Rules |
|---|---|---|
| `ledger_accounts` (changed) | + `party_type` (Customer / Supplier / none) for Receivable / Payable control accounts; + `is_opening_difference`, `is_retained_earnings` flags | One Opening Balance Difference account and one Retained Earnings account per company (unique partial indexes); Bank / Cash control kinds already exist |
| `accounting_event_definitions` | code (e.g. `CUSTOMER_ADVANCE_RECEIVED`), name, source module, version, payload schema (JSON), amount components (e.g. `Amount`, `NetAmount`, `TaxAmount`, `Discount`), dimensions offered, posting policy (AutoPost / Draft), active | **Central catalogue**, seeded from JSON files (`Events:DefinitionFiles`, same pattern as COA templates); not edited per company |
| `accounting_event_mappings` | id, organization_id, event_code, amount_component, side (Dr / Cr), ledger account (fixed) **or** account role (`PartyControl`, `BankAccount`, `CashAccount`), dimension conditions (branch, party category, payment method, item category, warehouse, tax code – each nullable), priority (computed specificity), active, row version | Per company; most specific match wins (P2B-Q8); ties = configuration error refused at save; every event component must resolve on both sides |
| `financial_years` (changed) | status Open → **Closing** → **Closed**; + closing_journal_id, closed_by/at | Year status machine (§4.2) |

### 4.2 Business rules

- **Mapping resolution** (BaseWorkflow §6.2): for (organisation, event, component, dimensions) pick the active rule with
  the highest specificity (count of matching non-null dimensions; branch beats company-wide). Account roles resolve
  from the event payload (the party's control account, the chosen bank account's ledger). The result must give
  balanced lines for the event; otherwise `mapping.unbalanced`.
- **Simulate posting**: `POST /events/simulate` takes a sample payload and returns the lines that would be posted
  (accounts, amounts, which rule matched) – nothing is written.
- **Year-end close** (plan §7.5, P2B-Q11): `Open → Closing` only when all twelve periods are Closed except the last,
  which must be SoftClosed; no pending journals, no open posting exceptions for the year; the next financial year
  exists; the company has a Retained Earnings account. Then `YearCloseRequestedV1` → Engine posts the closing journal →
  `YearClosingPostedV1` → last period Closed, year **Closed**. Re-opening a closed year (`accounts.year.reopen`, reason)
  reverses the closing journal.

### 4.3 gRPC

| Service.method | Purpose |
|---|---|
| `MappingResolver.Resolve(org, event_code, version, components[], dimensions)` | Lines (account, side, component) and the matched rule ids, or a list of unresolved components |
| `AccountLookup` (existing) | + `party_type`, flags (additive fields) |
| `PeriodService` (existing) | + `GetYear(year_id)` with status (closing journal checks) |

### 4.4 REST API (outline)

`GET /api/v1/accounts/events/definitions`, `GET/POST/PUT /api/v1/accounts/events/mappings[/{id}]`,
`POST /…/mappings/{id}/deactivate|reactivate`, `POST /api/v1/accounts/events/simulate`,
`GET /api/v1/accounts/years/{id}/close-checklist`, `POST /api/v1/accounts/years/{id}/close`, `POST /…/reopen`.

### 4.5 Events and audit

`AccountingMappingChangedV1` (plan §8), `FinancialYearStatusChangedV1`, `YearCloseRequestedV1` (command). Audit:
`MasterData` for mappings, `Configuration` for the year close.

---

## 5. Accounting Engine Service

### 5.1 Entities and tables (outline)

| Table | Key columns | Rules |
|---|---|---|
| `journals` (changed) | `journal_type` now General, **Receipt, Payment, Contra, Opening, Closing, Auto** (Reversal exists); + `voucher_mode` (Cash / Bank), `bank_account_id`, `party_id` (header party of receipts / payments), `payee`, `instrument_no` / `instrument_date` (cheque, transfer ref) | Types share the Phase 2A lifecycle, approval and posting; each type has its own gapless sequence (D11) and number format (`numbering.voucher.format` per type) |
| `journal_lines` (changed) | + `party_id`, `open_item_ref` (invoice / document ref for party lines), `due_date` | A line on a Receivable / Payable control account **requires** a party of the matching type (P2B-Q3) |
| `parties` | id, organization_id, type (Customer / Supplier / Both), code, name, category, tax id, contact, credit days, receivable / payable control account id, active, row version | Lightweight (P2B-Q1); code unique per company ignoring case; no delete once used, only deactivate; migrated to the Phase 4 masters through events |
| `open_items` | id, organization_id, party_id, unit_id, source journal / line, document ref, document date, due date, side (Dr / Cr), original amount, open amount, status (Open / PartlyAllocated / Settled), kind (Invoice / Advance / CreditNote / Opening) | Created **in the posting transaction** for every party line; `open_amount` changes only through allocations (and their reversals) |
| `allocations` | id, organization_id, party_id, debit open item, credit open item, amount, allocated_by/at, reversed_by/at | Σ allocations ≤ open amounts on both sides; reversible (no delete); allocation never touches GL (both sides are already posted) |
| `bank_accounts` | id, organization_id, ledger_account_id (Bank / Cash control account), kind (Bank / Cash), bank name, branch, account number (masked in lists), IFSC / SWIFT, currency, active | One per bank ledger account; account number is sensitive (masked, export permission) |
| `bank_reconciliations` | id, bank_account_id, statement_date, statement_balance, status (Draft / Completed), completed_by/at | Completed only when book balance – uncleared items = statement balance |
| `bank_reconciliation_items` | reconciliation_id, gl_entry_id, cleared_date / statement line (date, description, amount), match status | A GL row is cleared once; clearing is a separate table (GL rows stay immutable) |
| `processed_accounting_events` | source_event_id (unique), event_code, source module / document type / id, received_at, outcome (Posted / Exception), journal_id | Idempotency key for the pipeline (plan §7.4 step 3), together with the Wolverine inbox |
| `posting_exceptions` | id, organization_id, source_event_id, event_code, payload (JSON), reason code (`mapping.missing`, `period.not_open`, `account.inactive`, `journal.unbalanced`, `party.unknown`, …), message, attempts, status (Open / Reprocessed / Discarded), resolved_by/at | One open exception per source event; reprocess re-runs the full pipeline; discard needs a reason and permission |
| `year_opening_balances` | organization_id, year_id, ledger_account_id, unit_id, debit, credit | Snapshot written with the closing journal (P2B-Q12); verification only – the trial balance stays cumulative |

### 5.2 Voucher behaviour

| Type | Lines entered by the user | Generated line | Typical use |
|---|---|---|---|
| Receipt | Credit lines (party / income / other) | Debit to the chosen bank or cash account | Customer payment, advance, other income |
| Payment | Debit lines (party / expense / other) | Credit to the chosen bank or cash account | Supplier payment, advance, expense |
| Contra | One bank / cash account to another | Both sides bank / cash only | Cash deposit, withdrawal, transfer |
| Journal voucher | Free double entry (= Phase 2A General journal) | – | Adjustments |

Receipt and Payment vouchers may **allocate** to the party's open items while being entered (stored as proposed
allocations, applied at posting); any unallocated party amount becomes an **advance** open item (P2B-Q5). Print layout
per voucher type through `createPdf` with the client header from `pdf-settings.json` (P2B-Q14).

### 5.3 Automatic posting pipeline (plan §7.4)

1. Consumer per accounting event contract (`CustomerAdvanceReceivedV1`, `SupplierAdvancePaidV1`,
   `SalesInvoicePostedV1`, `PurchaseInvoicePostedV1` in 2B – the contracts live in `Nexora.Contracts`; real publishers
   arrive in Phase 4).
2. Wolverine inbox + `processed_accounting_events` (unique `source_event_id`) drop duplicates – the X1 exit criterion.
3. `MappingResolver.Resolve` (gRPC); `AccountLookup` / `PeriodService` checks; build lines with party and open-item
   data from the payload.
4. Post with journal type **Auto** and the source fields filled (no approval – P2B-Q9) in the Phase 2A posting
   transaction; write the processed-event row in the same transaction.
5. Publish `AccountingPostingCompletedV1 { SourceEventId, SourceDocumentId, JournalId, JournalNumber }`.
6. Business failure → `posting_exceptions` row + `AccountingPostingFailedV1`; the message is **acknowledged** (no
   retry storm). Transient failure (gRPC down, deadlock) → Wolverine retries, then the dead-letter queue (Phase 1
   replay tooling).
7. **Reprocess** (single or bulk) re-reads the stored payload and runs steps 3–6 again.
8. **Reconciliation job** (scheduled, `Posting:ReconciliationCron`, plus on demand): processed events vs. journals vs.
   open exceptions per source document; differences listed on a screen and logged.
9. Period close (`GetPendingForPeriod`) now also counts open exceptions and unprocessed events dated in the period.

### 5.4 Opening balances (P2B-Q6)

One **Opening** journal per company (cut-over), dated on the first day of the first financial year; lines for any
balance-sheet account, party lines create open items of kind Opening (with document ref and due date), bank lines
carry the bank account. Save as draft any number of times; on **Finalise** the Engine adds the difference line to the
flagged Opening Balance Difference account (flagged in the UI and the trial balance until it is zero), then the normal
approval and posting apply. Income / expense accounts are refused in an opening journal.

### 5.5 Year-end close (plan §7.5, P2B-Q11, P2B-Q12)

On `YearCloseRequestedV1` the Engine builds the **Closing** journal dated on the year's last day: one line per income /
expense account and branch with the opposite of its year balance, the net to Retained Earnings (per branch), posted with
a dedicated permission into the SoftClosed last period (only this journal type may), number from the Closing sequence.
Then it writes `year_opening_balances` for balance-sheet accounts and publishes `YearClosingPostedV1`. Because
balances are cumulative per period, the next year's trial balance opens with exactly these balances – verified by the
exit test (X3).

### 5.6 REST API (outline)

Vouchers: `GET/POST /api/v1/accounts/vouchers?type=`, `GET/PUT /…/{id}`, `POST /…/{id}/submit|withdraw|cancel|post|reverse|copy`,
`GET /…/{id}/print-data`, `GET /…/export`. Parties: `GET/POST/PUT /api/v1/accounts/parties[/{id}]`,
`POST /…/{id}/deactivate|reactivate`, `GET /…/{id}/ledger`, `GET /…/{id}/open-items`, `GET /…/export`.
Allocations: `POST /api/v1/accounts/allocations`, `POST /…/{id}/reverse`, `GET /…/suggest?partyId=` (oldest first).
Bank: `GET/POST/PUT /api/v1/accounts/bank-accounts[/{id}]`, `GET/POST /api/v1/accounts/bank-reconciliations`,
`PUT /…/{id}/items`, `POST /…/{id}/complete`. Opening: `GET/PUT /api/v1/accounts/opening-balances`, `POST /…/finalise`.
Pipeline: `GET /api/v1/accounts/posting-exceptions`, `POST /…/{id}/reprocess`, `POST /…/reprocess` (bulk),
`POST /…/{id}/discard`, `GET /api/v1/accounts/posting-reconciliation`.

### 5.7 Events and audit

`JournalPostedV1` / `JournalReversedV1` (existing, now with `journal_type`, party and source fields),
`AccountingPostingCompletedV1`, `AccountingPostingFailedV1`, `PartyCreatedV1` / `UpdatedV1` / `StatusChangedV1`,
`YearClosingPostedV1`. Audit: `Transaction` for vouchers, allocations, reconciliations, opening balances, reprocess /
discard; `MasterData` for parties and bank accounts.

---

## 6. Workflow Service

New transaction types in `Workflow:TransactionTypes`: `accounts.voucher.receipt`, `accounts.voucher.payment`,
`accounts.voucher.contra`, `accounts.opening` (journal vouchers keep `accounts.journal`). Approval rules screen offers
them; no other change. Auto-posted event journals never request approval (P2B-Q9).

---

## 7. Permissions (catalogue registration)

| Service | New keys |
|---|---|
| Accounting Configuration | `accounts.event.view`, `accounts.event.configure` (mappings), `accounts.event.simulate`, `accounts.year.close`, `accounts.year.reopen` |
| Accounting Engine | `accounts.voucher.view`, `.create`, `.edit`, `.submit`, `.cancel`, `.post`, `.reverse`, `.export`, `.print`; `accounts.party.view`, `.create`, `.edit`, `.deactivate`, `.export`; `accounts.allocation.manage`; `accounts.bank.view`, `.configure`, `.reconcile`; `accounts.opening.view`, `.edit`, `.finalise`; `accounts.posting-exception.view`, `.reprocess`, `.discard`; `accounts.posting-reconciliation.view`; `accounts.closing.post` (closing journal into a SoftClosed period) |

---

## 8. Frontend (App)

New items in the **Accounts** menu (menu seed, both `routes.json` copies, route config, help content per screen):

| Route | Screen | Highlights |
|---|---|---|
| `/accounts/vouchers` | Vouchers | Tabs or type filter Receipt / Payment / Contra / Journal; entry drawer per type (bank / cash account, party, instrument, lines, allocation panel with "suggest"); print (PDF) and export |
| `/accounts/parties` | Customers and suppliers | List, drawer form, party ledger (opening, lines, running balance, closing) and open items with allocations |
| `/accounts/bank-accounts` | Bank and cash accounts | Bank details (masked number), link to the ledger account |
| `/accounts/bank-reconciliation` | Bank reconciliation | Choose account and statement date, enter statement balance / lines, tick cleared GL rows, live difference, complete |
| `/accounts/opening-balances` | Opening balances | Grid by account (party / bank detail rows), running difference, finalise |
| `/accounts/event-mappings` | Accounting event mappings | Event catalogue (read-only), mapping rules per event and component with dimensions, **simulate posting** panel |
| `/accounts/posting-exceptions` | Posting exceptions | Open exceptions with reason, payload view, reprocess (single / bulk), discard with reason; reconciliation tab |
| `/accounts/periods` (changed) | Years and periods | Year close checklist and close / re-open actions |

---

## 9. Cross-cutting

- **Settings** (Configuration catalogue): `numbering.voucher.format` (exists) per voucher type
  (`numbering.voucher.receipt.format`, `…payment…`, `…contra…`, `…opening…`, `…closing…`, `…auto…`),
  `accounts.control-account.manual-lines` (Enum: Block / Warn, default **Block** – P2B-Q3),
  `accounts.allocation.auto-suggest` (Boolean), `accounts.voucher.approval-required` (Boolean, organisation).
- **Data scopes**: parties are company-level; vouchers, open items, reconciliations and exceptions are branch-scoped
  like journals (Phase 1 filters, `IUnitScoped`).
- **Sensitive data**: bank account numbers and party tax ids are masked in lists and exports unless the user holds the
  export permission; never logged.
- **Integrity**: Σ open amounts per party and control account = control account balance (verify endpoint, exit X5);
  GL stays append-only – clearing and allocation live in their own tables.
- **Availability** (D4): `MappingResolver` outage → pipeline messages retry (never lost); manual screens show 503.
- **Unique keys** registered with `UniqueViolations`; row versions on every editable row.

---

## 10. Sprints and checkpoints

Each checkpoint follows the context.md §2 procedure (snapshot `YOA-pre-P2B-Cn-*` → change → full build 0/0 → frontend
checks → complete runtime suite with outage tests → checkpoint log → user review). Numbering restarts at C1 for 2B.

| Sprint | Checkpoint | Content | Runtime suite |
|---|---|---|---|
| **10** | C1 | Parties (Engine), control-account rules (party required on Receivable / Payable lines, setting Block / Warn), `AccountLookup` additions, open items created at posting, party ledger API | PT-01.. |
| | C2 | Bank and cash accounts (API); vouchers: types, per-type numbering, bank / cash generated line, instrument fields, Workflow transaction types, print data, exports | VO-01.. |
| | C3 | Frontend: Customers and suppliers, Bank and cash accounts, Vouchers (entry, print), help | PT, VO, rule check |
| **11** | C4 | Bank reconciliation (API + screen) | BK-01.. |
| | C5 | Allocations and advances (API + allocation panel, suggest, reverse), party open-item verify | AL-01.. |
| | C6 | Opening balances (API + screen, difference account, finalise) | OB-01.. |
| **12** | C7 | Event catalogue (seed files), mappings, specificity resolver, `MappingResolver` gRPC, simulate (API + screen) | EM-01.. |
| | C8 | Posting pipeline: consumers, idempotency, exceptions, reprocess / discard, `AccountingPostingCompleted/FailedV1`, reconciliation job, test-harness publisher, period-close pending check extended (API + screen) | AP-01.. |
| | C9 | Year-end close: checklist, saga with the Engine, closing journal, opening snapshot, re-open (API + Years and periods UI) | YE-01.. |
| | C10 | `Phase2BExit` suite (one test per exit criterion), docs (`Phase2B_Accounting_Services.md` or an update of the 2A doc, `Local_Development_Setup.md`), close-out | P2B-EX |

---

## 11. Exit criteria (plan §9 + 2B work packages) → evidence

| # | Criterion | Evidence |
|---|---|---|
| X1 | Sending the same `CustomerAdvanceReceivedV1` three times produces exactly one journal | P2B-EX-01 |
| X2 | A missing mapping produces a posting exception that is reprocessed successfully after the mapping is fixed | P2B-EX-02 |
| X3 | Year-end close moves income / expense to Retained Earnings and the next year opens with correct balance-sheet balances | P2B-EX-03 |
| X4 | Vouchers of each type post with their own gapless numbers per type and year | P2B-EX-04 |
| X5 | Party open items reconcile with the control account balances; allocations never change GL | P2B-EX-05 |
| X6 | Opening balances post balanced; any difference sits on the flagged account | P2B-EX-06 |
| X7 | A completed bank reconciliation's book balance minus uncleared items equals the statement balance | P2B-EX-07 |
| X8 | Control accounts refuse lines without a party (setting Block) | P2B-EX-08 |
| X9 | Permissions and data scopes on every new endpoint; trial balance still balances | P2B-EX-09 |
| X10 | Mappings, vouchers, allocations, reconciliations, reprocess / discard and year close are audited | P2B-EX-10 |

---

## 12. Sprint specification files (to write and approve before code – plan §14)

`docs/sprints/Phase2B_Overview.md` (scope, order, conventions, decisions, change log), `VoucherManagement.md`,
`CashAndBank.md`, `ReceivablesPayables.md`, `OpeningBalances.md`, `AccountingEventMapping.md` (incl. the pipeline),
`YearEndClosing.md`; plus the physical design `docs/implementation/Phase2B_Database_Design.md`. Each sprint file in the
`Feature_Name.md` structure.

---

## 13. Decisions (formerly open questions; **all proposed defaults accepted 2026-11-25**)

| # | Question | Decision |
|---|---|---|
| P2B-Q1 | Where do customers / suppliers live until the Phase 4 masters exist? | **Lightweight parties in the Engine** (master plan §7.2), company-level, type Customer / Supplier / Both, with category and control account; migrated to the Phase 4 masters through events |
| P2B-Q2 | Are vouchers separate documents or typed journals? | **Typed journals** sharing the Phase 2A lifecycle, approval, posting, reversal and immutability; own gapless sequence and number format per type |
| P2B-Q3 | Manual lines on control accounts after 2B | Receivable / Payable lines **require a party**; setting `accounts.control-account.manual-lines` = **Block** (default) or Warn for lines without party; Bank / Cash accounts accept any voucher or journal |
| P2B-Q4 | What is an "invoice" before Sales / Purchasing exist? | Any **debit open item** of a customer (credit of a supplier) – from journals / vouchers with a document ref, from opening balances, or from `SalesInvoicePostedV1` / `PurchaseInvoicePostedV1` sent by the harness |
| P2B-Q5 | Allocation rules | Manual allocation with an **oldest-first suggestion**; unallocated receipt / payment amount becomes an **advance**; allocations reversible, never deleted, never touch GL |
| P2B-Q6 | Opening balances | **One opening journal per company** on the first day of its first financial year; party and bank detail lines; difference to the flagged Opening Balance Difference account at finalise; normal approval and posting |
| P2B-Q7 | Event catalogue ownership | **Central catalogue seeded from JSON files** in Accounting Configuration (versioned, not editable per company); mappings per company |
| P2B-Q8 | Mapping precedence | **Most specific match wins** (count of matching dimensions; branch before company-wide); equal specificity for the same component refused at save |
| P2B-Q9 | Do auto-posted journals need approval? | **No** – the source document was approved in its module; posted directly as type Auto; an event definition may switch to "Draft for review" later |
| P2B-Q10 | Failure handling | Business failures → **posting exception** (acknowledged, reprocessable, discard with reason); transient failures → Wolverine retries then DLQ; period close blocked while exceptions are open in the period |
| P2B-Q11 | Year-end close preconditions | Periods 1–11 Closed, period 12 SoftClosed, no pending journals or open exceptions, next year exists, Retained Earnings account flagged; closing journal per branch posted into the SoftClosed last period; re-open reverses it |
| P2B-Q12 | Opening of the next year | **No carry-forward journal** – balances are cumulative, so balance-sheet accounts continue and P&L accounts restart at zero after the closing journal; a `year_opening_balances` snapshot is written for verification |
| P2B-Q13 | Test-harness publisher | A **Development-only endpoint in the Sample service** (`Harness:Enabled`, off by default and in production) that publishes the 2B accounting event contracts through the outbox |
| P2B-Q14 | Voucher print | Client-side PDF through `createPdf` with the existing `pdf-settings.json` header; one layout per voucher type in the same file (no server templates) |
| P2B-Q15 | Bank reconciliation input | **Manual** statement balance and lines with ticking of GL rows; statement file import later |
| P2B-Q16 | Start | Write and approve the sprint files and database design now; code after the user's go-ahead |

---

## 14. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Duplicate or out-of-order events create double postings | Inbox + unique `source_event_id` written in the posting transaction; X1 |
| Mapping gaps silently stop postings | Exceptions queue with reason codes, period close blocked, reconciliation job; X2 |
| Sub-ledger drifts from the control accounts | Open items written in the posting transaction; verify endpoint; X5 |
| Year-end close races with late postings | Strict preconditions, SoftClosed last period, only the Closing type may post into it |
| Party model diverges from the Phase 4 masters | Keep parties lightweight; ids and events designed for migration |
| Scope creep (tax, multi-currency, statement import) | Explicitly out of scope; dimensions reserved only |
| Sensitive bank / tax data exposure | Masking, export permission, no logging |

---

## 15. Effort (estimate)

~6 weeks (Sprints 10–12) for the reference squad; 10 checkpoints. Docker / Compose / CI entries stay deferred. No
browser checklist is planned (the Phase 2A practice); one can be added if requested.

## 17. Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| C1 | 2026-11-25 | **Code complete** (user: C1 → C2 → C3 one by one, the complete runtime suite once after C3). Snapshot `YOA-pre-P2B-C1-20261125-004725.zip`. Engine: `Party` (+ `party_addresses` on the shared address model), `OpenItem`; journal lines `party_id`, `document_ref`, `document_date`, `due_date`, `is_generated`; control-account rule at save (party exists) / submit / posting with `accounts.control-account.manual-lines` (Block / Warn; reversals not re-checked); open items written in the posting transaction (Invoice / CreditNote / Advance / Opening), reversal sets them `Reversed`; party list / detail / tax-id reveal / ledger / open items / verify; permissions `accounts.party.*`; migration `Parties` (checks, `ux_parties_code_ci`, `open_items_guard`, grants); events `PartyCreatedV1` / `UpdatedV1` / `StatusChangedV1`; tests `Parties.Tests.ps1` PT-00..PT-10 |
| C2 | 2026-11-25 | **Code complete.** `BankAccount` (+ list with book balance, number reveal, transactions); vouchers Receipt / Payment / Contra as typed journals (`VoucherBuilder` adds the generated bank line, `VoucherChecks` at submit and posting), per-type numbering (`numbering.voucher.format` with `{TYPE}` = RCV / PAY / CON, Configuration rule `requiredTokens`), Workflow transaction types `accounts.voucher.*` / `accounts.opening`, `accounts.voucher.approval-required`, print data, list / export (type required), voucher actions reuse the journal use cases; `/journals` refuses to edit typed journals; permissions `accounts.voucher.*`, `accounts.bank.*`; migration `Vouchers`; tests `Vouchers.Tests.ps1` VO-00..VO-10 |
| C3 | 2026-11-25 | **Code complete.** Menu items Vouchers / Customers and suppliers / Bank and cash accounts (seed, both `routes.json`, route config, icons), screens with drawers (party form with addresses and tax-id reveal, ledger and open-items tabs; bank account form with number reveal and transactions; voucher tabs Receipts / Payments / Contra / Journals, entry drawer per type, client-side PDF print), party row on journal / voucher lines, help content; form option endpoints under each screen's view permission. Frontend typecheck / lint / build clean, rule check 0 (311 files, 17 routes, 16 help screens). **Done.** |
| Sprint 10 verification | 2026-11-25 | Release + Debug 0 warnings / 0 errors. Complete runtime suite with outage tests: first run 255/271 – defect found and fixed (Engine approval-answer handlers ignored the voucher transaction types, so vouchers stayed Submitted; now `JournalApprovalTypes.IsEngineType`); frontend follow-ups: approval trail per journal type, rule drawer "Applies to" (Journal / Receipt / Payment / Contra voucher) instead of a fixed `accounts.journal`; test fixes: PT open-item helper (PS 5.1 array unrolling), AC-22 / JR-01 / JR-02 updated to the Phase 2B catalogue. Re-run: Parties 11/11, Vouchers 11/11, complete suite **269/271** – only AZ-07 / AZ-14 (accepted precondition: a second System Administrator, `abdul`, exists). Frontend typecheck / lint / build / rule check clean. Afterwards (user request) System Administrator removed from `abdul`; Authorization 14/14 |
| C4 | 2026-11-25 | **Done.** Snapshot `YOA-pre-P2B-C4-20261125-090403.zip`. Engine: `BankReconciliation` + items (Draft / Completed; one draft per account; statement date after the last completed; ticks only uncleared GL rows of the account up to the statement date, cleared date posting … statement; complete only when book − uncleared = statement (X7), figures frozen; re-open latest only with reason; cancel deletes the draft; company-level data scope required); bank transactions with cleared date and `cleared` filter; migration `BankReconciliation` (one-draft / cleared-once indexes, guard triggers, no-truncate, grants); `/api/v1/accounts/bank-reconciliations` (+ `form/bank-accounts`) under `accounts.bank.reconcile`; audit started / completed / reopened / cancelled. Menu **Bank reconciliation** (order 38, `ReconciliationOutlined`); screen with live summary, ticks, statement-only lines, re-open; help. Tests `Bank.Tests.ps1` BK-00..BK-07; AC-22 / JR-01 updated. Release + Debug (non-incremental) 0/0; frontend checks clean (321 files, 18 routes, 17 help screens); complete runtime suite with outage tests **279/279** |
| C5 | 2026-11-25 | **Done.** Snapshot `YOA-pre-P2B-C5-20261125-094533.zip` (taken after the C5 source edits had started; the C4 snapshot is the clean rollback point). Engine: `Allocation` (Dr / Cr open item pair, same party and account, amount within both open amounts, items locked `FOR UPDATE` in id order, reversal keeps the row with reason), `VoucherAllocation` proposals on draft receipts / payments applied in the posting transaction (409 `allocation.exceeds_open` refuses the posting), reversing an allocated journal 409 `journal.allocated`; `/api/v1/accounts/allocations` (list, suggest oldest due first, create, reverse), `/vouchers/form/open-items`; permission `accounts.allocation.manage`, setting `accounts.allocation.auto-suggest` (Boolean, default true), `Allocations:MaxPerRequest`; migration `Allocations` (guard trigger: never deleted, only the one-time reversal changes the row; no-truncate; grants). Screens: party drawer Allocate dialog (suggest) and Allocations tab (reverse); voucher allocation panel (pre-filled per setting); help. Tests `Allocations.Tests.ps1` AL-00..AL-09; JR-01 / JR-02 updated. Release + Debug (non-incremental) 0/0; frontend checks clean; complete runtime suite with outage tests **289/289** |
| C6 | 2026-11-25 | **Done.** Snapshot `YOA-pre-P2B-C6-20261125-102422.zip`. Accounting Configuration: ledger account flags `is_opening_difference` / `is_retained_earnings` (suitable accounts only, one per company `ux_ledger_accounts_*`, cannot be removed while the account has a balance, flagged accounts cannot be deactivated – 409 `coa.flag_in_use`); `AccountLookup` additive fields + `GetFlaggedAccounts`; migration `AccountFlags`; chart form switches. Engine: `/api/v1/accounts/opening-balances` (GET, PUT draft, POST finalise = difference line on the flagged account + submit `accounts.opening`; `form/accounts|branches|parties`), opening journal type Opening dated on the first day of the first year, balance-sheet accounts only, one per company (`ux_journals_opening_per_company`, migration `OpeningJournal`), `Opening:MaxLines` 2000, permissions `accounts.opening.view|edit|finalise`, audit saved / finalised; trial balance flags the difference account. **Defect fixed:** `PostingStatus.GetAccountActivity` still returned the pre-GL placeholder (no postings, zero balance) – it now reads the GL rows, so code lock after posting and the balance checks on deactivation / flag removal work. Menu **Opening balances** (order 39, `FlagOutlined`), screen, help. Tests `OpeningBalances.Tests.ps1` OB-00..OB-07; AC-22 / JR-02 updated. Release + Debug (non-incremental) 0/0; frontend checks clean (330 files, 19 routes, 18 help screens); complete runtime suite with outage tests **297/297** |
| C7 | 2026-11-25 | **Done.** Snapshot `YOA-pre-P2B-C7-20261125-112400.zip`. **Service identity (P2B-Q17):** Identity `POST /api/auth/service-token` (registered clients in `ServiceTokens:Clients`, secret only in user secrets via `configure-secrets.ps1` → `EngineServiceClientSecret`; 5-minute RS256 tokens, audience `nexora-internal`, claims `client_id` / `nexora_perm`, no organisation; refusals audited `identity.service-token.denied`); BuildingBlocks: second bearer scheme `ServiceToken` (ordinary endpoints keep the user audience and refuse service tokens), `ServiceIdentity.EnsureServicePermission` (permission from the token, call logged with the client id), `ICurrentUser.ClientId`, `IServiceTokenProvider` (cached client-credentials token); Accounting Configuration `AccountLookup` / `PeriodService` / new `MappingResolver` accept service tokens (`accounts.coa.view` / `accounts.year.view` / `accounts.event.resolve`), data scope off for them, organisation from the request. **Events:** catalogue file `Events/accounting-events.json` (4 events) + loader; mapping rules (Fixed / Role, branch / party category / payment method conditions, specificity 4/2/1; identical slot → `mapping.duplicate` / `mapping.ambiguous`); completeness; `MappingResolver` gRPC + simulate (writes nothing); permissions `accounts.event.view|configure|simulate|resolve`; `AccountingMappingChangedV1`; migration `EventMappings`. Screen **Accounting event mappings** + help. Tests `EventMapping.Tests.ps1` EM-00..EM-07; AC-02 / AC-22 updated. Release + Debug 0/0; frontend checks clean; complete runtime suite with outage tests **305/305** |
| C8 | 2026-11-25 | **Done.** Snapshot `YOA-pre-P2B-C8-20261125-121902.zip` (taken after the C8 edits had started; the C7 snapshot is the clean rollback point). Automatic posting (AccountingEventMapping.md): contracts `CustomerAdvanceReceivedV1`, `SupplierAdvancePaidV1`, `SalesInvoicePostedV1`, `PurchaseInvoicePostedV1`, `AccountingPostingCompletedV1` / `FailedV1`; Engine consumer (idempotent by event id, `processed_accounting_events`, `ux_journals_source_event_id`) resolves the mapping through gRPC with the service token, substitutes roles (party control, bank ledger), posts an Auto journal `AJ-…` as `system:accounting-events` with open items; business failures become `posting_exceptions` (reprocess / discard with reason, audited), outages retry and dead-letter; open exceptions block a period close (P2B-Q10); reconciliation endpoint and job; screen Posting exceptions (menu order 85); Sample dev harness `POST /api/v1/dev/accounting-events` (Development + `Harness:Enabled`, `sample.harness.publish`); migration `AutoPosting`. **Defects found by the runtime tests and fixed:** constructors taking `IServiceProvider` (gRPC callers, settings reader) broke Wolverine code generation for every handler using them (CreateParty 500, period close 503) – replaced by a scoped `ConsumerScope` holder, consumer and reprocessor are singletons opening their own scopes; audit columns of system work now use the ambient `SystemActor` (BuildingBlocks) when there is no user; the payload check runs on reprocess too. Test fixes: AP-09 reads dead letters with the Engine runtime role and expects 202 from replay. **Deviation:** the Engine service client also holds `config.setting.view` and Configuration's settings gRPC accepts service tokens (posting settings in consumers). Release + Debug 0 / 0; frontend clean. Complete suite with outage tests **314/315**, the one failure (AP-09, test defect) fixed – AutoPosting with outage tests **10/10**. |
| C9 | 2026-11-25 | **Done.** Snapshot `YOA-pre-P2B-C9-20261125-125203.zip`. Year-end close (YearEndClosing.md, P2B-Q11 / Q12). Accounting Configuration: year status Open → Closing → Closed with close columns; `GET years/{id}/close-checklist` (six preconditions), `POST years/{id}/close` (409 `year.close_precondition`), `POST years/{id}/reopen` (reason 10–500, latest closed year only); permissions `accounts.year.close` / `accounts.year.reopen`; period changes refused while Closing (`year.closing_in_progress`) or Closed (`year.closed`); Retained Earnings flag locked once a close used it; saga consumers (`YearClosingPostedV1` / `FailedV1`, `YearReopenedV1` / `ReopenFailedV1`) move the last period and the year, publish `FinancialYearStatusChangedV1` and audit (close-requested, closed, close-failed, reopen-requested, reopened, reopen-failed); migration `YearClose`. Engine: `YearCloseRequestedV1` consumer (idempotent, `year_close_requests`) posts the Closing journal `CL-FY…` per account and branch with the net on the flagged Retained Earnings account as `system:year-close` into the SoftClosed last period (only Closing journals and their reversal may), writes the `year_opening_balances` snapshot in the same transaction; re-open reverses it and supersedes the snapshot; closing journals cannot be reversed by hand (409 `journal.closing_not_reversible`); `GET trial-balance/opening-check?yearId=`; migration `YearClose` (append-only / supersede-once triggers, no-truncate, grants). UI: Years and periods – close checklist dialog, Closing… status with auto-refresh, re-open dialog, closing journal link; help updated. **Deviations:** `financial_years` also stores `closing_journal_number`, `pending_request_id` / `pending_request_kind` (saga correlation); `year_opening_balances` has `as_of_date` (needed by the opening check); the close / re-open consumer reuses the posting routine, so it reads accounts, the period and the posting settings through gRPC with the Engine service token (P2B-Q17) instead of “no gRPC calls”. Tests: YearEnd YE-00..YE-10 **11/11**; AC-02 (17 keys) and JR-01 (tables, 26 triggers) updated. Release + Debug 0 / 0; frontend typecheck / lint / build / rule check clean (348 files, 21 routes). Complete suite with outage tests **325/326** – the one failure (JR-01 trigger count, expected change) fixed, Journals 12/12. |
| C10 | 2026-11-25 | **Done – PHASE 2B COMPLETE (automated checks).** Snapshot `YOA-pre-P2B-C10-20261125-135652.zip`. Exit suite `Phase2BExit.Tests.ps1` (P2B-EX-00..10, one test per exit criterion X1–X10, own company; X3 runs after X4–X8 because the year close freezes FY2026) **11/11** on its first run; docs `Phase2B_Accounting_Services.md` (addendum to the 2A overview) and `Local_Development_Setup.md` (Phase 2B suites, `EngineServiceClientSecret`, Sample harness). Complete runtime suite with outage tests **337/337**. |

## 16. Next steps

1. ~~Review this plan; confirm or change P2B-Q1..Q16.~~ Done 2026-11-25 (all defaults accepted).
2. ~~Write `Phase2B_Overview.md`, the six sprint files and `Phase2B_Database_Design.md`~~ Written 2026-11-25 – review
   and approve them; decide P2B-Q17 (before C7).
3. Start Sprint 10 / C1 on the user's go-ahead.
