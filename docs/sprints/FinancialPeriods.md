This file defines **Financial Years and Periods** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 2.2 Financial years and periods (frontend part of 2.7) |
| Service | Accounting Configuration (`nexora_acct_config`, schema `acctcfg`, 7151/7152); `PostingStatus` gRPC in the Accounting Engine |
| Status | Decisions accepted 2026-11-21 (P2A-Q4, Q5, Q14) · **awaiting review** |
| Depends on | `Phase2A_Overview.md`, `ChartOfAccounts.md` §1.1 (service, organisation projection), `JournalManagement.md` (pending journals) |
| Decisions | **D3**: years and periods live in Accounting Configuration; period close is two-step (SoftClosed → Closed) · D4: the Engine checks periods only through `PeriodService` gRPC |
| Requirements | `BaseWorkflow.md` §2.2 principle 3 (organisation and financial period), "Financial period management"; plan WP 2.2, §7.5 |

---

## 1. Financial Years and Periods

### 1.1 Financial years (P2A-Q4)
A financial year is twelve consecutive calendar months per company, starting in any month.

#### Key Entities
- **FinancialYear**: code, start and end date, year status, its twelve periods.

#### Workflow / Process
1. `POST /api/v1/accounts/years { code, startDate }` (`accounts.year.create`): the service derives `end_date` (start + 12 months − 1 day) and creates periods 1–12 (one per calendar month, name from the month, e.g. "Jan 2026").
2. Period 1 is created **Open**, periods 2–12 **Future** (P2A-Q5).
3. `FinancialYearCreatedV1` + audit (`accounts.year.created`) in the same transaction.

#### Business Rules
- `start_date` must be the first day of a month.
- Years of one company are contiguous and never overlap: the first year may start in any month; every later year starts the day after the latest year's end → otherwise 400 `year.not_contiguous`. Creating a year before the first year is not allowed in 2A (opening balances are 2B).
- `code` (e.g. `FY2026`; the UI suggests `FY{end year}`): §4.1 code rules, unique per company ignoring case. Used by the `{FY}` numbering token.
- Year `status`: `Open` / `Closed`. Year-end close (P&L to retained earnings, `Closed`) is Phase 2B; in 2A every year stays `Open`.
- No delete; a year with no journals still cannot be deleted in 2A (keeps numbering and audit simple).

#### Table Design

TableName :financial_years

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| code | Year code (as typed) | varchar(30) | Yes | | |
| start_date | First day | date | Yes | | |
| end_date | Last day | date | Yes | | |
| status | `Open` / `Closed` | varchar(30) | Yes | `Open` | |

Indexes: `ux_financial_years_code_ci` unique (`organization_id`, `lower(code)`), unique (`organization_id`, `start_date`), exclusion constraint on (`organization_id`, `daterange(start_date, end_date, '[]')`) with `&&` (no overlap; `btree_gist`).

### 1.2 Financial periods and transitions (P2A-Q5)

#### Key Entities
- **FinancialPeriod**: number 1–12, name, date range, status, status history.

#### Workflow / Process

```
Future ──open──▶ Open ──soft-close──▶ SoftClosed ──close (nothing pending)──▶ Closed
                  ▲                       │                                    │
                  └──────── open ─────────┘                                    │
                  └──────────────────────── reopen (reason) ───────────────────┘
```

| Action | From → To | Permission | Endpoint |
|---|---|---|---|
| Open | Future → Open; SoftClosed → Open (undo a soft close) | `accounts.period.open` | `POST /api/v1/accounts/periods/{id}/open` |
| Soft-close | Open → SoftClosed | `accounts.period.close` | `POST /…/{id}/soft-close` |
| Close | SoftClosed → Closed | `accounts.period.close` | `POST /…/{id}/close` (§1.3) |
| Re-open | Closed → Open | `accounts.period.reopen` | `POST /…/{id}/reopen { reason }` |

Every transition: row version check, a `financial_period_status_history` row, `FinancialPeriodStatusChangedV1` and audit (`accounts.period.<action>`, previous/new status, reason) in one transaction.

#### Business Rules
- Several periods may be Open at the same time (e.g. the closing month and the new month).
- **Order:** a period can be Closed only when every earlier period of the company (all years) is Closed → 409 `period.earlier_not_closed`; a period can be re-opened only when no later period is Closed → 409 `period.later_closed`.
- A Future period of the next year can be opened before the current year ends.
- Re-open needs a reason (5–500 characters); the audit record (category `Configuration`, action `accounts.period.reopened`) carries the reason.
- Postings are accepted **only** into Open periods (checked by the Engine at submit and immediately before the posting commit; drafts may carry any date, `JournalManagement.md` §1.3, `PostingEngine.md` §1.2).
- One period per date per company (guaranteed by the year rules).

#### Table Design

TableName :financial_periods

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| year_id | Financial year | uuid | Yes | | financial_years |
| number | 1–12 | smallint | Yes | | |
| name | Display name, e.g. `Jan 2026` | varchar(50) | Yes | | |
| start_date | First day | date | Yes | | |
| end_date | Last day | date | Yes | | |
| status | `Future` / `Open` / `SoftClosed` / `Closed` | varchar(30) | Yes | `Future` | |
| status_changed_at | Last transition | timestamptz | Yes | | |
| status_changed_by | User of the last transition | varchar(100) | Yes | | |

Indexes: unique (`year_id`, `number`), (`organization_id`, `start_date`, `end_date`), (`organization_id`, `status`).

TableName :financial_period_status_history

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| period_id | Period | uuid | Yes | | financial_periods |
| from_status | Previous status | varchar(30) | Yes | | |
| to_status | New status | varchar(30) | Yes | | |
| reason | Re-open reason (required for re-open) | varchar(500) | No | | |
| changed_at, changed_by | When / who | timestamptz, varchar(100) | Yes | | |

Append-only (no update/delete by the service).

### 1.3 Two-step close and pending check (D3; finished in C7)

#### Workflow / Process
1. **Soft-close**: status SoftClosed is committed and published; from now on the Engine's period check rejects submits and postings for dates in the period (`period.not_open`).
2. **Close**: Accounting Configuration calls the Engine `PostingStatus.GetPendingForPeriod(org, periodId)`.
3. If any journal dated in the period is Submitted, Under approval or Approved → 409 `period.pending_journals` with the counts per status (the UI links to the journal list filtered on the period). Users then resolve those journals: approvers decide, initiators withdraw, Approved journals are cancelled (allowed in any period status) or posted – posting needs the period Open again, so the usual path is: open → post → soft-close → close.
4. If nothing is pending → status Closed → `FinancialPeriodStatusChangedV1` + audit.
5. Engine unavailable → 503 `dependency_unavailable`, period stays SoftClosed.

#### Business Rules
- Until C7 (Engine and `PostingStatus` exist) the Close action returns 409 `period.close_unavailable`; soft-close and open work from C3.
- The pending check runs again inside the close transaction's critical section: the period row is locked (`FOR UPDATE`) while the gRPC result is evaluated, so two closes cannot interleave. The Engine's re-check before commit (PostingEngine §1.2) covers a posting racing a soft-close.
- From 2B, `GetPendingForPeriod` also counts unprocessed accounting events.

gRPC `Protos/accounts/v1/posting_status.proto` (provided by the Engine):

| Method | Request → Response |
|---|---|
| `PostingStatus.GetPendingForPeriod` | org id, period id → submitted, under_approval, approved counts |
| `PostingStatus.GetAccountActivity` | org id, account id → has_postings, balance_is_zero, pending_journal_count (used by `ChartOfAccounts.md` §1.4) |

#### Table Design
None (Engine data).

### 1.4 PeriodService gRPC, REST API, events, permissions

#### Workflow / Process

gRPC `Protos/accounts/v1/period_service.proto` (provided):

| Method | Request → Response | Use |
|---|---|---|
| `PeriodService.GetPeriodForDate` | org id, date → found, period id, year id, year code, period number, status | Engine at submit / post |
| `PeriodService.GetPeriod` | period id → same fields | Engine for known periods |
| `PeriodService.ListPeriods` | org id, from, to → periods in the range | Engine for trial balance as-of and ledger opening balances |

The Engine caches period answers for 30 seconds **except** the check immediately before the posting commit, which always calls the service (D3). Cache entries are evicted on `FinancialPeriodStatusChangedV1`.

REST:

| Method and path | Permission | Notes |
|---|---|---|
| `GET /api/v1/accounts/years` | `accounts.year.view` | Years of the company with period counts per status |
| `POST /api/v1/accounts/years` | `accounts.year.create` | §1.1 |
| `GET /api/v1/accounts/years/{id}/periods` | `accounts.year.view` | Twelve periods with status and last change |
| `GET /api/v1/accounts/periods/{id}/history` | `accounts.year.view` | Status history; `changedByName` next to `changedBy` (the period list and the action result carry `statusChangedByName`; user names as in `JournalManagement.md`) |
| `GET /api/v1/accounts/periods/current` | `accounts.year.view` | Open periods of the company in date order (used by the journal form) |
| `GET /api/v1/accounts/periods/for-date?date=` | `accounts.year.view` | Period of a date with its status (journal form shows it next to the date); 404 when no year covers the date (added in C3) |
| `POST /api/v1/accounts/periods/{id}/open|soft-close|close|reopen` | §1.2 | Row version in the body |

| Event | Payload (besides standard metadata) |
|---|---|
| `FinancialYearCreatedV1` | `YearId`, `Code`, `StartDate`, `EndDate` |
| `FinancialPeriodStatusChangedV1` | `PeriodId`, `YearId`, `Number`, `StartDate`, `EndDate`, `FromStatus`, `ToStatus`, `Reason` |

#### Business Rules
- Audit category `Configuration`; actions `accounts.year.created`, `accounts.period.opened|soft-closed|closed|reopened`.

| Permission | Use |
|---|---|
| `accounts.year.view` | Years, periods, history |
| `accounts.year.create` | Create a year |
| `accounts.period.open` | Open a Future period, undo a soft close |
| `accounts.period.close` | Soft-close and close |
| `accounts.period.reopen` | Re-open a closed period |

#### Table Design
None.

### 1.5 User interface (`/accounts/periods`)

#### Workflow / Process
- Menu **Accounts → Years and periods**.
- Year selector (latest first) with **Create year** (code, start month/year; the first year allows any month, later years show the fixed start date).
- Period table: number, name, dates, status tag (Future grey, Open green, SoftClosed orange, Closed red), last change, actions per status and permission: Open, Soft-close, Close, Re-open (reason dialog), History (drawer).
- Close showing pending journals: a message with counts per status and a link to `/accounts/journals?periodId=…&status=pending`.
- Export of the period list (PDF through `createPdf`, export key `accounts.periods`).
- Help content `domains/help/content/financialPeriodsHelp.ts` for `/accounts/periods`: years and periods, the four statuses, why close is two-step, the order rule, re-opening and its audit.

#### Business Rules
- Buttons follow effective permissions; disabled actions show why (tooltip).

#### Table Design
None.

---

## 2. Acceptance criteria
- Creating `FY2026` from 2026-01-01 creates 12 periods, Jan Open and Feb–Dec Future; a year starting on the 15th → 400.
- A second year that does not start the day after the first ends → 400 `year.not_contiguous`; an overlapping year is rejected also by the database.
- Year codes `fy2027` and `FY2027` in one company → 409.
- Transitions follow the diagram; any other transition → 409 `period.invalid_transition`.
- Closing March while February is not Closed → 409; re-opening February while March is Closed → 409.
- With a Submitted journal dated in the period, Close → 409 `period.pending_journals` with counts; after it is posted (period re-opened, posted, soft-closed) Close succeeds.
- After soft-close, submitting or posting a journal dated in the period → 400 `period.not_open` (saving a draft still works).
- With the Engine stopped, Close → 503 and the period stays SoftClosed.
- Re-open without a reason → 400; with a reason it is audited and published.
- `PeriodService.GetPeriodForDate` returns the right period and status; for a date without a year → `found = false`.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- The Engine never stores period status as truth; it asks `PeriodService` (D3/D4) and re-checks right before the posting commit
- Never hardcode a calendar or fiscal start month; years come from data
