This file defines **Posting Engine, General Ledger and Trial Balance** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 2.5 Posting engine, 2.6 General Ledger / Trial Balance (frontend part of 2.7) |
| Service | Accounting Engine (`nexora_acct_engine`, schema `engine`, 7161/7162); currency lock in User Administration |
| Status | Decisions accepted 2026-11-21 (P2A-Q7, Q11, Q12, Q13) · **awaiting review** |
| Depends on | `Phase2A_Overview.md`, `JournalManagement.md`, `ApprovalWorkflow.md`, `ChartOfAccounts.md`, `FinancialPeriods.md`, `AuditTrail.md` (protection pattern) |
| Decisions | **D3** period re-check immediately before commit · **D4** accounts / periods by gRPC · **D10** numeric(19,4), base currency · **D11** gapless numbering per organisation + journal type + financial year, assigned at posting |
| Requirements | `BaseWorkflow.md` §2.2 principles 1–6, §5.7 ("Posted financial transactions must not be edited or deleted directly"), §8, §10.4; plan WP 2.5, 2.6, §6.4, §7.4, §12 |

---

## 1. Posting Engine

### 1.1 Posting model
Posting turns an Approved journal into immutable General Ledger entries with a gapless number and updated balances, in **one database transaction**. Manual journals in 2A; from 2B the automatic posting pipeline (accounting events) uses the same posting routine.

#### Key Entities
- **GlEntry**: one immutable ledger line per journal line.
- **AccountBalance**: running totals per company, account, period and branch.
- **NumberSequence**: the gapless counter per company, journal type and financial year.
- **PostingRequest**: the stored result of a post / reverse action (idempotency).

#### Business Rules
- Every GL row references its journal, line, account, period, year, branch and the originating business transaction (source fields; `Manual` in 2A).
- Every posting has Σ base debit = Σ base credit (checked again inside the transaction).
- The branch of a GL row = line branch, else header branch, else the **company id** itself (the company is an organisation unit), so `organization_unit_id` is never null and data-scope filters work unchanged.

#### Table Design
See §1.2 and §1.3.

### 1.2 Post (P2A-Q7, Q12)

#### Workflow / Process
`POST /api/v1/accounts/journals/{id}/post` (`accounts.journal.post`, optional header `Idempotency-Key`):

1. **Idempotency**: if `posting_requests` has (`journal_id`, `post`) completed → return the stored result (200, same number). A second concurrent call waits on the journal row lock (step 2) and then finds the stored result.
2. Begin transaction; `SELECT … FOR UPDATE` on the journal; status must be `Approved` → otherwise 409 `journal.not_approved` (Posted → the stored result, step 1).
3. Data scope (company, branches) of the caller.
4. **Segregation of duties – second line of defence** (plan §6.4): when `independent_approval_required`, the caller ≠ `submitted_by_user_id` → 403 `posting.initiator_cannot_post`, and `approved_by_user_ids` must not contain the initiator → 409 `posting.sod_violation` (audited as a security event).
5. Lines again: ≥ 2, one side each, Σ debit = Σ credit (transaction and base) → 400 `journal.unbalanced`.
6. **Fresh gRPC checks (no cache)**: `AccountLookup.GetAccounts` (active, posting allowed) and `PeriodService.GetPeriodForDate` → period **Open** and equal to the stored period → otherwise 400 `journal.account_invalid` / `period.not_open`; unavailable → 503 `dependency_unavailable` (D3: this is the check that wins a race against a soft-close).
7. **Number** (D11): upsert and lock the `number_sequences` row (`organization_id`, `journal_type`, `year_id`) with `FOR UPDATE`; take `next_value`, format it, increment. The format is the company's setting at the first allocation of that type and year (`numbering.journal.format` for General, `numbering.reversal.format` for Reversal), stored as `format_snapshot` – later setting changes apply from the next year, so numbers within a year never change style or collide.
8. Insert one `gl_entries` row per line; upsert `account_balances` (+ debit / credit per company, account, period, branch).
9. Journal → `Posted`, `number`, `posted_by`, `posted_by_user_id`, `posted_at`; `journal_status_history`; `posting_requests` row with the result; outbox `JournalPostedV1` + audit (`accounts.journal.posted`).
10. Commit. **Any failure rolls back everything**, including the sequence increment – no number is consumed, so there are no gaps.

Lock order is always journal row → sequence row (no deadlocks); the sequence row is held only from step 7 to commit (local writes only, plan §12).

**Base currency lock** (P2A-Q12): User Administration consumes `JournalPostedV1`; if the company's `currency_locked` is false it sets it to true, audits `admin.organization.currency-locked` and publishes `OrganizationUpdatedV1` (`ChangedFields` = `currencyLocked`). Idempotent; later events change nothing.

#### Business Rules
- Posting is an explicit action; there is no auto-post on approval in 2A.
- Number tokens (existing NumberingFormat, `ConfigurationSettings.md`): `{FY}` = year code, `{YYYY}` / `{MM}` = journal date, `{BRANCH}` = header branch code (company code when none), `{TYPE}` = `JV` / `RV`, `{SEQ:n}`. A format must contain `{FY}` or `{YYYY}` to stay unique across years; if a formatted number already exists the posting fails with 409 `posting.number_conflict` and rolls back (no gap). The help content explains this.
- A journal is posted once; Posted / Reversed journals cannot be posted again (idempotent result instead).
- An outage of Accounting Configuration never leaves a half-posted journal (outage runtime test).

#### Table Design

TableName :number_sequences

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Company (primary key part) | uuid | Yes | | organizations |
| journal_type | `General` / `Reversal` (primary key part) | varchar(30) | Yes | | |
| year_id | Financial year (primary key part) | uuid | Yes | | (Accounting Configuration) |
| next_value | Next sequence number | bigint | Yes | 1 | |
| format_snapshot | Number format fixed at the first allocation | varchar(100) | Yes | | |
| last_number | Last formatted number (diagnostics) | varchar(50) | No | | |

Primary key (`organization_id`, `journal_type`, `year_id`). Not auditable (each allocation is part of the audited posting).

TableName :posting_requests

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| journal_id | Journal (primary key part) | uuid | Yes | | journals |
| action | `post` / `reverse` (primary key part) | varchar(20) | Yes | | |
| idempotency_key | Client key if sent | varchar(100) | No | | |
| result | Stored response (number, reversal id, status) | jsonb | Yes | | |
| completed_at, completed_by | When / who | timestamptz, varchar(100) | Yes | | |

Written in the posting transaction (so it exists only if the posting committed).

### 1.3 Immutability (P2A-Q13)

#### Workflow / Process
- The Engine runs with the login role **`nexora_engine_app`**; migrations run with the owner connection string `ConnectionStrings:DatabaseOwner` (same building-block extension as Audit). `setup-postgres.ps1` creates the role; its password is a user secret written by `configure-secrets.ps1` (never committed).
- Grants for `nexora_engine_app`:

| Table | Grants |
|---|---|
| `gl_entries`, `journal_status_history`, `posting_requests` | `SELECT`, `INSERT` |
| `journals`, `journal_lines`, `account_balances`, `number_sequences` | `SELECT`, `INSERT`, `UPDATE` (+ `DELETE` on `journal_lines` for draft edits) |
| outbox / inbox / `processed_integration_events`, projections | as the template |

- Triggers (owner-created; apply to every role, including the owner):

| Table | Trigger rule |
|---|---|
| `gl_entries` | `BEFORE UPDATE OR DELETE` (row) and `BEFORE TRUNCATE` (statement) → raise `gl_entries is append-only` |
| `journal_status_history`, `posting_requests` | Same as `gl_entries` |
| `journal_lines` | `BEFORE INSERT OR UPDATE OR DELETE` → raise unless the parent journal is `Draft` |
| `journals` | `BEFORE DELETE` → raise always; `BEFORE UPDATE` → when `OLD.status` is `Posted`, only `status → Reversed`, `reversed_by_journal_id` and `modified_*` may change; when `OLD.status` is `Reversed`, `Cancelled` or `Rejected`, nothing may change |

#### Business Rules
- Corrections only by reversal (§1.4) or a new adjusting journal (BaseWorkflow §2.2 principles 4–5).
- `account_balances` is derived data, updated only inside the posting transaction; `GET /api/v1/accounts/trial-balance/verify` recomputes it from `gl_entries` and reports differences (expected: none).

#### Table Design

TableName :gl_entries

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| journal_id, journal_line_id, line_no | Origin in the journal | uuid, uuid, integer | Yes | | journals, journal_lines |
| journal_number | Accounting number | varchar(50) | Yes | | |
| journal_type | `General` / `Reversal` | varchar(30) | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| organization_unit_id | Branch (company id when none) | uuid | Yes | | |
| ledger_account_id | Account | uuid | Yes | | (Accounting Configuration) |
| period_id, year_id | Period and year | uuid | Yes | | (Accounting Configuration) |
| posting_date | Journal date | date | Yes | | |
| debit, credit | Transaction-currency amounts | numeric(19,4) | Yes | 0 | |
| currency_code, exchange_rate | Transaction currency and rate | char(3), numeric(19,8) | Yes | | |
| base_debit, base_credit | Base-currency amounts | numeric(19,4) | Yes | 0 | |
| description | Line description, else the journal narration | varchar(500) | Yes | | |
| source_module, source_document_type, source_document_id | Originating business transaction | varchar(50), varchar(50), varchar(100) | Yes / No / No | `Manual` | |
| created_at, created_by | When / who posted | timestamptz, varchar(100) | Yes | | |

No `modified_*` columns (immutable; recorded deviation from the implied audit columns). Indexes: (`organization_id`, `ledger_account_id`, `posting_date`), (`organization_id`, `period_id`), (`journal_id`), (`organization_id`, `organization_unit_id`). Implements `IOrganizationScoped` + `IUnitScoped`.

TableName :account_balances

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Company | uuid | Yes | | organizations |
| ledger_account_id | Account | uuid | Yes | | |
| period_id | Period | uuid | Yes | | |
| organization_unit_id | Branch (company id when none) | uuid | Yes | | |
| period_start_date, period_end_date | Copied from the period (as-of queries without gRPC) | date | Yes | | |
| year_id | Year | uuid | Yes | | |
| debit_total, credit_total | Σ base debit / credit posted | numeric(19,4) | Yes | 0 | |

Primary key (`organization_id`, `ledger_account_id`, `period_id`, `organization_unit_id`); `xmin` row version. Implements `IOrganizationScoped` + `IUnitScoped`.

### 1.4 Reverse

#### Workflow / Process
`POST /api/v1/accounts/journals/{id}/reverse { reversalDate?, narration?, rowVersion }` (`accounts.journal.reverse`, optional `Idempotency-Key`):
1. Idempotency on (`journal_id`, `reverse`) as in §1.2.
2. Lock the original; it must be `Posted`, not reversed and not itself a `Reversal` → 409 `journal.not_reversible` (a wrong reversal is corrected by a new journal).
3. Date: `reversalDate` or the company setting `accounts.reversal.default-date` (`original` = original journal date, `today`); its period must be Open (fresh `PeriodService`) → 400 `period.not_open` (the UI then asks for another date).
4. Create the reversal journal: type `Reversal`, lines copied with debit ↔ credit swapped, same accounts and branches, narration default "Reversal of {number}", `reversal_of_journal_id`; inserted as `Draft` with its lines (the `journal_lines` trigger accepts lines only for drafts), then set to `Approved` – no separate approval: the right to reverse is the `accounts.journal.reverse` permission.
5. Post it with the §1.2 routine (steps 5–9) **in the same transaction**: number from the `Reversal` sequence (`numbering.reversal.format`, default `RV-{FY}-{SEQ:6}`), GL entries, balances.
6. Original → `Reversed`, `reversed_by_journal_id`; status history for both; outbox `JournalPostedV1` (reversal) + `JournalReversedV1` + audit (`accounts.journal.reversed`).

#### Business Rules
- Both journals stay immutable; the pair is linked both ways.
- The original's period may be Closed – only the reversal date's period must be Open.
- A failure rolls back both journals and the number.

#### Table Design
None (uses §1.2 and §1.3 tables).

### 1.5 General Ledger and Trial Balance (operational, P2A-Q11)

#### Workflow / Process

**General ledger** `GET /api/v1/accounts/ledger?accountId=&from=&to=&unitId=` (`accounts.ledger.view`):
- Opening balance = Σ (base debit − base credit) before `from` (whole periods from `account_balances`, the partial period from `gl_entries`).
- Lines (paged, ordered by posting date, journal number, line no): date, journal number, journal type, description, branch, debit, credit, **running balance** (window function, continues across pages).
- Closing balance; totals of the range.
- Balances are shown on the account's normal side (`1 250.00 Dr`).
- `GET /api/v1/accounts/ledger/export` (`accounts.ledger.export`).

**Trial balance** `GET /api/v1/accounts/trial-balance?asOf=|periodId=&unitId=&level=&includeZero=` (`accounts.trial-balance.view`):
- `asOf` mode: closing balance per account up to and including the date, in a Debit or Credit column.
- `periodId` mode: opening (before the period), period debit, period credit, closing.
- `level`: `account` (default) or `group:{depth}` – accounts rolled up to their group at that depth using `AccountLookup.GetChart` (cached `Chart:CacheSeconds`, evicted by the chart events).
- Rows ordered by type, then code; totals row; `balanced` = (Σ Dr = Σ Cr).
- Balances are cumulative from the first posting for every account in 2A; from 2B the year-end close moves P&L into retained earnings.
- `GET /api/v1/accounts/trial-balance/export` (`accounts.trial-balance.export`); `GET /api/v1/accounts/trial-balance/verify` (`accounts.trial-balance.view`) compares `account_balances` with Σ `gl_entries` per account and period.

#### Business Rules
- Data scopes apply (GL rows and balances are `IUnitScoped`): branch-scoped users see their branches only. A journal can have lines in several branches, so **a branch-filtered trial balance may not balance**; the screen then shows a note instead of an error. The company-level trial balance always balances (X6); an unbalanced company TB is logged as an error and shown with a warning.
- Account codes and names come from `AccountLookup` (D4: no local replica of the chart); inactive accounts with balances are shown.
- Reporting projections and financial statements replace these queries in Phase 3.

#### Table Design
None (reads §1.3 tables).

### 1.6 API summary, events, permissions, user interface

#### Workflow / Process

| Method and path | Permission |
|---|---|
| `POST /api/v1/accounts/journals/{id}/post` | `accounts.journal.post` |
| `POST /api/v1/accounts/journals/{id}/reverse` | `accounts.journal.reverse` |
| `GET /api/v1/accounts/journals/{id}/gl-entries` | `accounts.journal.view` |
| `GET /api/v1/accounts/ledger`, `/ledger/export` | `accounts.ledger.view` / `accounts.ledger.export` |
| `GET /api/v1/accounts/trial-balance`, `/export`, `/verify` | `accounts.trial-balance.view` / `accounts.trial-balance.export` / `accounts.trial-balance.view` |

| Event | Payload (besides standard metadata) |
|---|---|
| `JournalPostedV1` | `JournalId`, `Number`, `JournalType`, `JournalDate`, `PeriodId`, `YearId`, `UnitId`, `CurrencyCode`, `BaseTotal`, `LedgerAccountIds[]`, `ReversalOfJournalId`, `SourceModule`, `SourceDocumentType`, `SourceDocumentId` |
| `JournalReversedV1` | `JournalId`, `Number`, `ReversalJournalId`, `ReversalNumber`, `ReversalDate` |

| Setting | Type | Default | Scope |
|---|---|---|---|
| `numbering.reversal.format` (new, registered by the Engine) | NumberingFormat | `RV-{FY}-{SEQ:6}` | Organisation |
| `accounts.reversal.default-date` | Enum (`original`, `today`) | `original` | Organisation |

| Permission | Use |
|---|---|
| `accounts.journal.post` | Post approved journals |
| `accounts.journal.reverse` | Reverse posted journals |
| `accounts.ledger.view`, `accounts.ledger.export` | General ledger |
| `accounts.trial-balance.view`, `accounts.trial-balance.export` | Trial balance, verify |

UI:
- Journal page (C9): **Post** on Approved journals (confirm dialog: date, period, "the number is assigned now"); **Reverse** on Posted journals (dialog: date with the default from the setting, narration); posted view with number, GL lines, links original ↔ reversal, approval trail.
- **Accounts → General ledger** (`/accounts/ledger`): account picker (code / name search, inactive included), date range (default: current open period), branch; table with an opening row, lines, running balance, closing row; click a journal number → journal page; export Excel / CSV / PDF (`createPdf`, export key `accounts.ledger`, landscape by default via `exports.accounts.ledger`).
- **Accounts → Trial balance** (`/accounts/trial-balance`): mode (as of date / period), level (accounts / group depth), branch, include zero rows; Dr / Cr columns (and opening / movement / closing in period mode), totals row with a balanced tag; click an account → general ledger for the same range; export (export key `accounts.trial-balance`).
- Help content: `generalLedgerHelp.ts` for `/accounts/ledger` and `trialBalanceHelp.ts` for `/accounts/trial-balance` (sources, running balance, branch-view note, cumulative balances until year-end close in 2B); `journalsHelp.ts` gains Post / Reverse and numbering.

#### Business Rules
- Audit category `Transaction`: `accounts.journal.posted`, `accounts.journal.reversed`; SoD violations at posting also as `Security`.
- The UI never computes balances; it shows the API's figures.

#### Table Design
None.

---

## 2. Acceptance criteria
- Draft → Approved → Post gives number `JV-FY2026-000001`, GL rows equal to the lines, balances updated, `JournalPostedV1`, audit, and the company's base currency locked.
- Two parallel posts of the same journal → one posting, both responses carry the same number; a repeat after success returns the stored result (X8). Same for reverse.
- Post with the period soft-closed after approval → 400 `period.not_open`, no number consumed: the next successful posting gets the next number (X7); with Accounting Configuration stopped → 503 and nothing changes.
- 50 parallel postings in one company and year produce 50 consecutive numbers without gaps or duplicates; a forced failure in the middle leaves no gap (X7).
- The initiator posting a journal that needed independent approval → 403 (X2).
- As `nexora_engine_app`: `UPDATE` / `DELETE` / `TRUNCATE` on `gl_entries` → permission denied; as the owner → trigger error; updating lines of a posted journal → trigger error (X5).
- Reverse creates `RV-FY2026-000001` with swapped amounts, the original becomes Reversed; reversing it again or reversing the reversal → 409.
- Company trial balance Σ Dr = Σ Cr and equals Σ `gl_entries`; `/verify` reports no differences after a series of postings and reversals (X6).
- Ledger opening + Σ lines = closing, running balance correct across pages; group-level trial balance equals the sum of its accounts.
- Branch-scoped users see only their branches' GL rows in ledger and trial balance (X9); every post / reverse is audited (X10).

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Number allocation, GL insert, balance update, status change, outbox and audit are one transaction – never split them
- Never update or delete GL rows, never bypass the runtime role or the triggers, never compute numbers outside the posting transaction
