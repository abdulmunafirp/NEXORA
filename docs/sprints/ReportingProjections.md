This file defines **Reporting Projections** (the Reporting service's read store, the Engine ledger feed, rebuild and reconciliation) requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoints | 3 – C1 (service, reference projections, Engine feed), C2 (ledger projections, rebuild, reconciliation, freshness, status screen) |
| Services | Reporting (new, 7181 / 7182, `nexora_reporting` / `reporting`); Accounting Engine (events, `LedgerFeed` gRPC); Accounting Configuration (additive `AccountLookup` fields); Identity (service client `nexora-reporting`); Gateway; App (status screen) |
| Depends on | `Phase3_Overview.md` §3–§4, `PostingEngine.md`, `ReceivablesPayables.md`, `ChartOfAccounts.md`, `FinancialPeriods.md`, `Phase2B_Overview.md` §6.1 (P2B-Q17 service identity) |
| Decisions | D5 (separate PostgreSQL reporting store), D4 (gRPC between services), P3-Q1 (GL rows in events + feed), P3-Q2 (eventual, `dataAsOf`), P3-Q3 (rebuild per company, swap), P3-Q19 (ports) · BaseWorkflow §2.3 ("retrieve information … without directly accessing another microservice's internal database") |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Reporting read store

### 1.1 Reporting service and reference projections (C1)
A new service cloned from the Sample template that keeps denormalised copies of the data reports need. It never reads
another service's database; it learns from events and, where events are not enough, from gRPC calls with its own
service token.

#### Key Entities
- **Reporting company**: a company (financial entity) the store knows, with its load status (`NotLoaded`, `Loading`,
  `Live`, `Rebuilding`, `Faulted`), last applied event time and last reconciliation result.
- **Organisation unit**: id, parent, company id, type, code, name, base currency, path, active (same shape as the
  Accounting projections).
- **Chart**: statement classifications (reference), account groups, ledger accounts with type, normal balance,
  classification, **cash-flow category**, control kind, contra, posting-allowed and the Phase 2B flags.
- **Calendar**: financial years (code, dates, status) and periods (number, name, dates, status).
- **Party**: id, company, type, code, name, category, active.

#### Workflow / Process
1. Start-up: migrations, seed (statement classifications), permission and setting catalogues registered (§1.7).
2. Message handlers **never call other services**: when an event lacks facts (account created without the contra flag,
   account or party changed in a field the event does not carry, group without path, new year or period without names)
   the handler stores what it has and records a **sync request** on the company row (`chart_sync_requested_at`,
   `calendar_sync_requested_at`, `party_sync_requested_at`). The **sync worker** (hosted service, every
   `Reporting:SyncIntervalSeconds`) serves loads and sync requests with the service token, one company at a time under
   `FOR UPDATE SKIP LOCKED`; requests raised while a read runs stay pending.
   *C2 follow-up X13 (2026-11-26):* a request keeps the **latest** request time (it was the oldest; a request raised
   while a re-read ran was absorbed by an older pending one and then cleared, although the re-read had read the source
   before the change – silently lost). The handler's update of the request waits for the worker's row lock and is
   written after the worker commits, so the request stays pending for the next re-read. An event **rejected as
   outdated** by a row (newest-wins; event times come from the source's clock, re-read stamps from Reporting's) requests
   the matching re-read (chart, calendar or parties), so the row converges on the source; organisation events have no
   re-read and are skipped as before. Development-only test seam `Reporting:Testing:SyncPauseSeconds` (0; refused outside
   Development) pauses a live company's re-read after it has read the source, holding the row lock (RS-02). Root cause of
   the 126 chart events dead-lettered on 2026-11-26 09:00–10:00: the C1 company row had an `xmin` row version, parallel
   chart consumers updating the request column conflicted and exhausted their retries; C2 D7 removed the row version
   (no conflict since); the events were replayed through the dead-letter endpoint and processed.
   *X13 Plan 2 (2026-11-26) – one lock order:* a reference event of a company starts its transaction by registering the
   company (insert if missing) and locking its row (`SELECT … FOR UPDATE`, waiting) **before** it touches a reference
   row; the sync worker also locks the company row first (`FOR UPDATE SKIP LOCKED`) and then writes reference rows. With
   one order, an event and a running re-read can no longer deadlock (formerly: event held the reference row and waited
   for the company row, worker held the company row and waited for the reference row). Events of one company are
   applied one after another; companies stay parallel. Ledger consumers (advisory lock → ledger rows → company row) and
   the rebuild swap are unchanged – they never lock reference rows.
3. **Organisation units** follow the Engine pattern: `OrganizationCreatedV1` / `UpdatedV1` / `StatusChangedV1`
   consumers; a unit the store does not know yet is read on demand through `OrganizationService` during a **user**
   request (user token). Consumers skip unknown units.
   *X13 Plan 3 (2026-11-26) – organisation re-sync:* the company row has `organization_sync_requested_at`; the sync worker
   re-reads the company unit and its subtree (`GetOrganization` + `GetDescendants`, inactive included) with the
   Reporting **service token** (Identity client permission `admin.organization.view`; User Administration's
   `OrganizationService` accepts service tokens for these two reads only – `IsUserAssigned` stays user-only). The initial
   load also reads the subtree. An organisation event rejected as outdated, or a new unit whose path is unknown (parent
   not projected), requests the re-read of the unit's company (nearest financial-entity ancestor by parent id). The
   handler locks that company row first (Plan 2 order). The reconciliation also compares the subtree (parent, type, code,
   name, financial entity, currency, path, active) and requests the re-read on drift; User Administration down → the
   re-read stays pending (retried), a reconciliation fails without claiming drift.
4. **Chart:** `LedgerAccountCreatedV1` inserts the account with the facts it carries (no contra flag, no Phase 2B flags)
   and requests a chart sync. `LedgerAccountUpdatedV1` carries only code, name and `ChangedFields`: the consumer applies
   code / name and, when another field changed (`description` excepted), requests a chart sync (the worker re-reads the
   chart with `AccountLookup.GetChart`). `LedgerAccountStatusChangedV1` sets active; `AccountGroupChangedV1` upserts
   the group (path and depth come with the chart sync).
5. **Calendar:** `FinancialYearCreatedV1`, `FinancialYearStatusChangedV1`, `FinancialPeriodStatusChangedV1`; a new year
   or a period the store does not know requests a calendar sync (`PeriodService.ListPeriods`, all dates; a year's dates
   are the span of its periods, its status comes from events).
6. **Parties:** `PartyCreatedV1` / `UpdatedV1` / `StatusChangedV1`; a changed `partyType` or `category` requests a
   party sync (`LedgerFeed.GetParties`).
7. **Company load (backfill)** – the first event or the first report request for a company the store does not know
   starts a background load: status `Loading` → `AccountLookup.GetChart` (groups, accounts, classifications),
   `PeriodService.ListPeriods` (all years), `LedgerFeed.GetParties`, `LedgerFeed.GetEntries`, `LedgerFeed.GetOpenItems`
   (C2) → status `Live`. Report requests during the load answer **503** (C3; the error code is an open question – the
   global handler maps every 503 to `dependency_unavailable`, a separate `reporting.not_ready` code needs a building-block change).
8. Every upsert keeps the newest data: an event older than the row's `last_event_at` is ignored; a backfill row is
   stamped with the load start time, so events that arrive during the load win.

#### Business Rules
- Reporting never writes to another service and never changes accounting data.
- All consumers are idempotent (Wolverine inbox + the BuildingBlocks processed-event store) and safe to run during a
  load or rebuild.
- gRPC calls use the Reporting service token (P2B-Q17) with deadlines and retries; an outage leaves the company
  `Loading` and the load resumes on the next attempt (`Reporting:LoadRetrySeconds`, 30). Nothing half-loaded is
  served: reports answer only for `Live` companies.
- Organisation, chart, calendar and party rows are company-level (no data-scope filter); branch scope applies to the
  ledger tables (§1.3).

#### Table Design

TableName :reporting_companies

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Company (PK) | uuid | Yes | | organizations |
| status | `NotLoaded`, `Loading`, `Live`, `Rebuilding`, `Faulted` | varchar(20) | Yes | `NotLoaded` | |
| load_started_at | Current / last load start (backfill stamp) | timestamptz | No | | |
| loaded_at | Last successful load or rebuild | timestamptz | No | | |
| last_event_at | `OccurredAt` of the newest applied ledger event | timestamptz | No | | |
| last_reconciled_at | Last reconciliation run | timestamptz | No | | |
| reconciliation_status | `NotRun`, `Matched`, `Drift` | varchar(20) | Yes | `NotRun` | |
| fault_message | Last load / rebuild failure (no sensitive data) | varchar(1000) | No | | |
| chart_sync_requested_at, calendar_sync_requested_at, party_sync_requested_at, organization_sync_requested_at (X13 Plan 3) | Pending sync requests (null = none) | timestamptz | No | | |
| next_attempt_at | Earliest retry after a failed load or sync | timestamptz | No | | |
| ledger_line_count, last_posted_at | C2: ledger counter and newest applied posting (`dataAsOf`) – atomic SQL only | bigint, timestamptz | Yes / No | 0 | |
| engine_line_count, engine_last_posted_at, engine_checked_at, pending_since | C2: freshness probe (D1) | bigint, timestamptz | No | | |

*C2 D7:* the company row has no optimistic row version any more – the counters change with every posting (atomic SQL),
status changes happen under the sync worker's row lock and EF writes only changed columns.
| row_version | Concurrency (`xmin`) | xid | Yes | | |

TableName :organizations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Unit id from User Administration (PK) | uuid | Yes | | |
| parent_id | Parent unit | uuid | No | | organizations |
| type_code | Unit type | varchar(50) | Yes | | |
| code | Unit code | varchar(50) | Yes | | |
| name | Unit name | varchar(200) | Yes | | |
| is_financial_entity | Company flag | boolean | Yes | false | |
| base_currency_code | Company base currency | char(3) | No | | |
| path | `/id/id/` path for hierarchy filters | varchar(2000) | Yes | | |
| active | Active flag | boolean | Yes | true | |
| last_event_at | Newest applied change | timestamptz | Yes | | |

TableName :statement_classifications (seeded, matches Accounting Configuration)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| code | `CURRENT_ASSET` … `TAX_EXPENSE` (PK) | varchar(50) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| account_type_code | `ASSET`, `LIABILITY`, `EQUITY`, `INCOME`, `EXPENSE` | varchar(20) | Yes | | |
| statement | `BS` / `PL` | varchar(2) | Yes | | |
| sort_order | Default order | integer | Yes | | |

TableName :account_groups

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Group id from Accounting Configuration (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | reporting_companies |
| parent_id | Parent group | uuid | No | | account_groups |
| code, name | Code and name | varchar(50), varchar(200) | Yes | | |
| account_type_code | Type | varchar(20) | Yes | | |
| path, depth | Hierarchy | varchar(2000), integer | Yes | | |
| active | Active flag | boolean | Yes | true | |
| last_event_at | Newest applied change | timestamptz | Yes | | |

TableName :accounts

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Ledger account id (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | reporting_companies |
| group_id | Group | uuid | Yes | | account_groups |
| code, name | Code and name | varchar(50), varchar(200) | Yes | | |
| account_type_code | Type | varchar(20) | Yes | | |
| normal_balance | `Debit` / `Credit` | varchar(10) | Yes | | |
| statement_classification_code | Classification | varchar(50) | Yes | | statement_classifications |
| cash_flow_category | `Operating`, `Investing`, `Financing`, `Cash`, `None` | varchar(20) | Yes | | |
| control_kind | `Cash`, `Bank`, `Receivable`, `Payable` | varchar(20) | No | | |
| is_contra, is_posting_allowed, is_opening_difference, is_retained_earnings | Flags | boolean | Yes | false | |
| active | Active flag | boolean | Yes | true | |
| last_event_at | Newest applied change | timestamptz | Yes | | |

TableName :financial_years / financial_periods

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Year / period id (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | reporting_companies |
| year_id (periods) | Owning year | uuid | Yes | | financial_years |
| code (years) / number, name (periods) | Identification | varchar(20) / integer, varchar(50) | Yes | | |
| start_date, end_date | Dates | date | Yes | | |
| status | Year: `Open`, `Closing`, `Closed`; period: `Future`, `Open`, `SoftClosed`, `Closed` | varchar(20) | Yes | | |
| last_event_at | Newest applied change | timestamptz | Yes | | |

TableName :parties

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Party id (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | reporting_companies |
| party_type | `Customer`, `Supplier`, `Both` | varchar(20) | Yes | | |
| code, name | Code and name | varchar(50), varchar(200) | Yes | | |
| category | Party category | varchar(100) | No | | |
| active | Active flag | boolean | Yes | true | |
| last_event_at | Newest applied change | timestamptz | Yes | | |

Tax ids are **not** projected (Phase 2B §4.7 – reports show none).

### 1.2 Engine ledger feed (C1)
The Engine tells Reporting about every posted GL row and every open-item change, through the outbox, and serves the
same data on request for backfill, rebuild and reconciliation.

#### Key Entities
- **`LedgerEntriesPostedV1`** (Engine → Reporting, outbox, in the posting transaction): `JournalId`, `JournalNumber`,
  `JournalType`, `JournalDate`, `PeriodId`, `YearId`, `HeaderUnitId`, `Narration`, `ReversalOfJournalId`,
  `SourceModule`, `SourceDocumentType`, `SourceDocumentId`, `PostedAt`, `PostedByUserId`, `ChunkIndex`, `ChunkCount`,
  `Lines[]` { `GlEntryId`, `LineNo`, `UnitId`, `LedgerAccountId`, `PartyId`, `DocumentRef`, `Description`,
  `BaseDebit`, `BaseCredit` }.
- **`OpenItemChangedV1`** (Engine → Reporting, outbox, in the transaction that changed the item): the open item's full
  state (`OpenItemId`, `PartyId`, `LedgerAccountId`, `UnitId`, `JournalId`, `JournalNumber`, `Kind`, `Side`,
  `DocumentRef`, `DocumentDate`, `DueDate`, `OriginalAmount`, `OpenAmount`, `Status`) and **`Version`**.
- **`LedgerFeed`** gRPC on the Engine (service token only, permission `accounts.ledger.feed`, organisation in the
  request, data scope off):
  - `GetEntries(organization_id, after_id, limit)` – GL rows with their journal header and line party / document
    fields, ordered by GL id (UUID v7), `limit` ≤ `Reporting:FeedPageSize` (5 000); reply `last_id`, `has_more`.
  - `GetOpenItems(organization_id, after_id, limit)` – open items with `version`, same paging.
  - `GetParties(organization_id)` – parties of the company (no tax id).
  - `GetBalances(organization_id, period_ids[])` – `account_balances` rows (account, unit, period, debit total,
    credit total); all periods when the list is empty.

#### Workflow / Process
1. Posting routine (`PostingRoutine.PostAsync`, the only place GL rows are created): after the GL rows, publish
   `LedgerEntriesPostedV1` split into chunks of `LedgerFeed:ChunkSize` (500) lines, next to `JournalPostedV1`.
   Every journal type uses it (General, Reversal, vouchers, Opening, Closing, Auto).
2. Open items: each change increments `change_version` (domain methods `Allocate`, `Release`, `MarkReversed`). The
   events are not published at each call site: the Engine's unit of work (`EngineUnitOfWork`) and the posting
   transaction's flush read the change tracker and publish the newest state of every added or modified open item in
   the same transaction (`OpenItemChangeFeed`), so no code path that touches open items can miss its event.
3. `JournalPostedV1` / `JournalReversedV1` are unchanged.

#### Business Rules
- GL rows stay append-only: **no column is added to `gl_entries`**; the feed pages by GL id (UUID v7 is time-ordered,
  and completeness never depends on order because Reporting de-duplicates by GL id).
- `open_items.change_version` starts at 1 and is the only extra column the open-item guard allows to change
  (with `open_amount`, `status`).
- `LedgerFeed` refuses user tokens (`PermissionDenied`) and service tokens without `accounts.ledger.feed`; every call is
  logged with the client id (Phase 2B pattern `InternalGrpcCall`).
- The events contain base-currency amounts, ids and codes only – no tax ids, no bank account numbers.

#### Table Design
Engine `open_items` (changed):

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| change_version | Incremented on every change; ordering key for Reporting | integer | Yes | 1 | |

### 1.3 Ledger projections (C2)
The ledger tables reports read: one row per GL row, balances per period, and open items.

#### Key Entities
- **Ledger line**: copy of a GL row with its journal header, party and document fields.
- **Period balance**: debit and credit totals per company, branch, account, period and **journal class**.
- **Open item**: latest state of an Engine open item.

#### Workflow / Process
1. `LedgerEntriesPostedV1` consumer: insert each line with `ON CONFLICT (gl_entry_id) DO NOTHING`; for the lines that
   were really inserted, add their amounts to `period_balances` – one transaction per message, so a repeated or
   re-chunked message never counts twice.
2. Journal class: `Opening` for journal type Opening, `Closing` for Closing (and its reversal, which carries
   `ReversalOfJournalId` of a Closing journal), `Regular` for everything else.
3. A line whose account or period the store does not know triggers the company's chart / calendar refresh (§1.1);
   the line is stored anyway (ids are enough) and becomes reportable once the reference row arrives.
4. `OpenItemChangedV1` consumer: upsert when `Version` is greater than the stored version (older or equal versions are
   ignored – out-of-order safe).
5. `reporting_companies.last_event_at` = the newest applied `OccurredAt`.

#### Business Rules
- `ledger_lines`, `period_balances` and `open_items` are written only by the consumers, the load and the rebuild.
- `period_balances` always equals the sum of `ledger_lines` per key (verified by the reconciliation, §1.5).
- Data scope: the three tables are unit-scoped (`IUnitScoped`, Phase 1 filter) – every report and export sees only the
  requester's branches.
- Amounts are base currency `numeric(19,4)`.

#### Table Design

TableName :ledger_lines

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| gl_entry_id | Engine GL row id (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | reporting_companies |
| organization_unit_id | Branch of the line (company id for company level) | uuid | Yes | | organizations |
| ledger_account_id | Account | uuid | Yes | | accounts (logical) |
| period_id, year_id | Period and year | uuid | Yes | | financial_periods (logical) |
| journal_id | Journal | uuid | Yes | | |
| journal_number | Posted number | varchar(50) | Yes | | |
| journal_type | Engine journal type | varchar(20) | Yes | | |
| journal_class | `Regular`, `Opening`, `Closing` | varchar(10) | Yes | | |
| posting_date | Journal date | date | Yes | | |
| line_no | Line number | integer | Yes | | |
| header_unit_id | Journal header branch | uuid | Yes | | |
| party_id | Party of the line | uuid | No | | parties (logical) |
| document_ref | Document reference | varchar(100) | No | | |
| description | Line description / narration | varchar(500) | Yes | | |
| debit, credit | Base amounts | numeric(19,4) | Yes | 0 | |
| reversal_of_journal_id | Reversed journal (reversals) | uuid | No | | |
| source_module, source_document_type, source_document_id | Source of automatic postings | varchar(50), varchar(50), varchar(100) | No | | |
| posted_at | Posting time | timestamptz | Yes | | |
| posted_by_user_id | Poster (system postings: empty) | uuid | No | | |

TableName :period_balances

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Company (PK part) | uuid | Yes | | reporting_companies |
| ledger_account_id | Account (PK part) | uuid | Yes | | |
| period_id | Period (PK part) | uuid | Yes | | |
| organization_unit_id | Branch (PK part) | uuid | Yes | | |
| journal_class | `Regular`, `Opening`, `Closing` (PK part) | varchar(10) | Yes | | |
| year_id | Year | uuid | Yes | | |
| debit_total, credit_total | Totals | numeric(19,4) | Yes | 0 | |

TableName :open_items

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Engine open-item id (PK) | uuid | Yes | | |
| organization_id, organization_unit_id | Company and branch | uuid | Yes | | |
| party_id | Party | uuid | Yes | | parties (logical) |
| ledger_account_id | Control account | uuid | Yes | | |
| journal_id, journal_number | Source journal | uuid, varchar(50) | Yes | | |
| kind | `Invoice`, `CreditNote`, `Advance`, `Opening` | varchar(20) | Yes | | |
| side | `Dr` / `Cr` | varchar(2) | Yes | | |
| document_ref | Document reference | varchar(100) | No | | |
| document_date, due_date | Dates | date | Yes | | |
| original_amount, open_amount | Amounts | numeric(19,4) | Yes | | |
| status | `Open`, `PartlyAllocated`, `Settled`, `Reversed` | varchar(20) | Yes | | |
| version | Engine `change_version` applied | integer | Yes | | |

### 1.4 Rebuild (C2)
Re-creates a company's ledger projections from the Engine without stopping reports.

#### Workflow / Process
*As built in C2 (D3: the same shadow-and-swap run serves the **initial ledger load** – kind `InitialLoad`, started by the
sync worker after the reference data – and the **manual rebuild** – kind `Manual`).*

1. `POST /api/v1/reports/projections/rebuild { reason }` (`reports.projection.rebuild`, full-company data scope – D6, reason
   10–500) → **202** with the run id; the active company only (Q3); 409 `reporting.rebuild_running` while one runs
   (`ux_rebuild_runs_running`); **503 `dependency_unavailable`** "Reporting data is still being prepared. Please try
   again shortly." while the initial load has not finished (Q1, C2 remediation – was 409 `reporting.load_in_progress`).
   Audit `…rebuild-requested`.
2. Company status `Rebuilding` (reports keep answering from the live rows). The run worker claims the run
   (`claimed_at`, conditional update – executed once) and pages `LedgerFeed.GetEntries` into `ledger_lines_shadow`
   (one commit per page). Development only: `Reporting:Testing:RebuildPauseSeconds` waits before the swap (Q4; manual
   runs only; any other environment refuses to start when it is set). R-C4-a (C9b): a test can hold a run in that pause
   (`POST /api/v1/reports/projections/rebuild-runs/{id}/test-hold`, `reports.projection.rebuild`, the active company's latest
   run only) until `test-release`, bounded by `Reporting:Testing:RebuildHoldSeconds` (300); 404 while the pause is off.
3. **Swap**, in one transaction under the company's **exclusive** advisory lock (ledger consumers hold the shared lock,
   so none is running and none starts): (a) **Engine-verified merge** (C2 remediation 2026-11-26; replaces the 5-minute
   `posted_at` window, which could lose a row committed after its feed page was read when its posting started more than
   5 minutes before the claim – long transaction or clock skew – and kept fake recent rows): **every** live GL row of the
   company that is not in the shadow is a candidate, whatever its timestamp; the candidates are looked up with
   `LedgerFeed.GetEntriesByIds` (batches ≤ 5 000, still under the exclusive lock), the Engine's canonical rows are
   inserted into the shadow and candidates the Engine does not hold are discarded (count in the audit summary and the
   log); a failed lookup throws and rolls the whole swap back; (b) the open items are read from the Engine **now** – its state is at least as new as every event already
   applied, so the latest version is kept and a damaged live row is repaired; (c) checksums of live and shadow; (d) the
   company's live `ledger_lines`, `period_balances`, `open_items` are replaced, balances rebuilt set-based from the lines,
   counters reset; (e) shadow rows deleted; (f) run outcome, company `Live`, audit `…rebuilt` – committed together.
4. Events still queued are applied after the swap by the normal consumers: a GL row already present is skipped
   (`ON CONFLICT DO NOTHING`, balances never double), an open item only takes a higher version.
   *Why this is exact:* a committed Engine row G is either visible when its copy page is read (in the shadow), or its
   event was applied before the swap (a live candidate, verified, kept), or its event is still queued (inserted once
   after the swap). The shadow holds Engine data only, so fake rows and changed amounts never survive a rebuild. The
   only residual case – an event dead-lettered and never replayed – is reported by reconciliation.
5. Failure (Engine unavailable, timeout – also during the candidate verification): the swap rolls back, live rows untouched, run `Failed` with the reason, company
   back to `Live` (initial load: stays `Loading`, retried), audit `…rebuild-failed`. A run interrupted by a restart is
   failed at start-up and its shadow rows deleted.

#### Business Rules
- Checksum per company and period: row count, Σ debit, Σ credit and an order-independent hash of the GL ids
  (`bit_xor` of the id hashes); open items: count, Σ open amount, Σ version. `matched = false` means the live copy had
  differed (the rebuilt data is now in use).
- Events keep being applied to the live tables during the copy.

#### Table Design

TableName :rebuild_runs

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Run id (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | reporting_companies |
| kind | `InitialLoad` / `Manual` | varchar(20) | Yes | | |
| status | `Running`, `Completed`, `Failed` | varchar(20) | Yes | `Running` | |
| reason | Why it was run (manual runs) | varchar(500) | No | | |
| requested_by_user_id, requested_at | Requester (null for initial loads) | uuid, timestamptz | No / Yes | | |
| claimed_at | Taken by the run worker | timestamptz | No | | |
| completed_at | End | timestamptz | No | | |
| entries_loaded, open_items_loaded, live_rows_merged | Counts | integer | Yes | 0 | |
| live_checksum, rebuilt_checksum | Checksums (JSON per period) | jsonb | No | | |
| matched | Live equalled rebuilt | boolean | No | | |
| message | Failure / difference summary | varchar(1000) | No | | |

TableName :ledger_lines_shadow / open_items_shadow – same columns as `ledger_lines` / `open_items` plus `run_id`
(PK part); no foreign keys; rows deleted at the swap or when the run fails.

### 1.5 Reconciliation (C2)
Proves that the store equals the Engine.

#### Workflow / Process
1. Scheduled every `Reporting:ReconciliationIntervalMinutes` (30, D5) for every `Live` company (first run one interval
   after the load), and on demand (`POST /api/v1/reports/projections/reconcile`, `reports.projection.rebuild`,
   full-company scope; 202 with the run id; 409 `reporting.reconciliation_running`).
2. Compare (a) `period_balances` (all journal classes summed) with `LedgerFeed.GetBalances` per account, branch and
   period; (b) the GL row count with `LedgerFeed.GetHead`; (c) **every open item** (id, version, open amount, status –
   D4) with `GetOpenItems`.
3. Differing keys are checked again after `Reporting:ReconciliationGraceSeconds` (60) so postings still in flight are
   not reported; what still differs is a **drift**.
4. Store the run and its differences (first `Reporting:ReconciliationMaxDifferences` = 500, total always counted);
   company `reconciliation_status` = `Matched` / `Drift`; on drift a warning log and an audit record. **No automatic
   rebuild** (Q2) – the screen shows the drift and an authorised user rebuilds. The `projection.drift` notification is
   added in C7.
5. Engine unavailable → run `Failed` with the reason; **no drift is claimed** and the company status is unchanged.
6. *X13 Plan 1 (2026-11-26):* the run also compares the **reference rows** with their owning services, through the calls
   the sync worker already uses: groups (parent, code, name, type, path, depth, active) and accounts (group, code, name,
   type, normal balance, classification, cash-flow category, control kind, contra, posting allowed, opening difference,
   retained earnings, active) from `AccountLookup.GetChart`; organisation units of the company subtree from User Administration (X13 Plan 3); years (code, dates = span of the periods) and periods (year,
   number, name, dates, status) from `PeriodService.ListPeriods`; parties (type, code, name, category, active) from
   `LedgerFeed.GetParties`. Year status is not compared (no source call returns it; it comes from events). Rows missing
   in Reporting and rows only in Reporting are reported. Differences pass the same grace re-check; persistent ones are
   stored with kind **`Reference`** (detail: row and differing field names; account / period / party names shown) and
   the run **requests the matching re-read** (chart, calendar, parties – approved; a re-read, not a rebuild). The next
   reconciliation confirms the repair. A re-read never deletes rows, so a row present only in Reporting (tampering) stays
   reported until removed. A source outage fails the run without claiming drift, as for the Engine.

#### Table Design

TableName :reconciliation_runs

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Run id (PK) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | reporting_companies |
| trigger | `Scheduled` / `Manual` | varchar(20) | Yes | | |
| started_at, completed_at | Times | timestamptz | Yes / No | | |
| status | `Running`, `Matched`, `Drift`, `Failed` | varchar(20) | Yes | | |
| requested_by_user_id, claimed_at | Requester (manual), taken by the run worker | uuid, timestamptz | No | | |
| keys_compared, differences | Counts | integer | Yes | 0 | |
| engine_entry_count, reporting_entry_count | GL row counts compared | bigint | Yes | 0 | |
| message | Failure text | varchar(1000) | No | | |

TableName :reconciliation_differences

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| run_id | Run (PK part) | uuid | Yes | | reconciliation_runs |
| seq | Row number (PK part) | integer | Yes | | |
| kind | `Balance`, `EntryCount`, `OpenItem`, `Reference` (X13 Plan 1, migration `ReferenceReconciliation`) | varchar(20) | Yes | | |
| ledger_account_id, organization_unit_id, period_id, party_id, open_item_id | Key | uuid | No | | |
| reporting_debit, reporting_credit, engine_debit, engine_credit | Figures (counts / open amounts in the debit columns) | numeric(19,4) | Yes | 0 | |
| detail | What differs (no sensitive data) | varchar(300) | No | | |

Reconciliation and rebuild runs older than `Reporting:RunRetentionDays` (90, Q5) are deleted with their differences.

### 1.6 Freshness and status (C2)

#### Workflow / Process
*As built in C2 (D1: the Wolverine inbox has no company and no usable receive time, so freshness comes from an Engine
head probe).*

1. **Freshness worker** every `Reporting:FreshnessProbeSeconds` (30) for `Live` / `Rebuilding` companies calls
   `LedgerFeed.GetHead` (GL row count, newest posting time) and stores `engine_line_count`, `engine_last_posted_at`,
   `engine_checked_at` and `pending_since` in one atomic update. Only this worker calls the Engine; report and status
   requests never do. An Engine outage leaves the last successful check unchanged (shown, never "current" by default).
2. Fields of the status answer and, from C3, of every report answer: `dataAsOf` (posting time of the newest applied GL
   row, `last_posted_at`), `pendingPostings` (`engine_line_count − ledger_line_count`, ≥ 0), `lagSeconds` (since the
   probe first saw rows pending; 0 when none), `stale` (lag > `reports.freshness.warn-seconds`, 120), `engineCheckedAt`.
3. `GET /api/v1/reports/projections/status` (`reports.projection.view`): load state, freshness, ledger line counter
   (no `count(*)` on status requests), reference row counts, last rebuild and last reconciliation, `running`.

#### Business Rules
- Status and freshness reflect the active company only; System Administrators switch organisation (Q3).
- `GetHead` is index-backed (`ix_gl_entries_organization_id_period_id`, verified with EXPLAIN 2026-11-26: the planner
  chooses a sequential scan only on today's small table – 3 257 rows; with sequential scans off it uses the index). No
  Engine index was added; a covering index `(organization_id) INCLUDE (created_at)` is the option if counts become slow.
  **C2 remediation benchmark (2026-11-26, `Phase3_C2_GetHead_Benchmark.md`):** the current query is linear in the
  company's GL rows – 3.7 s and a full-table sequential scan for a 4M-row company in a 10M-row table – so it is not
  acceptable at production volume. Recommended: index `(organization_id, created_at)` with a pending-only
  `GetHead(organization_id, since)` (0.1 ms), or an exact counter on `account_balances`; `posted_at` (journal) and
  `created_at` (GL row) are separate readings of the Engine clock and are not interchangeable. **User decision 2026-11-26: neither for now** – current
  `GetHead` kept; revisit only when production-scale benchmarking shows a need.

### 1.7 Permissions, settings, API (C1–C2)

| Permission | Use |
|---|---|
| `reports.projection.view` | Status screen and API |
| `reports.projection.rebuild` | Rebuild, on-demand reconciliation |
| `accounts.ledger.feed` (Engine, service token only) | `LedgerFeed` |

Settings: `reports.freshness.warn-seconds` (Integer, 120, Global). Technical: `Reporting:FeedPageSize` (5000),
`Reporting:LoadRetrySeconds` (30), `Reporting:SyncIntervalSeconds` (5), `Reporting:CallTimeoutSeconds` (10),
`Reporting:RunPollSeconds` (2), `Reporting:ReconciliationIntervalMinutes` (30), `Reporting:ReconciliationGraceSeconds`
(60), `Reporting:ReconciliationMaxDifferences` (500), `Reporting:RunRetentionDays` (90),
`Reporting:FreshnessProbeSeconds` (30), `Reporting:Testing:RebuildPauseSeconds` (0, Development only), `Reporting:Testing:RebuildHoldSeconds` (300, limit of a test hold),
`Reporting:Testing:SyncPauseSeconds` (0, Development only – C2 follow-up X13); Engine
`LedgerFeed:ChunkSize` (500) and `LedgerFeed:MaxPageSize` (5000); gRPC addresses of the Engine,
Accounting Configuration and User Administration, `ServiceClient` id / secret (secret only in user secrets).

Identity `ServiceTokens:Clients:nexora-reporting` permissions: `accounts.ledger.feed`, `accounts.coa.view`,
`accounts.year.view` (Accounting Configuration `AccountLookup` / `PeriodService` already accept service tokens), `admin.organization.view` (X13 Plan 3; User Administration `OrganizationService.GetOrganization` / `GetDescendants`).

API (gateway `/api/v1/reports/{everything}` → 7181): `GET projections/status`, `POST projections/rebuild` (202),
`GET projections/rebuild-runs?pageNumber=&pageSize=`, `POST projections/reconcile` (202),
`GET projections/reconciliation-runs?pageNumber=&pageSize=`, `GET projections/reconciliation-runs/{id}?pageNumber=&pageSize=`
(differences with account "code – name", branch, period and party names; another company's run → 404).

Audit: `reports.projection.rebuild-requested`, `reports.projection.rebuilt`, `reports.projection.rebuild-failed`,
`reports.projection.reconciled` (manual runs and every drift) – category **`Report`** (C2 remediation 2026-11-26; was
`Platform` in the first C2 delivery). The Audit service accepts `Report` from this release on; **deployment order: Audit
first**, then Reporting – a record with a category the running Audit service does not know is dead-lettered (replayable
from the dead-letter screen, not lost). C6 export / print audits use the same category.

Service errors: 403 `data_scope.denied` (branch-limited user), 409 `reporting.rebuild_running` /
`reporting.reconciliation_running` (a run of that kind is in progress – a genuine state conflict), **503
`dependency_unavailable`** with "Reporting data is still being prepared. Please try again shortly." while the company's
initial load has not finished (Q1; from C3 also for report requests). `GET projections/status` always answers 200 with the
load state (`NotLoaded` / `Loading` / `Live` / `Rebuilding`). Engine RPC (C2 remediation, additive):
`LedgerFeed.GetEntriesByIds(organization_id, gl_entry_ids[] ≤ 5 000)` – canonical rows of the ids that exist in the
company; more ids are refused with `INVALID_ARGUMENT`, never truncated.

### 1.8 User interface (C2)
- Route `/reports/projections` – **Reporting data status** (new top-level **Reports** menu, `BarChartOutlined`, order
  60; item `DatabaseOutlined`, `reports.projection.view`): cards *Load state*, *Freshness* (Current / Catching up /
  Not current), *Reconciliation* (drift alert), *Last rebuild*; tabs *Reconciliation runs* (a row opens the differences
  drawer, paged, names) and *Rebuild runs*; actions **Reconcile now** and **Rebuild** (reason dialog 10–500) only with
  `reports.projection.rebuild`; refresh every 5 s while a load or run is in progress, manual refresh otherwise; server
  errors (403 / 409 / 503) shown as messages. No export (Q-scope). Help content `reportingStatusHelp`.

## 2. Acceptance criteria

C1 suite `ReportingProjections.Tests.ps1` (numbering as implemented 2026-11-26):

| # | Criterion | Checkpoint |
|---|---|---|
| RP-00 | Set-up: own company, branch, standard chart, FY2026, customer, users | C1 |
| RP-01 | Reporting starts, migrates, seeds the eleven classifications, registers permissions and the setting; Engine `change_version`, stricter guard, `accounts.ledger.feed`; gateway route | C1 |
| RP-02 | A new company's chart, periods and parties are loaded by backfill (same rows and attributes as the owning services); status API | C1 |
| RP-03 | A reload is idempotent; a store wiped for the company is rebuilt from the accounting services | C1 |
| RP-04 | Chart and party events update the store; fields an event does not carry are re-read; no sync request stays pending | C1 |
| RP-05 | A duplicate event (same event id) and an outdated event (older occurred-at) change nothing; a newer one is applied | C1 |
| RP-06 | Posting publishes `LedgerEntriesPostedV1` (a 1 200-line opening journal in three chunks, every GL id once; a reversal carries the reversed type); open-item changes publish growing versions | C1 |
| RP-07 | `LedgerFeed` answers only the Reporting identity, pages completely in id order and agrees with GL rows, balances, open items and parties; other identities refused | C1 |
| RP-08 | The open-item guard refuses an update that does not raise `change_version` and deletes; status API permissions | C1 |
| RP-09 | Outage: with the Engine stopped a load fails and is retried; after the restart the company is Live (with `-IncludeOutageTests`) | C1 |
| RP-10 | Ledger lines one per GL row (same ids and totals); period balances = Σ stored lines for every key; counter and data-as-of | C2 |
| RP-11 | Journal classes: Opening / Regular; a year close gives the closing journal and its re-open reversal class Closing; balances carry the class; P&L without Closing keeps the profit | C2 |
| RP-12 | Duplicate `LedgerEntriesPostedV1` (same event id; new event id, same GL rows) adds nothing | C2 |
| RP-13 | Out-of-order open items: a late version 2 after version 3 is ignored; an item first seen at version 3 keeps it | C2 |
| RP-14 | Initial load with history: ledger wiped and company `NotLoaded` → `InitialLoad` run; equal to the Engine; no shadow rows left | C2 |

C2 suite `ReportingRebuild.Tests.ps1`:

| # | Criterion |
|---|---|
| RB-00 | Set-up: own company and a second company, users (clerk, viewer, branch-limited, stranger), postings and an allocation; Live and equal to the Engine |
| RB-01 | Manual rebuild: 202, Rebuilding, second request 409, Completed with matching checksums, equal to the Engine, audited, listed with a name |
| RB-02 | Postings during a (paused) rebuild are present after the swap; their event delivered again after the swap adds nothing; balances = lines; counter = lines |
| RB-03 | Matched; tampered projection (balance, deleted open item, inflated open-item version) → Drift with those differences and names; a rebuild repairs all of it; Matched again; audited |
| RB-04 | Freshness: simulated lag → pending postings, stale after the (lowered) threshold, current again after the catch-up |
| RB-05 | Viewer cannot run (403); short reason 400; branch-limited user 403 `data_scope.denied`; another company gets 404 / empty lists; Reports menu and item |
| RB-06 | *(outage)* Engine stopped during a rebuild → Failed, live data unchanged, Live, audited; rebuild succeeds after the restart |
| RB-07 | *(outage)* Reporting stopped while posting → queued events applied after the restart; equal to the Engine; reconciliation Matched |
| RB-08 | *(outage)* Engine stopped during a reconciliation → Failed, no drift claimed; last Engine check frozen, then moves on |
| RB-09 | The rebuild pause set outside Development refuses to start with a clear message |
| RB-10 | *(C2 remediation)* Posting-time boundary: a journal posted after the copy, applied live, its live `posted_at` moved 10 min before the claim → kept once with the Engine row and `posted_at`; 2 rows verified; balances = lines; equal to the Engine; audits in category `Report` |
| RB-11 | *(C2 remediation)* Tampering: a changed amount on an uncopied and on a copied live row is restored from the Engine; a fake live row with a recent `posted_at` is removed (audit reports 1 discarded) |
| RB-12 | *(C2 remediation)* Event still queued at the swap (Reporting queue unbound in the test): absent after the swap; delivered afterwards with a new event id → exactly once; a further delivery adds no row and no balance amount |
| RB-13 | *(C2 remediation, outage)* Engine stopped while live candidates wait for verification → Failed at "ledger verification", live lines / balances / open items unchanged, no shadow rows, Live, audited `Report`; rebuild succeeds after the restart |
| RB-14 | *(C2 remediation, Q1)* Rebuild and reconcile before the initial load finished → 503 `dependency_unavailable` with the message; status 200 `Loading`; no run created; the company loads afterwards |

Audit suite: AU-14 *(C2 remediation)* – a `Report` record is stored in the hash chain, found by the `Report` filter
only; `Platform` still accepted; an unknown category still 400.

C2 follow-up X13 suite `ReportingReferenceSync.Tests.ps1`:

| # | Criterion |
|---|---|
| RS-00 | Set-up: own company, chart, FY2026, customer; Live; reference data equal to the owning services; no dead letter |
| RS-01 | 15 chart changes sent at the same moment (5 new groups, 5 new accounts, 5 renames): all applied, no dead letter, equal to the source, nothing pending |
| RS-02 | A group and a year created while a re-read is paused (holding the row lock) keep their requests and are re-read (path / depth, 12 periods) – fails with the former oldest-time rule |
| RS-03 | One group event delivered 5 times (same event id) processed once; a new event id applied without change; no dead letter |
| RS-04 | A rename that keeps failing (test-only trigger) is dead-lettered and listed; after the cause is removed, replay through the endpoint applies it once |
| RS-05 | An outdated name-only `PartyUpdatedV1` (no re-read before Fix B) requests a party re-read that repairs a wrong row value |
| RS-06 | Damaged group path / depth, classification, period name, party category restored by chart, calendar and party re-reads |
| RS-07 | `SyncPauseSeconds` outside Development refuses to start with a clear message |
| RS-08 | Every Reporting dead letter older than the suite is replayed and processed (handled, not dead-lettered again, event recorded); none remains; every affected company equals the owning services |
| RS-09 | *(X13 Plan 2)* Renames of existing groups and accounts while a re-read is paused holding the company row (the former deadlock scenario): applied after the re-read; no deadlock, no dead letter, equal to the source |
| RS-10 | *(X13 Plan 2)* Two rounds of 20 parallel chart changes (renames and new rows, sent to Accounting Configuration directly) while re-reads run: no deadlock, no dead letter, equal to the source |
| RS-11 | *(X13 Plan 3)* An outdated `OrganizationUpdatedV1` of a branch requests the company's organisation re-read (service token), which repairs a wrong stored name |
| RS-12 | *(X13 Plan 3)* A branch rename that keeps failing is dead-lettered; replay after the cause is removed applies it; equal to User Administration |
| RS-13 | *(X13 Plan 3, security)* Reporting service token reads organisations (get, descendants) but not `IsUserAssigned`; a service token without `admin.organization.view` refused; user token unchanged; anonymous refused |
| RS-14 | *(X13 Plan 3, outage)* User Administration stopped: the organisation re-read fails, stays pending with the reason, nothing half-applied; completes after the restart |

X13 Plan 1 suite `ReportingReferenceReconcile.Tests.ps1`:

| # | Criterion |
|---|---|
| RR-00 | Set-up (chart, FY2026, customer, a posted journal); Live; first reconciliation Matched with reference keys counted |
| RR-01 | Damaged account classification, group path, period name and party category → Drift with four `Reference` differences (readable details, names, no amounts); chart, calendar and party re-reads requested |
| RR-02 | After the re-reads: equal to the source; next reconciliation Matched; company Matched |
| RR-03 | A rename whose event arrives during the grace period is not drift |
| RR-04 | A party missing in Reporting and an extra party only in Reporting are reported; the re-read restores the missing one; the extra one stays reported until removed |
| RR-05 | *(outage)* Accounting Configuration stopped → run Failed with the reason, no drift claimed; Matched after the restart |
| RR-06 | A tampered balance gives only a `Balance` difference (no reference noise); rebuild repairs it |
| RR-07 | Viewer cannot reconcile (403); another company cannot open (404) or list the run |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Reporting reads other services only through events and gRPC – never their databases
- Never add columns or triggers that weaken `gl_entries` immutability; the feed reads, it never writes
- Consumers must be idempotent and out-of-order safe; no unit tests (runtime suites only)
