This file defines the **Phase 2B – Vouchers, Cash/Bank, AR/AP and Accounting Events** scope, sprint order and shared conventions for this project.
Claude must follow these requirement specifications, together with the individual sprint files listed below, when generating the application.

| Item | Value |
|---|---|
| Phase | 2B (plan §9, Sprints 10–12, ~6 weeks) |
| Status | **Decisions accepted 2026-11-25** (all proposed defaults P2B-Q1..Q16 accepted; P2B-Q17 service identity accepted) · sprint files written 2026-11-25, **awaiting review** |
| Plan | `docs/implementation/Phase2B_Implementation_Plan.md` |
| Physical design | `docs/implementation/Phase2B_Database_Design.md` |
| Sources | `docs/requirements/BaseWorkflow.md` §2.2, §5.7, §6.1–6.3, §8, §10.4–10.6 · `NEXORA_Implementation_Plan.md` §5, §7.2, §7.4, §7.5, §8, §9 (WP 2.8–2.14), §14 · `Phase2A_Overview.md` §4 (conventions carried over) · `docs/implementation/Phase2A_Accounting_Services.md` (what exists) · `CLAUDE.md` |
| Decisions applied | **D3** years / periods in Accounting Configuration · **D4** the Engine validates accounts, periods and mappings through gRPC only (no local replica) · **D10** `numeric(19,4)`, one base currency per company · **D11** gapless numbers per company + journal type + financial year, assigned at posting · **D12** no automated unit tests · P2A-Q1..Q15 unchanged · P2B-Q1..Q16 (§6) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Sprint files

| WP | Sprint file | Service(s) |
|---|---|---|
| 2.10 (parties, open items, allocations, party ledger) | `ReceivablesPayables.md` | Accounting Engine, Accounting Configuration (`AccountLookup` additions), App |
| 2.8 (vouchers) | `VoucherManagement.md` | Accounting Engine, Workflow (transaction types), Configuration (numbering), App |
| 2.9 (bank accounts, reconciliation) | `CashAndBank.md` | Accounting Engine, App |
| 2.11 (opening balances) | `OpeningBalances.md` | Accounting Engine, Accounting Configuration (flagged account), App |
| 2.12, 2.13 (event catalogue, mappings, pipeline, exceptions, harness) | `AccountingEventMapping.md` | Accounting Configuration, Accounting Engine, Sample (harness), App |
| 2.14 (year-end close) | `YearEndClosing.md` | Accounting Configuration, Accounting Engine, App |

## 2. Sprint order and checkpoints

Every checkpoint follows the context.md §2 procedure: zip snapshot `YOA-pre-P2B-Cn-*` → change → full build 0 warnings /
0 errors → frontend tsc / lint / build / rule check → complete runtime suite including outage tests → checkpoint log
(in the plan) → user review. Numbering restarts at C1 for 2B.

| Sprint | Checkpoint | Content | Sprint file | Runtime suite |
|---|---|---|---|---|
| **10** | C1 | Parties; control-account rule (party on Receivable / Payable lines, setting Block / Warn); `AccountLookup` additions; open items written at posting; party ledger and open-item APIs; verify endpoint | ReceivablesPayables §1.1–§1.3, §1.5 | `Parties.Tests.ps1` PT-01.. |
| | C2 | Bank and cash accounts (API – vouchers need them); vouchers: Receipt / Payment / Contra types, generated bank line, instrument fields, per-type gapless numbering, Workflow transaction types, print data, export | CashAndBank §1.1–§1.2, VoucherManagement §1.1–§1.4 | `Vouchers.Tests.ps1` VO-01.. |
| | C3 | Frontend: Customers and suppliers, Bank and cash accounts, Vouchers (entry drawer per type, print, export), help | ReceivablesPayables §1.6, CashAndBank §1.4, VoucherManagement §1.5 | PT, VO, rule check |
| **11** | C4 | Bank reconciliation (API + screen) | CashAndBank §1.3–§1.4 | `Bank.Tests.ps1` BK-01.. |
| | C5 | Allocations and advances (API, allocation panel in vouchers and the party screen, suggest, reverse) | ReceivablesPayables §1.4 | `Allocations.Tests.ps1` AL-01.. |
| | C6 | Opening balances (API + screen, Opening Balance Difference account, finalise) | OpeningBalances | `OpeningBalances.Tests.ps1` OB-01.. |
| **12** | C7 | Event catalogue (seed files), mappings, specificity, `MappingResolver` gRPC, simulate (API + screen) | AccountingEventMapping §1.1–§1.3 | `EventMappings.Tests.ps1` EM-01.. |
| | C8 | Posting pipeline: consumers, idempotency, exceptions, reprocess / discard, completion events, reconciliation job, test-harness publisher, period-close check extended (API + screen) | AccountingEventMapping §1.4–§1.7 | `AutoPosting.Tests.ps1` AP-01.. |
| | C9 | Year-end close: checklist, saga with the Engine, closing journal, opening snapshot, re-open (API + Years and periods UI) | YearEndClosing | `YearEnd.Tests.ps1` YE-01.. |
| | C10 | `Phase2BExit.Tests.ps1` (one test per exit criterion), service documentation, `Local_Development_Setup.md`, close-out | §5 | P2B-EX |

**Start (P2B-Q16):** code starts after the user approves these files. The service identity (P2B-Q17) is built at the
start of **C7** (Identity: service clients and client-credentials tokens; BuildingBlocks: token acquisition for outgoing
gRPC from consumers and acceptance on internal methods; `configure-secrets.ps1` entry), before the resolver.

## 3. Services, databases and ports

No new service and no new database. New gateway upstream paths (both Ocelot profiles; the Docker profile when Docker
work resumes):

| Service | New upstream paths |
|---|---|
| Accounting Configuration (7151 / 7152) | `/api/v1/accounts/events/{everything}` (catalogue, mappings, simulate). Year close lives under the existing `/api/v1/accounts/years/{everything}` |
| Accounting Engine (7161 / 7162) | `/api/v1/accounts/vouchers/{everything}`, `/api/v1/accounts/parties/{everything}`, `/api/v1/accounts/open-items/{everything}`, `/api/v1/accounts/allocations/{everything}`, `/api/v1/accounts/bank-accounts/{everything}`, `/api/v1/accounts/bank-reconciliations/{everything}`, `/api/v1/accounts/opening-balances/{everything}`, `/api/v1/accounts/posting-exceptions/{everything}`, `/api/v1/accounts/posting-reconciliation/{everything}` |
| Workflow (7171 / 7172) | none (new transaction types only) |
| Sample (7101) – Development only | `/api/v1/dev/accounting-events` – **not** added to any gateway profile; called directly on 7101 by the runtime tests (`Harness:Enabled`, default false) |

### 3.1 Service interactions (new in 2B)

| From → To | Kind | Contract | Use |
|---|---|---|---|
| Harness (Sample) → Engine | events | `CustomerAdvanceReceivedV1`, `SupplierAdvancePaidV1`, `SalesInvoicePostedV1`, `PurchaseInvoicePostedV1` | Accounting events (real publishers in Phase 4) |
| Engine → Accounting Configuration | gRPC | `MappingResolver.Resolve` (one batched call per event) | Ledger accounts for the event's components |
| Engine → source module (harness) | events | `AccountingPostingCompletedV1`, `AccountingPostingFailedV1` | Accounting reference / failure back to the source (BaseWorkflow §6.1 step 12) |
| Accounting Configuration → Engine | message (command) | `YearCloseRequestedV1` | Build and post the closing journal |
| Engine → Accounting Configuration | event | `YearClosingPostedV1`, `YearClosingFailedV1` | Finish or roll back the year close |
| Accounting Configuration → Engine | gRPC | `PostingStatus.GetPendingForPeriod` (**+ open exceptions**) | Period and year close |
| Engine → Workflow | message | `ApprovalRequestedV1` with transaction types `accounts.voucher.receipt`, `.payment`, `.contra`, `accounts.opening` | Voucher and opening approvals (Workflow unchanged otherwise) |
| Engine → everyone | events | `PartyCreatedV1`, `PartyUpdatedV1`, `PartyStatusChangedV1` | Phase 4 masters will import parties |

The Phase 2A rules stay: gRPC with deadlines and retries, an unavailable dependency answers **503
`dependency_unavailable`** and changes nothing; messages are retried and never lost.

## 4. Shared conventions (apply to every Phase 2B sprint file)

`Phase1_Overview.md` §4 and `Phase2A_Overview.md` §4 apply unchanged (UUID v7, audit columns, `xmin` row versions,
`active` flag, response envelope, list conventions and exports, FluentValidation, `[HasPermission]`, outbox + inbox,
codes stored as typed and unique ignoring case, `numeric(19,4)`, accounting dates as `date`, company = financial
entity, data-scope filters, `UniqueViolations`, triggers mapped to 409 `record_immutable`). Additions:

### 4.1 Journal types (P2B-Q2: vouchers are typed journals)

| `journal_type` | Created by | Approval | Numbering (setting → `{TYPE}`) | Sprint file |
|---|---|---|---|---|
| `General` | Journal / journal voucher screen | `accounts.journal` | `numbering.journal.format` | exists |
| `Reversal` | Reverse action | none (posted at once) | `numbering.reversal.format` | exists |
| `Receipt` | Vouchers | `accounts.voucher.receipt` | `numbering.voucher.format`, `{TYPE}` = `RCV` | VoucherManagement |
| `Payment` | Vouchers | `accounts.voucher.payment` | `numbering.voucher.format`, `{TYPE}` = `PAY` | VoucherManagement |
| `Contra` | Vouchers | `accounts.voucher.contra` | `numbering.voucher.format`, `{TYPE}` = `CON` | VoucherManagement |
| `Opening` | Opening balances | `accounts.opening` | `numbering.voucher.format`, `{TYPE}` = `OB` | OpeningBalances |
| `Closing` | Year-end close | none (system, posted at once) | `numbering.voucher.format`, `{TYPE}` = `CL` | YearEndClosing |
| `Auto` | Posting pipeline | none (P2B-Q9) | `numbering.voucher.format`, `{TYPE}` = `AJ` | AccountingEventMapping |

Every type keeps its own gapless sequence per company and financial year (D11, `number_sequences` keyed by type).
`numbering.voucher.format` already exists (Phase 1 catalogue, default `{TYPE}-{FY}-{SEQ:6}`); because several types
share it, the Configuration validator additionally requires `{TYPE}` in it (400 `setting.value_invalid` otherwise).
All types share the Phase 2A lifecycle, posting transaction, GL rows, balances, immutability triggers and reversal.

### 4.2 Parties and control accounts (P2B-Q1, P2B-Q3)
- A **party** is a lightweight customer / supplier of one company, kept in the Engine (`ReceivablesPayables` §1.1).
- A line on a `Receivable` control account needs a party of type `Customer` or `Both`; on a `Payable` account `Supplier`
  or `Both` (derived from the account's `control_kind`; no separate party-type column on accounts).
- Setting `accounts.control-account.manual-lines` (`Block` default / `Warn`): Block refuses such a line without a party
  (400 `journal.party_required`); Warn accepts it with a warning and the amount shows as "unassigned" in the verify
  endpoint. Bank / Cash control accounts accept lines from any voucher or journal; the Phase 2A control-account warning
  remains for them.
- Every posted party line creates an **open item** in the same transaction (`ReceivablesPayables` §1.3).

### 4.3 Money flow rules
- Allocations, bank-reconciliation clearing and opening snapshots live in their own tables; **GL rows stay append-only**.
- A posted journal with active allocations on its open items cannot be reversed until the allocations are reversed
  (409 `journal.allocated`).
- Income / expense accounts are refused in opening journals; only the Closing journal may post into a SoftClosed period.

### 4.4 Events (additions to plan §8)

| Event | Publisher | Consumers |
|---|---|---|
| `PartyCreatedV1`, `PartyUpdatedV1`, `PartyStatusChangedV1` | Engine | none in 2B (Phase 4 masters) |
| `JournalPostedV1`, `JournalReversedV1` (existing) | Engine | + `journalType`, `sourceEventId` (additive fields) |
| `CustomerAdvanceReceivedV1`, `SupplierAdvancePaidV1`, `SalesInvoicePostedV1`, `PurchaseInvoicePostedV1` | Harness (Phase 4: Sales, Purchasing) | Engine |
| `AccountingPostingCompletedV1`, `AccountingPostingFailedV1` | Engine | Harness (log only) |
| `AccountingMappingChangedV1` | Accounting Configuration | none in 2B |
| `YearCloseRequestedV1`, `YearReopenRequestedV1` (commands), `FinancialYearStatusChangedV1` | Accounting Configuration | Engine; none |
| `YearClosingPostedV1`, `YearClosingFailedV1`, `YearReopenedV1` | Engine | Accounting Configuration |

Every state change also publishes `AuditRecordedV1` in the same transaction (categories in each sprint file).

### 4.5 Permissions

| Service | New keys |
|---|---|
| Accounting Configuration | `accounts.event.view`, `accounts.event.configure`, `accounts.event.simulate`, `accounts.year.close`, `accounts.year.reopen` |
| Accounting Engine | `accounts.voucher.view`, `accounts.voucher.create`, `accounts.voucher.edit`, `accounts.voucher.submit`, `accounts.voucher.cancel`, `accounts.voucher.post`, `accounts.voucher.reverse`, `accounts.voucher.export`, `accounts.voucher.print` · `accounts.party.view`, `accounts.party.create`, `accounts.party.edit`, `accounts.party.deactivate`, `accounts.party.export` · `accounts.allocation.manage` · `accounts.bank.view`, `accounts.bank.configure`, `accounts.bank.reconcile` · `accounts.opening.view`, `accounts.opening.edit`, `accounts.opening.finalise` · `accounts.posting-exception.view`, `accounts.posting-exception.reprocess`, `accounts.posting-exception.discard`, `accounts.posting-reconciliation.view` |

Journal vouchers keep the `accounts.journal.*` keys. The Closing journal is posted by the system inside the year-close
saga, authorised by `accounts.year.close` on the request (no separate Engine key – deviation from the plan's
`accounts.closing.post`, §7). System Administrator receives every key automatically.

### 4.6 Settings (registered in the Configuration catalogue)

| Key | Type | Default | Scope | Owner / sprint file |
|---|---|---|---|---|
| `numbering.voucher.format` | NumberingFormat | `{TYPE}-{FY}-{SEQ:6}` | Organisation | exists (Configuration); now **must contain `{TYPE}`**; §4.1 |
| `accounts.control-account.manual-lines` | Enum (`Block`, `Warn`) | `Block` | Organisation | Engine; ReceivablesPayables §1.2 |
| `accounts.allocation.auto-suggest` | Boolean | true | Organisation | Engine; ReceivablesPayables §1.4 |
| `accounts.voucher.approval-required` | Boolean | false | Organisation | Engine; VoucherManagement §1.3 |

Technical limits (`appsettings.json`, not business settings): `Vouchers:MaxLines` (200), `Allocations:MaxPerRequest`
(200), `Posting:ReconciliationCron` (`0 */30 * * * *`), `Posting:MaxAttempts` before a transient failure becomes an
exception (Wolverine policy, 5), `Events:DefinitionFiles`, `Harness:Enabled` (Sample, false).

### 4.7 Sensitive data
Bank account numbers and party tax ids are shown masked (`••••1234`) in lists, exports and the audit log; the full
value only in the detail endpoint for holders of `accounts.bank.configure` / `accounts.party.edit`. They are never
written to logs. Exports include the full value only with the export permission **and** the configure / edit
permission.

### 4.8 Frontend
New items in the **Accounts** menu (menu seed in User Administration, both `routes.json` copies, route config, help
content per screen – enforced by `Check-FrontendRules.ps1`):

| Route | Screen | Sprint file |
|---|---|---|
| `/accounts/vouchers` | Vouchers | VoucherManagement §1.5 |
| `/accounts/parties` | Customers and suppliers | ReceivablesPayables §1.6 |
| `/accounts/bank-accounts` | Bank and cash accounts | CashAndBank §1.4 |
| `/accounts/bank-reconciliation` | Bank reconciliation | CashAndBank §1.4 |
| `/accounts/opening-balances` | Opening balances | OpeningBalances §1.4 |
| `/accounts/event-mappings` | Accounting event mappings | AccountingEventMapping §1.8 |
| `/accounts/posting-exceptions` | Posting exceptions | AccountingEventMapping §1.8 |
| `/accounts/periods` (changed) | Years and periods: year close checklist, close / re-open | YearEndClosing §1.4 |

Shared `DataTable` with `selection` where bulk actions exist, drawers for entry, permission-driven actions, 409
handling, names instead of user ids (`userLabel`), PDF through `createPdf` (`pdf-settings.json`, `exports.<key>`).

### 4.9 Testing (CLAUDE.md, D12)
No unit tests. Each checkpoint adds its runtime suite (§2) with the sprint file's acceptance criteria, including outage
tests. Suites create their own companies and never change real company data; they leave no extra System Administrator
holders (context.md test lesson). The exit criteria (§5) become `Phase2BExit.Tests.ps1`.

## 5. Phase 2B exit criteria → sprint file

| # | Exit criterion | Covered in | Test |
|---|---|---|---|
| X1 | The same `CustomerAdvanceReceivedV1` sent three times produces exactly one journal | AccountingEventMapping §1.4 | P2B-EX-01 |
| X2 | A missing mapping creates a posting exception that reprocesses successfully once the mapping exists | AccountingEventMapping §1.5 | P2B-EX-02 |
| X3 | Year-end close moves income / expense to Retained Earnings; the next year opens with correct balance-sheet balances | YearEndClosing §1.2–§1.3 | P2B-EX-03 |
| X4 | Vouchers of each type post with their own gapless numbers per type and year | VoucherManagement §1.3 | P2B-EX-04 |
| X5 | Party open items reconcile with the control-account balances; allocations never change GL | ReceivablesPayables §1.3–§1.5 | P2B-EX-05 |
| X6 | Opening balances post balanced; any difference sits on the flagged account | OpeningBalances §1.2–§1.3 | P2B-EX-06 |
| X7 | A completed bank reconciliation's book balance minus uncleared items equals the statement balance | CashAndBank §1.3 | P2B-EX-07 |
| X8 | Control accounts refuse lines without a party (setting Block) | ReceivablesPayables §1.2 | P2B-EX-08 |
| X9 | Permissions and data scopes on every new endpoint; the trial balance still balances | every sprint file | P2B-EX-09 |
| X10 | Mappings, vouchers, allocations, reconciliations, reprocess / discard and year close are audited | every sprint file | P2B-EX-10 |

## 6. Decisions (formerly open questions; **all proposed defaults accepted 2026-11-25**)

| # | Question | Decision | Sprint file |
|---|---|---|---|
| P2B-Q1 | Where do customers / suppliers live until the Phase 4 masters? | Lightweight **parties in the Engine**, company-level, Customer / Supplier / Both, category and control accounts; migrated later through events | ReceivablesPayables §1.1 |
| P2B-Q2 | Vouchers: separate documents or typed journals? | **Typed journals** sharing the 2A lifecycle; own gapless sequence and number per type | VoucherManagement, §4.1 |
| P2B-Q3 | Manual lines on control accounts | Receivable / Payable lines **require a party**; `accounts.control-account.manual-lines` = Block (default) / Warn | ReceivablesPayables §1.2 |
| P2B-Q4 | What is an "invoice" before Sales / Purchasing? | Any debit open item of a customer (credit of a supplier) – journals / vouchers with a document ref, opening balances, harness invoice events | ReceivablesPayables §1.3 |
| P2B-Q5 | Allocation rules | Manual allocation with an **oldest-first suggestion**; unallocated receipt / payment amount = **advance**; allocations reversible, never deleted, never touch GL | ReceivablesPayables §1.4 |
| P2B-Q6 | Opening balances | **One Opening journal per company** on the first day of its first financial year; difference to the flagged account at Finalise; normal approval and posting | OpeningBalances |
| P2B-Q7 | Event catalogue ownership | **Central catalogue from JSON files** in Accounting Configuration; mappings per company | AccountingEventMapping §1.1 |
| P2B-Q8 | Mapping precedence | **Most specific match wins**; equal specificity for the same component and side refused at save | AccountingEventMapping §1.2 |
| P2B-Q9 | Approval of auto-posted journals | **None** – posted directly as type Auto | AccountingEventMapping §1.4 |
| P2B-Q10 | Failure handling | Business failures → posting exception (reprocess / discard); transient → retries then DLQ; period close blocked while exceptions are open | AccountingEventMapping §1.5 |
| P2B-Q11 | Year-end close preconditions | Periods 1–11 Closed, period 12 SoftClosed, nothing pending, next year exists, Retained Earnings flagged; closing journal per branch; re-open reverses it | YearEndClosing §1.1 |
| P2B-Q12 | Opening of the next year | **No carry-forward journal**; `year_opening_balances` snapshot for verification | YearEndClosing §1.3 |
| P2B-Q13 | Test-harness publisher | Development-only endpoint in the **Sample** service (`Harness:Enabled`) | AccountingEventMapping §1.7 |
| P2B-Q14 | Voucher print | Client-side PDF through `createPdf`, one layout per voucher type | VoucherManagement §1.4 |
| P2B-Q15 | Bank reconciliation input | **Manual** statement balance and lines, ticking GL rows | CashAndBank §1.3 |
| P2B-Q16 | Start | Sprint files and database design first; code after the user's go-ahead | §2 |

### 6.1 Question raised while writing the sprint files (**decided 2026-11-25: service identity, as proposed**)

| # | Question | Why it matters | Decision |
|---|---|---|---|
| **P2B-Q17** | How do message consumers call gRPC services? | The posting pipeline (C8) runs in a message consumer: it has **no user token**, yet D4 requires `MappingResolver.Resolve`, `AccountLookup` and `PeriodService` through gRPC. Phase 2A avoided this (C1 / C7 deviations: "no service identity exists"). Without an answer C8 cannot be built as planned | **Service identity (client credentials):** Identity issues short-lived (5 min) tokens to registered service clients (`nexora-engine`, secret in user secrets / `configure-secrets.ps1`, never in files); the token carries `client_id` and a fixed permission list (`accounts.event.resolve`, `accounts.coa.view`, `accounts.year.view` for the Engine) and **no** organisation-wide grant; gRPC servers accept it only on the listed internal methods, which still filter by the organisation in the request; every call is logged with the client id. Alternative (not recommended): Accounting Configuration consumes the events itself, resolves the mapping and sends the Engine a fully resolved posting command – moves posting orchestration into Configuration and duplicates the pipeline's failure handling |

Year close (C9) does **not** depend on P2B-Q17: `YearCloseRequestedV1` carries everything the Engine needs (YearEndClosing §1.2).

## 7. Change log and deviations

| Date | Change | Reason |
|---|---|---|
| 2026-11-25 | P2B-Q1..Q16 accepted as proposed; sprint files and database design written | User approval |
| 2026-11-25 | Details beyond the plan outline (recorded for review): **one** voucher numbering setting (`numbering.voucher.format` with `{TYPE}`, already in the catalogue) instead of six per-type keys – types still have separate gapless sequences, and the validator now requires `{TYPE}`; **no `party_type` column on ledger accounts** – derived from `control_kind` (Receivable → Customer, Payable → Supplier); the Closing journal is authorised by `accounts.year.close` on the request instead of a separate `accounts.closing.post`; open-item kinds `Invoice`, `CreditNote`, `Advance`, `Opening`; `voucher_allocations` (proposed allocations on a draft voucher) applied at posting; Contra vouchers keep the destination in `counter_bank_account_id`; `YearClosingFailedV1` rolls a year back from Closing to Open; the harness endpoint is not routed through the gateway; **bank and cash accounts move from C4 to C2 / C3** (vouchers need them), C4 keeps the reconciliation; **P2B-Q17** raised | Needed for consistent rules; only P2B-Q17 is an architectural question |

| 2026-11-25 | Sprint 10 implementation (C1–C3): the full tax id / account number is served by dedicated reveal endpoints (`GET /parties/{id}/tax-id` under `accounts.party.edit`, `GET /bank-accounts/{id}/account-number` under `accounts.bank.configure`, both audited as Security) instead of inside the detail answer; exports always mask them (stricter than §4.7); form option endpoints (`/journals/form/parties`, `/vouchers/form/accounts|branches|parties|bank-accounts|period`, `/parties/form/control-accounts`, `/bank-accounts/form/ledger-accounts`) so each screen needs only its own view permission; `journals_guard` unchanged (the new header columns are already frozen for posted journals by its whole-row comparison); reversal journals copy the party fields of the reversed lines and are not re-checked by the control-account rule; `PUT /journals/{id}` refuses typed journals (vouchers, opening) with 409 `journal.not_editable`; the voucher list requires `voucherType`; voucher reverse uses the server defaults (date per `accounts.reversal.default-date`) | Implementation of Sprint 10 |

### Existing code affected (changed during Phase 2B, after approval and with an execution task plan)
- **Accounting Engine:** journal types and number formats, party / open-item / allocation / bank / reconciliation / opening / pipeline tables, control-account rule, settings, new endpoints, `PostingStatus` extension.
- **Accounting Configuration:** `ledger_accounts` flags (`is_opening_difference`, `is_retained_earnings`), event definitions and mappings, `MappingResolver` gRPC, `AccountLookup` additive fields, year status `Closing` and the close saga.
- **Workflow:** `Workflow:TransactionTypes` gains the voucher and opening types (configuration only).
- **Configuration:** `numbering.voucher.format` validation requires `{TYPE}`.
- **Sample:** Development-only harness endpoint.
- **Contracts:** new events (§4.4) and `MappingResolver` proto; additive fields on `JournalPostedV1`, `JournalReversedV1`, `ChartAccount`, `AccountFacts`.
- **Identity / BuildingBlocks:** only if P2B-Q17 is accepted as proposed (service clients, token validation for internal gRPC methods).
- **App:** menu items, routes, screens, help content, PDF layouts.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Do not start a checkpoint until its sprint file is approved (P2B-Q16); service identity (P2B-Q17) first in C7, with an execution task plan (security change)
- Apply the shared conventions in §4, `Phase2A_Overview.md` §4 and `Phase1_Overview.md` §4 in every Phase 2B sprint file; record any deviation in §7
- Never hardcode accounts, account positions, mappings, approval levels or number formats in business logic (BaseWorkflow §10.4–10.5)
