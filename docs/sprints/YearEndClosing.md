This file defines **Year-End Closing** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 2B – C9 (close checklist, close saga, closing journal, opening snapshot, re-open; API and Years and periods UI) |
| Services | Accounting Configuration (year status, checklist, saga); Accounting Engine (closing journal, snapshot); App |
| Depends on | `Phase2B_Overview.md` §3.1, §4, `FinancialPeriods.md` (periods, two-step close), `PostingEngine.md` (posting, balances, reversal), `OpeningBalances.md` §1.1 (flags), `AccountingEventMapping.md` §1.5 (exceptions block a close) |
| Decisions | P2B-Q11 (preconditions, closing journal per branch, re-open reverses it), P2B-Q12 (no carry-forward journal, snapshot) |

---

## 1. Year-End Closing

### 1.1 Close checklist and preconditions (P2B-Q11)
#### Key Entities
- **Financial year** (changed): status `Open` → `Closing` → `Closed`; closing journal id, closed by / at, re-open reason.
- **Ledger account** flag `is_retained_earnings` (`OpeningBalances.md` §1.1 table): one per company, an active,
  posting-allowed **Equity** account without control kind.

#### Workflow / Process
1. `GET /api/v1/accounts/years/{id}/close-checklist` (`accounts.year.view`) returns each item with pass / fail and a
   message:
   - the year is `Open`;
   - periods 1–11 are `Closed` and period 12 is `SoftClosed`;
   - no pending journals in the year (`PostingStatus.GetPendingForPeriod` per period, including open posting exceptions);
   - the **next** financial year exists;
   - a Retained Earnings account is flagged;
   - every earlier year is `Closed`.
2. `POST /api/v1/accounts/years/{id}/close` (`accounts.year.close`, row version) re-checks all items (409
   `year.close_precondition` with the failing items), sets the year `Closing` (audit `Configuration`,
   `accounts.year.close-requested`) and sends `YearCloseRequestedV1` (outbox, same transaction).

#### Business Rules
- While a year is `Closing`, its periods cannot change status (409 `year.closing_in_progress`) and only the Closing
  journal may post into its SoftClosed last period.
- The flag `is_retained_earnings` cannot be removed while a year close is in progress or after a closed year used it.

#### Table Design

TableName :financial_years (changed, Accounting Configuration)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| status | `Open` / `Closing` / `Closed` (check extended) | varchar(30) | Yes | Open | |
| closing_journal_id | Engine closing journal (null when nothing had to be closed) | uuid | No | | journal (logical) |
| close_requested_at, close_requested_by | Saga start | timestamptz, varchar(100) | No | | |
| closed_at, closed_by | Completion | timestamptz, varchar(100) | No | | |
| reopen_reason | Last re-open reason | varchar(500) | No | | |

### 1.2 Closing journal (saga with the Engine)
`YearCloseRequestedV1` carries everything the Engine needs, so the consumer makes **no gRPC calls** (independent of
P2B-Q17): close request id, organization id, year id and code, year start / end dates, period ids of the year, last
period id, Retained Earnings account id, the ids of every **income / expense** ledger account of the company (active or
not), requested by.

#### Workflow / Process
1. The Engine consumer (idempotent by close request id) reads `account_balances` of the year's periods for the listed
   income / expense accounts, per account and branch (organization unit).
2. It builds one **Closing** journal dated on the year's last day in the last period: for each account and branch with a
   non-zero year balance, a line with the opposite amount; per branch one line on the Retained Earnings account with the
   net (profit → credit, loss → debit). Lines with zero amounts are skipped.
3. It posts the journal at once (status Posted, number from the `Closing` sequence, `CL-…`), as the system actor
   `system:year-close`, in one transaction with the snapshot (§1.3) and the outcome row; the posting into the SoftClosed
   last period is allowed only for type `Closing` (and its reversal, §1.4).
4. It publishes `YearClosingPostedV1 { closeRequestId, yearId, journalId?, journalNumber?, netResult }`.
   If every income / expense balance is zero, no journal is posted and `journalId` is null.
5. Accounting Configuration consumes it: last period → `Closed`, year → `Closed`, `closing_journal_id`, closed at / by;
   `FinancialYearStatusChangedV1`; audit `accounts.year.closed` (net result, journal number).
6. Business failure in the Engine (e.g. Retained Earnings account unusable) → `YearClosingFailedV1 { closeRequestId,
   reasonCode, message }` → the year goes back to `Open` (audit `accounts.year.close-failed`); transient failures retry.

#### Business Rules
- After the close, income / expense accounts have a **zero year balance** per branch and the Retained Earnings account
  carries the result (exit X3).
- The closing journal is visible in the journal list (type filter), the general ledger and the trial balance; it cannot
  be edited, cancelled or reversed by hand (only through re-open, §1.4).

### 1.3 Opening of the next year (P2B-Q12)
Balances are cumulative per period, so the next year automatically opens with the balance-sheet balances and income /
expense accounts restart at zero after the closing journal. No carry-forward journal is posted.

#### Workflow / Process
1. In the closing transaction the Engine writes a `year_opening_balances` snapshot for the **next** year: for every
   ledger account and branch with a non-zero cumulative balance at the closed year's end date that is **not** in the
   income / expense list, its debit / credit balance.
2. `GET /api/v1/accounts/trial-balance/opening-check?yearId=` (`accounts.trial-balance.view`) compares the snapshot with
   the trial balance as of the day before the next year starts (must match – exit X3).

#### Table Design

TableName :year_opening_balances (Engine)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| year_id | Year that opens with these balances | uuid | Yes | | year (logical) |
| closed_year_id | Year whose close wrote them | uuid | Yes | | year (logical) |
| ledger_account_id | Account | uuid | Yes | | ledger account (logical) |
| organization_unit_id | Branch (or the company id) | uuid | Yes | | |
| debit, credit | Opening balance (one side) | numeric(19,4) | Yes | 0 | |
| superseded_at | Set when the closed year is re-opened | timestamptz | No | | |
| created_at, created_by | Creation pair | | | | |

### 1.4 Re-open a closed year
#### Workflow / Process
1. `POST /api/v1/accounts/years/{id}/reopen { reason, rowVersion }` (`accounts.year.reopen`): allowed only for the
   **latest** closed year whose next year is not closed (409 `year.reopen_not_latest`); reason required (≥ 10
   characters).
2. Accounting Configuration sets the year `Closing` (re-open in progress), the last period back to `SoftClosed`, and
   sends `YearReopenRequestedV1 { reopenRequestId, yearId, closingJournalId }`.
3. The Engine reverses the closing journal (Phase 2A reversal, type `Reversal`, dated on the year's last day, allowed
   into the SoftClosed last period because it reverses a Closing journal), marks the snapshot rows `superseded_at`, and
   publishes `YearReopenedV1 { reopenRequestId, yearId, reversalJournalId? }`.
4. Accounting Configuration sets the year `Open` (periods keep their statuses: 1–11 Closed, 12 SoftClosed); audit
   `accounts.year.reopened` with the reason.

#### Business Rules
- Re-opening never deletes GL rows; the reversal keeps the audit trail complete.
- A re-opened year is closed again through §1.1–§1.3 (new closing journal, new snapshot).

### 1.5 User interface (C9)
#### Workflow / Process
- `/accounts/periods` **Years and periods** (changed): per year a **Close year** action opening the checklist dialog
  (items with pass / fail and links: periods, pending journals, posting exceptions, chart of accounts for the flag),
  **Close** enabled when all pass; status tag `Closing…` while the saga runs (the list refreshes until it finishes);
  **Re-open year** (reason dialog) on the latest closed year; the closing journal number links to the journal.
- Chart of accounts: switch **Retained earnings** on the account form (`accounts.coa.edit`).
- Help content updated in `financialPeriodsHelp.ts`.

## 2. Acceptance criteria
- The checklist lists failing items; closing with an open period 11 or without a next year → 409.
- After the close, every income / expense account has a zero year balance per branch, Retained Earnings holds the net
  result, the closing journal number is `CL-FY2026-000001` (default format), the year is `Closed`, and the next year's opening check
  matches the snapshot (X3); the trial balance balances.
- During `Closing` period changes are refused; a failed close returns the year to `Open`.
- Re-opening reverses the closing journal, supersedes the snapshot and leaves the year `Open`; closing again works.
- Close request, close, failure and re-open are audited (X10); only holders of `accounts.year.close` /
  `accounts.year.reopen` can call them (X9).

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode the Retained Earnings account; always use the flagged account sent in `YearCloseRequestedV1`
