This file defines **Journal Management** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 2.3 Journal management (frontend part of 2.7) |
| Service | Accounting Engine (`nexora_acct_engine`, schema `engine`, 7161/7162) |
| Status | Decisions accepted 2026-11-21 (P2A-Q6, Q9, Q10, Q14) · **awaiting review** |
| Depends on | `Phase2A_Overview.md`, `ChartOfAccounts.md` (`AccountLookup`), `FinancialPeriods.md` (`PeriodService`), `DataAccessScopes.md`, `ApprovalWorkflow.md` (from C7), `PostingEngine.md` (Post / Reverse) |
| Decisions | D4: accounts and periods validated through gRPC only · D10: money `numeric(19,4)`, base currency only in 2A · D11: the journal number is assigned at posting |
| Requirements | `BaseWorkflow.md` §2.2 principles 1–6, §5.6, §5.7; plan WP 2.3, §7.3 |

---

## 1. Journal Management

### 1.1 Engine skeleton (C5)
The Accounting Engine is cloned from the Sample template. It owns journals (this file), posting, the General Ledger and balances (`PostingEngine.md`).

#### Workflow / Process
1. Create the service (overview §3), database `nexora_acct_engine`, schema `engine`; organisation projection as in `ChartOfAccounts.md` §1.1.
2. gRPC clients for `AccountLookup` and `PeriodService` (Accounting Configuration) with deadlines and retries; `PostingStatus` server (`FinancialPeriods.md` §1.3).
3. Register the permission catalogue (§1.5) and the settings owned by the Engine (`accounts.reversal.default-date`).

#### Business Rules
- Journals are `IOrganizationScoped` + `IUnitScoped` + `IOwnedRecord`: users see and change only journals of their company, their allowed branches and – with `OwnOnly` scope – their own (Phase 1 filters, `DataAccessScopes.md`).
- Approvers open journals through the same filters; approval roles should be given to users whose data scope covers the branches they approve (documented in the help content and the admin guide).

#### Table Design
See §1.4.

### 1.2 Lifecycle and actions (BaseWorkflow §5.7)

#### Key Entities
- **Journal**: header with date, branch, narration, status, totals and source fields.
- **JournalLine**: one debit or credit to a ledger account.

#### Workflow / Process

```
Draft ──Submit──▶ Submitted ──(rule)──▶ Under approval ──all levels approved──▶ Approved ──Post──▶ Posted ──Reverse──▶ Reversed
  ▲  │                │  └──(no rule: auto-approve, P2A-Q6)──────────────────▶ Approved
  │  │                │                     │ reject                            │
  │  │                │                     ▼                                   └──Cancel (reason)──▶ Cancelled
  │  └──Cancel──▶ Cancelled             Rejected ──Copy──▶ new Draft
  └──── Withdraw (initiator) ◀──────────────┘ (from Submitted or Under approval)
```

| Action | From → To | Permission | Notes |
|---|---|---|---|
| Create | – → Draft | `accounts.journal.create` | `draft_number` assigned (`DR-000123`, database sequence, gaps allowed – not the accounting number) |
| Edit | Draft → Draft | `accounts.journal.edit` | Whole document (header + lines) replaced; row version |
| Submit | Draft → Submitted | `accounts.journal.submit` | Validation §1.3, then approval request |
| Withdraw | Submitted / Under approval → Draft | `accounts.journal.submit` (initiator only) | Sends `ApprovalWithdrawnV1`; decided steps stay in the Workflow history |
| Approval result | Submitted → Under approval / Approved; Under approval → Approved / Rejected | – (Workflow events) | `ApprovalWorkflow.md` |
| Cancel | Draft → Cancelled; Approved → Cancelled | `accounts.journal.cancel` | Reason required from Approved; allowed in any period status (no posting) |
| Copy | any → new Draft | `accounts.journal.create` | Copies header (date = today) and lines; new owner; `copied_from_journal_id` |
| Post | Approved → Posted | `accounts.journal.post` | `PostingEngine.md` §1.2 |
| Reverse | Posted → Reversed | `accounts.journal.reverse` | `PostingEngine.md` §1.4 |

Submit in detail:
1. Validate (§1.3), store `period_id` / `year_id` from `PeriodService`, totals, a new `submission_id`, `submitted_by/at`.
2. Status Submitted; outbox `ApprovalRequestedV1` (submission id, journal id, transaction type `accounts.journal`, company, branch, base amount = total debit, initiator, display summary) + `JournalSubmittedV1` + audit, one transaction.
3. Workflow answers with `ApprovalStartedV1` (→ Under approval, `approval_instance_id`), `ApprovalCompletedV1` (→ Approved, also for auto-approval; stores `approved_by_user_ids` and `independent_approval_required`) or `ApprovalRejectedV1` (→ Rejected, comment stored). The Engine applies an answer only if the journal is still pending **and** its `submission_id` matches (late answers after a withdraw are ignored and logged).
4. **Before C7** (no Workflow service yet) Submit approves directly (status Approved, `approved_at`); from C7 the message path replaces it.

#### Business Rules
- Only Draft journals can be edited; no physical delete of journals in any status (drafts are cancelled).
- Rejected and Cancelled are final; Copy starts again.
- Every transition writes `journal_status_history` and an audit record (category `Transaction`).

#### Table Design
See §1.4.

### 1.3 Validation rules

#### Business Rules

At **save** (create / edit, Draft) – no gRPC calls, so drafts can be saved while Accounting Configuration is unavailable:
- `journal_date` required; `narration` 1–500 characters; up to `Journals:MaxLines` (500) lines.
- Each line: `ledger_account_id` required; exactly one of `debit` / `credit` > 0 and the other 0 → 400 `journal.line_one_side`; ≤ 4 decimals → 400 `amount_precision`; ≤ 999 999 999 999 999.9999; description ≤ 500.
- Header and line branches (`organization_unit_id`) must be active units of the company inside the user's data scope (Phase 1 write check, 403 `data_scope.denied`).
- The journal may be unbalanced and have fewer than two lines while Draft.

At **submit** (adds):
- ≥ 2 lines → 400 `journal.too_few_lines`; Σ debit = Σ credit and > 0 (and the base amounts) → 400 `journal.unbalanced` with the difference.
- `AccountLookup.GetAccounts` (one call): every account found, active, `is_posting_allowed` and in the company's base currency → 400 `journal.account_invalid` with the line numbers and reasons.
- Control accounts (P2A-Q9): allowed; the response carries `warnings[]` (`journal.control_account_used`, line numbers) and the journal stores `has_control_account_warning`.
- `PeriodService.GetPeriodForDate`: a period exists and is **Open** → 400 `period.not_found` / `period.not_open` (P2A-Q14: the period is derived, never chosen).
- Currency = company base currency, rate 1 (D10, 2A) → 400 `journal.currency_not_supported` otherwise.
- Accounting Configuration unavailable → 503 `dependency_unavailable`; the journal stays Draft.

At **post**: all submit checks again (`PostingEngine.md` §1.2).

#### Table Design
None.

### 1.4 Tables

TableName :journals

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| organization_unit_id | Branch (header dimension; null = company level) | uuid | No | | |
| journal_type | `General` (2A); `Reversal` (PostingEngine §1.4); `Opening`, `Closing` reserved for 2B | varchar(30) | Yes | `General` | |
| status | `Draft` / `Submitted` / `UnderApproval` / `Approved` / `Rejected` / `Cancelled` / `Posted` / `Reversed` | varchar(30) | Yes | `Draft` | |
| draft_number | Working reference `DR-000123` (sequence, gaps allowed) | varchar(30) | Yes | | |
| number | Accounting number, gapless, assigned at posting (D11) | varchar(50) | No | | |
| journal_date | Accounting date | date | Yes | | |
| period_id, year_id | From `PeriodService` at submit / post | uuid | No | | (Accounting Configuration) |
| narration | Description of the journal | varchar(500) | Yes | | |
| currency_code | Transaction currency (= base in 2A) | char(3) | Yes | | |
| exchange_rate | Rate to base (= 1 in 2A) | numeric(19,8) | Yes | 1 | |
| total_debit, total_credit | Σ line amounts (transaction currency) | numeric(19,4) | Yes | 0 | |
| base_total_debit, base_total_credit | Σ base amounts | numeric(19,4) | Yes | 0 | |
| has_control_account_warning | A line uses a control account | boolean | Yes | false | |
| source_module | `Manual` in 2A; module name from 2B | varchar(50) | Yes | `Manual` | |
| source_document_type, source_document_id, source_event_id | Originating business transaction (BaseWorkflow §2.2 principle 6; 2B) | varchar(50), varchar(100), uuid | No | | |
| copied_from_journal_id | Source of a Copy | uuid | No | | journals |
| reversal_of_journal_id | Original journal (reversals) | uuid | No | | journals |
| reversed_by_journal_id | Reversal journal (originals) | uuid | No | | journals |
| submission_id | Current approval request (matches Workflow answers) | uuid | No | | |
| approval_instance_id | Workflow instance (null when auto-approved) | uuid | No | | |
| submitted_by, submitted_at | Initiator and time of the current submission | varchar(100), timestamptz | No | | |
| submitted_by_user_id | Initiator's user id (segregation-of-duties checks) | uuid | No | | |
| approved_at | Approval time | timestamptz | No | | |
| approved_by_user_ids | Approvers from `ApprovalCompletedV1` (empty when auto-approved) | uuid[] | No | | |
| independent_approval_required | From `ApprovalCompletedV1`; poster must differ from the initiator (PostingEngine §1.2) | boolean | Yes | false | |
| posted_by, posted_by_user_id, posted_at | Poster (name, id) and time | varchar(100), uuid, timestamptz | No | | |
| cancel_reason | Reason (required when cancelled from Approved) | varchar(500) | No | | |
| rejection_comment | Last rejection comment | varchar(1000) | No | | |

`created_by` (audit field) is the owner (`IOwnedRecord`). Physical design: `docs/implementation/Phase2A_Database_Design.md` §4. Indexes: unique (`organization_id`, `number`) where `number` is not null; unique (`organization_id`, `draft_number`); unique (`reversal_of_journal_id`) where not null (a journal is reversed once); (`organization_id`, `status`, `journal_date`); (`organization_id`, `period_id`, `status`) for `PostingStatus`; (`submission_id`). Unique indexes registered with `UniqueViolations`.

TableName :journal_lines

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| journal_id | Journal (`ON DELETE RESTRICT`; lines change only while Draft – PostingEngine §1.3) | uuid | Yes | | journals |
| line_no | 1..n, order of entry | integer | Yes | | |
| ledger_account_id | Account (Accounting Configuration id) | uuid | Yes | | |
| organization_unit_id | Branch of the line (defaults to the header branch) | uuid | No | | |
| debit, credit | Amount in transaction currency (one > 0) | numeric(19,4) | Yes | 0 | |
| base_debit, base_credit | Amount × rate, rounded to 4 decimals | numeric(19,4) | Yes | 0 | |
| description | Line text | varchar(500) | No | | |

Indexes: unique (`journal_id`, `line_no`); (`ledger_account_id`). Check constraints: `debit >= 0 AND credit >= 0 AND (debit = 0) <> (credit = 0)`.

TableName :journal_status_history

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| journal_id | Journal | uuid | Yes | | journals |
| from_status, to_status | Transition | varchar(30) | Yes | | |
| comment | Reason / approval comment | varchar(1000) | No | | |
| changed_at, changed_by | When / who (`system:workflow` for Workflow results) | timestamptz, varchar(100) | Yes | | |

Append-only; protected like `gl_entries` (PostingEngine §1.3).

### 1.5 REST API, events, permissions

#### Workflow / Process

| Method and path | Permission | Notes |
|---|---|---|
| `GET /api/v1/accounts/journals` | `accounts.journal.view` | List conventions; filters: status (also `pending` = Submitted + UnderApproval + Approved), period, date range, branch, number / draft number, created by, amount range, journal type |
| `GET /api/v1/accounts/journals/{id}` | `accounts.journal.view` | Header, lines (with account code / name from `AccountLookup`), status history, approval instance id, GL entries when posted |
| `POST /api/v1/accounts/journals` | `accounts.journal.create` | |
| `PUT /api/v1/accounts/journals/{id}` | `accounts.journal.edit` | Row version |
| `POST /api/v1/accounts/journals/{id}/submit` | `accounts.journal.submit` | Returns status and `warnings[]` |
| `POST /api/v1/accounts/journals/{id}/withdraw` | `accounts.journal.submit` | Initiator only → 403 `journal.not_initiator` |
| `POST /api/v1/accounts/journals/{id}/cancel` | `accounts.journal.cancel` | `{ reason }` |
| `POST /api/v1/accounts/journals/{id}/copy` | `accounts.journal.create` | Returns the new draft id |
| `POST /api/v1/accounts/journals/{id}/post`, `/reverse` | see `PostingEngine.md` | |
| `GET /api/v1/accounts/journals/export` | `accounts.journal.export` | `ExportResult`, `Export:MaxRows` |

| Event | Payload (besides standard metadata) |
|---|---|
| `JournalSubmittedV1` | `JournalId`, `SubmissionId`, `DraftNumber`, `JournalDate`, `UnitId`, `BaseAmount` |
| `JournalCancelledV1` | `JournalId`, `FromStatus`, `Reason` |
| `ApprovalRequestedV1` (command to Workflow) | `SubmissionId`, `TransactionType` (`accounts.journal`), `TransactionId`, `OrganizationId`, `UnitId`, `Amount`, `CurrencyCode`, `InitiatorUserId`, `Summary` (draft number, date, narration, line count) |
| `ApprovalWithdrawnV1` (command to Workflow) | `SubmissionId`, `TransactionId`, `WithdrawnBy` |

#### Business Rules
- Audit category `Transaction`; actions `accounts.journal.created|updated|submitted|withdrawn|approved|rejected|cancelled|copied` (post / reverse in `PostingEngine.md`), previous/new values for edits (header and line changes).
- Consumers of Workflow events are idempotent (inbox + `processed_integration_events`).

| Permission | Use |
|---|---|
| `accounts.journal.view` | List, details |
| `accounts.journal.create` | Create, copy |
| `accounts.journal.edit` | Edit drafts |
| `accounts.journal.submit` | Submit, withdraw own submissions |
| `accounts.journal.cancel` | Cancel drafts and approved journals |
| `accounts.journal.export` | Export |

#### Table Design
None.

### 1.6 User interface (`/accounts/journals`)

#### Workflow / Process
- Menu **Accounts → Journals**: `DataTable` with status tags, number (or draft number in grey), date, period, branch, narration, total, created by; filters as the API; **New journal**; export (PDF through `createPdf`, export key `accounts.journals`).
- **Journal entry page** (`/accounts/journals/new`, `/accounts/journals/:id`):
  - Header: date (the period name and status appear next to it from `GET /api/v1/accounts/periods/current` / the date's period; a warning when not Open), branch (user's allowed units), narration.
  - Line grid, keyboard-first: Enter / Tab move across account → debit → credit → description → next line (a new line is added at the end); account search by code or name (active, posting-allowed accounts of the company from the chart API, control accounts marked); typing a debit clears the credit and vice versa; Ctrl+Delete removes a line; line branch column hidden unless the user expands it.
  - Footer: totals Dr / Cr and the difference (red when ≠ 0), line count.
  - Actions by status and permission: Save draft, Submit, Withdraw, Cancel (reason dialog), Copy, Post, Reverse (C9); unsaved changes guard.
  - Submit shows server warnings (control accounts) and validation errors per line.
  - Read-only view for non-Draft journals: status timeline (history + approval steps from C9), GL lines once posted, links to the reversal / original.
  - **User names, never user ids (next_step.md 2026-11-24):** the edit and read-only views show "Created by … on … · Submitted by … · Posted by …", the history and the posted facts show who acted by display name, and the list has a *Created by* column. The API keeps the ids (`createdBy`, `submittedByUserId`, `postedBy`, history `changedBy`, GL `createdBy`; used for the withdraw check) and adds `createdByName`, `submittedByName`, `postedByName`, `changedByName`. Names come from User Administration (`ApproverCheck.GetUserNames`, caller's token, company of the token) through the shared `IUserNameResolver`, cached in memory for `UserNames:CacheSeconds` (60). `system:workflow` is shown as "Approval workflow", other non-user values as "System", an id unknown in the company as "Unknown user"; when User Administration does not answer the journal still loads and the names read "Name unavailable" (logged warning, not cached).
- Help content `domains/help/content/journalsHelp.ts` for `/accounts/journals`: lifecycle, keyboard shortcuts, balancing, period rule, control-account warning, draft vs accounting number, withdraw / cancel / copy.

#### Business Rules
- Amount inputs accept up to 4 decimals; display with thousands separators.
- 409 `concurrency_conflict` reloads with a message; 503 shows "Accounting configuration is temporarily unavailable – your draft is saved".

#### Table Design
None.

---

## 2. Acceptance criteria
- A draft with one line and an imbalance can be saved; submitting it → 400 `journal.too_few_lines` / `journal.unbalanced` with the difference.
- A line with both debit and credit, a negative amount or 5 decimals → 400.
- Submitting with an inactive, non-posting or unknown account → 400 with the line numbers; with a control account → success with a warning.
- Submitting with a date in a Future, SoftClosed or Closed period, or without a year → 400.
- With Accounting Configuration stopped: save works, submit → 503 and the journal stays Draft.
- Before C7 submit gives Approved; from C7 the status follows the Workflow answers; a late `ApprovalCompletedV1` after a withdraw does not change the journal.
- Edit of a non-Draft journal → 409 `journal.not_editable`; stale row version → 409 `concurrency_conflict`.
- Cancel from Approved without a reason → 400; Cancel of a Posted journal → 409.
- A branch-scoped user cannot see, create or edit journals of other branches (404 / 403); an `OwnOnly` user sees only own journals.
- Every action produces an audit record; `GET /journals?status=pending&periodId=` matches `PostingStatus.GetPendingForPeriod`.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never read Accounting Configuration tables; use `AccountLookup` / `PeriodService` (D4)
- Never assign the accounting number before posting (D11)
