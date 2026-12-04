# Phase 3 – Checkpoint C2 Execution Task Plan: Ledger Projections, Rebuild, Reconciliation, Freshness

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 13, **C2** (after C1, approved 2026-11-26 with 364/364) |
| Status | **Approved 2026-11-26** (D1–D6 approved; Q1 `dependency_unavailable` + message, Q2 no automatic rebuild, Q3 active company only, Q4 Development-only pause approved, Q5 90 days) · **implemented 2026-11-26** – results and deviations in `Phase3_Implementation_Plan.md` §17 and `Phase3_Overview.md` §7 |
| Specification | `docs/sprints/ReportingProjections.md` §1.3–§1.8 · `Phase3_Database_Design.md` §2.2–§2.3 · `Phase3_Overview.md` §4 |
| Builds on (C1, unchanged) | Engine events `LedgerEntriesPostedV1` (GL rows, chunked, `ReversalOfJournalType`) and `OpenItemChangedV1` (`Version`); gRPC `LedgerFeed` (service clients only); Reporting reference projections, newest-wins rows, **handlers never call gRPC** (sync requests on the company row, served by `CompanySyncWorker` under `FOR UPDATE SKIP LOCKED`); `JournalClasses.Of` as the single journal-class rule |
| User requirements carried from C1 | (1) idempotent loading and event processing · (2) duplicates, out-of-order delivery and recovery · (3) Engine ↔ Reporting reconciliation · (4) Opening / Regular / Closing handled consistently |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 1. Ledger-line and open-item projection – database design

New tables in `nexora_reporting` (schema `reporting`), migration **`LedgerProjections`**:

| Table | Key | Columns (summary) | Notes |
|---|---|---|---|
| `ledger_lines` | `pk_ledger_lines (gl_entry_id)` | organization_id, organization_unit_id, ledger_account_id, period_id, year_id, journal_id, journal_number, journal_type, **journal_class**, posting_date, line_no, header_unit_id, party_id, document_ref, description, debit, credit, reversal_of_journal_id, source_module / document type / id, posted_at, posted_by_user_id | One row per Engine GL row; immutable once written (no UPDATE path in code; rebuild replaces a company's rows in one transaction). `ck_ledger_lines_one_side`, `ck_ledger_lines_journal_class` |
| `period_balances` | `pk_period_balances (organization_id, ledger_account_id, period_id, organization_unit_id, journal_class)` | year_id, debit_total, credit_total | Always equal to Σ `ledger_lines` per key (written in the same transaction as the lines). **Deviation D2:** no `period_end_date` column (§11) |
| `open_items` | `pk_open_items (id)` | organization_id, organization_unit_id, party_id, ledger_account_id, journal_id, journal_number, kind, side, document_ref, document_date, due_date, original_amount, open_amount, status, **version** | Latest Engine state; `ck_open_items_side`, `ck_open_items_amounts` |
| `reporting_companies` (changed) | – | + `ledger_line_count` (bigint), `last_posted_at` (newest applied `PostedAt`), `engine_line_count`, `engine_last_posted_at`, `engine_checked_at`, `pending_since` (freshness, §5) | Counters maintained by the consumer and the rebuild swap |

Journal class is computed **once**, at write time, by the C1 rule `JournalClasses.Of(journalType, reversalOfJournalType)` and stored on the line and the balance key:

| Engine journal | Class | Used by (C3+) |
|---|---|---|
| Opening, or a reversal of an Opening journal | `Opening` | TB / BS / ledgers: included · P&L: included (Opening never carries P&L accounts) · cash flow: **excluded** |
| Closing, or a reversal of a Closing journal (year re-open) | `Closing` | TB / BS / ledgers: included · P&L and cash flow: **excluded** |
| Everything else (General, Receipt, Payment, Contra, Auto, other reversals) | `Regular` | all reports |

Data isolation: `ReportingLedgerLine`, `ReportingPeriodBalance`, `ReportingOpenItem` implement `IUnitScoped` (company + branch), so the Phase 1 EF filter `nexora-data-scope` applies to every query (§8).

## 2. Event processing, idempotency and out-of-order handling

### 2.1 `LedgerEntriesPostedV1` consumer (one transaction per message)
1. Processed-event check (C1 pattern) – a redelivered message with the same event id is skipped.
2. Register the company (`TrackCompanyAsync`, C1) – ledger events for an unknown company are **stored**, not dropped; the company is loaded later (§3).
3. Take a **shared** per-company advisory lock (`pg_advisory_xact_lock_shared(hash(company))`): many consumers run in parallel; only the rebuild swap takes the exclusive lock (§3.2).
4. `INSERT … ON CONFLICT (gl_entry_id) DO NOTHING RETURNING …` for all lines of the chunk; only rows **actually inserted** are added to `period_balances` (one upsert per key, keys **sorted** to avoid deadlocks between parallel messages).
5. `ledger_line_count += inserted`, `last_posted_at = max(...)`, `last_event_at = max(OccurredAt)`.
6. Unknown account / period → stored anyway (ids suffice); a chart / calendar **sync request** is recorded (C1 rule: no gRPC in handlers).

Guarantees: duplicate message, re-chunked journal, same GL row through event **and** load / rebuild → counted once (GL id is the key). Chunks may arrive in any order and independently. Balances are additive, so the arrival order of journals never matters.

### 2.2 `OpenItemChangedV1` consumer
`INSERT … ON CONFLICT (id) DO UPDATE … WHERE open_items.version < EXCLUDED.version` – a lower or equal version (duplicate, delayed retry, replay) is ignored; the newest state always wins whatever the order. Same shared advisory lock.

### 2.3 Failure handling
Transient errors (database, lock timeout) → Wolverine retries, then the dead-letter table; the existing dead-letter replay endpoints (Phase 0/1) apply to Reporting. Poison data (constraint violation, e.g. a line with both debit and credit) → dead letter + error log; the reconciliation reports the missing rows as drift (§4) and a rebuild repairs them.

## 3. Historical data load, rebuild and recovery

### 3.1 One mechanism for both (deviation D3)
The C1 load (chart, calendar, parties) is extended with the ledger. Instead of loading a whole ledger inside the company-row transaction, **the initial load and the rebuild use the same shadow-and-swap run**:

| Step | Action |
|---|---|
| 1 | Run row in `rebuild_runs` (`Running`; `ux_rebuild_runs_running` = one per company); company `Rebuilding` (initial load: `Loading`) – reports keep answering from live rows (C3) |
| 2 | Page `LedgerFeed.GetEntries` / `GetOpenItems` (5 000 per page, service token) into `ledger_lines_shadow` / `open_items_shadow` (`UNLOGGED`, keyed by run id), committing per page – no long transaction; a failure stops here with live rows untouched |
| 3 | **Swap** in one transaction under the **exclusive** per-company advisory lock: (a) add to the shadow every live line not in it (rows posted after the snapshot – GL rows are immutable, so the union is exact) and keep the higher open-item version; (b) checksums of live and shadow; (c) delete the company's live lines / balances / open items, insert from the shadow, rebuild `period_balances` with one `INSERT … SELECT … GROUP BY`; (d) set counters; (e) delete the run's shadow rows |
| 4 | Run `Completed` with both checksums and `matched`; company `Live`; audit `reports.projection.rebuilt` (initial loads are not audited – system work) |
| 5 | Failure in steps 2–3 (Engine unavailable, timeout) → run `Failed` with the reason, shadow rows deleted, live rows untouched, company back to its previous status (`Live`, or `Loading` with a retry time for an initial load); audit `reports.projection.rebuild-failed` |

Checksum per company and period: rows, Σ debit, Σ credit, `bit_xor` of the GL-id hashes (order-independent); open items: count, Σ open amount, Σ version.

### 3.2 Triggers and recovery paths
- **Initial load:** new company, or a C1 company (the migration resets every C1 company to `NotLoaded` so their ledgers are loaded once).
- **Manual rebuild:** `POST /api/v1/reports/projections/rebuild { reason }` (permission `reports.projection.rebuild`, company-wide data scope required, reason 10–500, audited) → 202 with the run id; second request while running → 409 `reporting.rebuild_running`.
- **Recovery after a Reporting outage:** nothing to do – events wait in the durable queue and are applied on restart (tested, §9).
- **Recovery after lost / dead-lettered events:** reconciliation detects the drift (§4); a rebuild (or a dead-letter replay) repairs it.
- Shadow rows of runs left `Running` by a crash are cleaned up at start-up (run → `Failed`, reason "service restarted").

## 4. Engine ↔ Reporting reconciliation

### 4.1 What is compared
| Check | Engine source (gRPC, service token) | Reporting | Difference recorded |
|---|---|---|---|
| Balances | `LedgerFeed.GetBalances` (`engine.account_balances`, per account × branch × period) | `period_balances` summed over the three journal classes | key + both debit / credit totals |
| GL row count and head | **new** `LedgerFeed.GetHead` (row count, newest `posted_at`) | `ledger_line_count`, `last_posted_at` | counts |
| Open items | `LedgerFeed.GetOpenItems` (all pages) | `open_items` | per item: missing, extra, different version / open amount / status (**stricter than the spec's per-party totals – D4**) |

### 4.2 Run
1. Scheduled every `Reporting:ReconciliationIntervalMinutes` (30) for every `Live` company (hosted worker, one company at a time, skips companies being rebuilt), and on demand `POST /api/v1/reports/projections/reconcile` (`reports.projection.rebuild`).
2. Differing keys are compared **again** after `Reporting:ReconciliationGraceSeconds` (60) – postings still in flight are not reported.
3. Still different → **Drift**: run and differences stored (`reconciliation_runs`, `reconciliation_differences`, at most `Reporting:ReconciliationMaxDifferences` = 500 rows kept, total count always kept), company `reconciliation_status = Drift`, warning log, audit `reports.projection.reconciled` (outcome Drift). Matched → `Matched`.
4. **Discrepancy handling:** the status screen shows the differences and offers **Rebuild** (no automatic rebuild – open question Q2); C7 adds the `projection.drift` notification to holders of `reports.projection.rebuild`.
5. Engine unavailable → run `Failed` (no drift claimed), retried at the next interval.
6. Runs older than `Reporting:ReconciliationRetentionDays` (90) are deleted with their differences (same retention for `rebuild_runs`).

## 5. Data freshness tracking and monitoring (deviation D1)

The specification measured lag from the Wolverine durable inbox. The inbox table has no company column and no timestamp-typed receive time (checked 2026-11-26: `received_at` is the listener URI, the body is binary), so per-company lag cannot be read from it reliably. Proposed instead:

| Field (status and every report answer from C3) | Definition |
|---|---|
| `dataAsOf` | `PostedAt` of the newest GL row applied in Reporting (`last_posted_at`) |
| `pendingPostings` | `engine_line_count − ledger_line_count` from the latest freshness probe (≥ 0) |
| `lagSeconds` | 0 when nothing is pending; otherwise seconds since the probe first saw rows pending (`pending_since`) |
| `stale` | `lagSeconds > reports.freshness.warn-seconds` (setting, default 120; read through the Configuration settings provider) |
| `engineCheckedAt` | time of the latest probe |

**Freshness probe:** hosted worker every `Reporting:FreshnessProbeSeconds` (30) for `Live` companies, calling the new additive **`LedgerFeed.GetHead(organization_id)`** (count and max `posted_at` of `engine.gl_entries` for the company – index-backed). Reports never call the Engine themselves (D5 separation kept; an Engine outage only freezes `engineCheckedAt`, shown on the screen). Monitoring: structured log on every drift, failed run, stale company and probe failure; OpenTelemetry metrics `reporting.pending_postings`, `reporting.lag_seconds`, `reporting.drift_companies` (gauges per company tag) for the existing OTel pipeline.

## 6. Reporting Data Status screen and API

### 6.1 API (gateway `/api/v1/reports/projections/…`, active company)
| Method | Path | Permission | Answer |
|---|---|---|---|
| GET | `status` | `reports.projection.view` | C1 fields + freshness (§5) + ledger counts (lines, balances, open items) + latest rebuild run and latest reconciliation run (summary) |
| POST | `rebuild` `{ reason }` | `reports.projection.rebuild` + company-wide scope | 202 `{ runId }`; 409 `reporting.rebuild_running`; 400 reason |
| GET | `rebuild-runs?page=` | `reports.projection.view` | Runs, newest first (status, requested by name, times, rows loaded, matched, message) |
| POST | `reconcile` | `reports.projection.rebuild` + company-wide scope | 202 `{ runId }`; 409 `reporting.reconciliation_running` |
| GET | `reconciliation-runs?page=` / `reconciliation-runs/{id}?page=` | `reports.projection.view` | Runs; one run with its differences (paged, account / branch / period / party names from the projection) |

### 6.2 Screen `/reports/projections` – "Reporting data status"
- New top-level **Reports** menu (User Administration seed: group `reports`, order 60; item `reports.projections`, permission `reports.projection.view` as foreign placeholder owned by `nexora-reporting`), both `routes.json` copies, `routeConfig`, help content (`domains/help/content`), icon in `menuIcons.tsx`. Domain folder `App/src/domains/reports`.
- Cards: **Load state** (status tag, loaded at, fault and next attempt), **Freshness** (data as of, pending postings, lag with a warning tag when stale, engine checked at), **Reconciliation** (Matched / Drift / Not run, last run, differences count), **Last rebuild** (outcome, checksums matched).
- Tabs: *Reconciliation runs* (DataTable; a Drift run opens a drawer with the paged differences) and *Rebuild runs* (DataTable).
- Actions (only with `reports.projection.rebuild`): **Reconcile now**; **Rebuild** (dialog with reason 10–500, warning text). Auto-refresh every 5 s while a run is `Running` or a load is in progress; manual refresh otherwise.
- Names instead of ids (`userLabel`), 403 / 409 / 503 handling as in the existing screens; no export in C2 (status data, not a report).

## 7. Migrations, indexes and performance

| Migration | Content |
|---|---|
| `LedgerProjections` (Reporting) | `ledger_lines`, `period_balances`, `open_items`, `rebuild_runs`, `ledger_lines_shadow` / `open_items_shadow` (`UNLOGGED`, raw SQL), `reconciliation_runs`, `reconciliation_differences`; new `reporting_companies` columns; **data step:** C1 companies → `NotLoaded` (their ledger is loaded once) |
| none (Engine) | `GetHead` is a read; no schema change |

Indexes (`Phase3_Database_Design.md` §2.2, minus `period_end_date`): `ix_ledger_lines_ledger (organization_id, ledger_account_id, posting_date, journal_number, line_no)`, `ix_ledger_lines_organization_id_period_id`, `ix_ledger_lines_organization_id_organization_unit_id`, `ix_ledger_lines_journal_id`, partial `ix_ledger_lines_organization_id_party_id`; `ix_period_balances_organization_id_period_id`; `ix_open_items_organization_id_party_id_status`, `ix_open_items_organization_id_ledger_account_id`, `ix_open_items_organization_id_due_date`; `ux_rebuild_runs_running`, `ix_reconciliation_runs_organization_id_started_at`.

Performance notes: consumer = one multi-row insert + sorted upserts per chunk (≤ 500 lines); shared advisory lock keeps consumers parallel; feed pages 5 000 rows committed per page; swap uses set-based SQL (`INSERT … SELECT`, `GROUP BY`); `ledger_line_count` avoids `count(*)` on every status call; Engine `GetHead` uses `ix_gl_entries_organization_id_period_id` (verified with `EXPLAIN` during C2; an `(organization_id, posted)` index only if the plan shows a sequential scan – would be a recorded Engine migration). Local connection pools stay at the configured cap.

## 8. Permissions, security and company-level isolation
- Permissions (C1 catalogue, no new keys): `reports.projection.view` (status, runs), `reports.projection.rebuild` (rebuild, reconcile). System Administrator gets both automatically.
- **Company isolation:** every endpoint works on the session's active company only (`ReportingCompanyGuard`); every query filters by `organization_id`; ledger tables carry the `IUnitScoped` data-scope filter; **rebuild and reconcile require company-wide data scope** (they touch every branch) – a branch-limited user gets 403 `data_scope.denied` (same rule as the Engine's bank reconciliation).
- Service identity: Reporting reads the Engine only with its client token (`accounts.ledger.feed`, C1); `GetHead` is added to the same service-client-only frame.
- Audit (`Report` category, through the outbox): `reports.projection.rebuild-requested`, `…rebuilt`, `…rebuild-failed`, `…reconciled` (manual runs and every Drift result). Viewing is not audited.
- No sensitive data in Reporting (no tax ids / bank numbers projected; descriptions as posted).

## 9. Automated test coverage (runtime suites, no unit tests – CLAUDE.md §8)

`ReportingProjections.Tests.ps1` (extended) and new `ReportingRebuild.Tests.ps1`:

| # | Scenario |
|---|---|
| RP-10 | Ledger lines stored once per GL id for every journal type; `period_balances` = Σ lines per key; counters and `dataAsOf` |
| RP-11 | Journal classes: opening → `Opening`; a reversal of the opening journal → `Opening`; year close / re-open in the RP company → closing journal and its reversal `Closing`; everything else `Regular` |
| RP-12 | Duplicate `LedgerEntriesPostedV1` (same event id; and a new event id carrying the same GL rows) → nothing added |
| RP-13 | Out-of-order open items: a captured version 2 replayed after version 3 → ignored; an unknown item arriving at version 3 first → stored, older versions ignored |
| RP-14 | Initial load with history: a company whose Reporting ledger is wiped (and C1-style `NotLoaded`) is loaded through the shadow run; equals the Engine (balances, counts, open items) |
| RB-01 | Manual rebuild: 202 + run id; reports-side counts unchanged; checksums live = rebuilt (`matched`); 409 while running; audited |
| RB-02 | Postings during a rebuild are present after the swap (uses the Development-only pause hook – Q4) |
| RB-03 | Reconciliation Matched; tampered projection (SQL on the Reporting database: delete a line and its balance, change an open item) → Drift with the right differences; rebuild → Matched again; audited |
| RB-04 | Freshness: simulated lag (`ledger_line_count` lowered by SQL) → `pendingPostings > 0`, `stale` after the threshold (setting lowered for the test, restored after); catch-up clears it |
| RB-05 | Permissions and isolation: viewer can read, cannot rebuild / reconcile (403); branch-limited user with rebuild permission → 403 `data_scope.denied`; another company's runs are never returned; menu item and route registered |
| RB-06 *(outage)* | Engine stopped during a rebuild → run `Failed`, live rows untouched, company `Live`; after the restart a rebuild succeeds |
| RB-07 *(outage)* | Reporting stopped while journals are posted → after the restart the queued events are applied; reconciliation Matched |
| RB-08 *(outage)* | Engine stopped during a reconciliation → run `Failed`, no drift claimed; freshness shows the last `engineCheckedAt` |

Plus: JR / AC / AZ catalogue and menu-count expectations updated for the Reports menu; frontend rule check (route registry, help per screen).

## 10. Build, runtime verification and close-out
1. Zip snapshot `YOA-pre-P3-C2-<timestamp>.zip` before the first change.
2. Implementation in this order: Reporting domain + migration → consumers → rebuild runner → reconciliation → freshness probe + `GetHead` → API → frontend → tests.
3. `dotnet build Nexora.slnx` Release and Debug, non-incremental: **0 warnings / 0 errors**.
4. Frontend: `npm run typecheck`, `lint`, `build`, `Check-FrontendRules.ps1`: clean.
5. **Complete runtime suite with `-IncludeOutageTests`** (all suites, not only RP / RB); every failure analysed – code defect fixed, test defect fixed and explained, nothing skipped or weakened.
6. Documentation: `ReportingProjections.md` (§1.3–§1.8 as built, deviations), `Phase3_Database_Design.md` §2.2–§2.3, `Phase3_Overview.md` §7 change log, `Phase3_Implementation_Plan.md` §17 checkpoint log, `Local_Development_Setup.md` (new settings, suites), `context.md`.
7. Report: results, failures and fixes, changed files, open items – then wait for the user's review before C3.

No user action is expected (no new database, secret or service); the stack must be stopped for the test run as before.

## 11. Dependencies, risks, decisions and open questions

### 11.1 Dependencies
C1 (done); Engine `LedgerFeed` (+ `GetHead`); Configuration settings provider (freshness threshold); User Administration menu seed; Identity service client (unchanged). No dependency on C3+.

### 11.2 Proposed deviations (to be recorded in `Phase3_Overview.md` §7 if approved)
| # | Deviation | Reason |
|---|---|---|
| D1 | Freshness from an Engine head probe (`LedgerFeed.GetHead`, additive) instead of the Wolverine inbox | The inbox has no company and no usable receive time; the probe gives exact per-company pending counts without querying the Engine on report requests |
| D2 | `period_balances` without `period_end_date`; as-of queries join `financial_periods` | Handlers must not call gRPC (C1); the period may be unknown when its first line arrives |
| D3 | Initial ledger load = the rebuild's shadow-and-swap run | One tested mechanism; no long transaction; events arriving during the load are merged exactly |
| D4 | Open-item reconciliation per item (id, version, amount, status) instead of per-party totals | Detects compensating errors that totals hide |
| D5 | Reconciliation interval in minutes instead of a cron expression | Same pattern as the C1 sync worker; no scheduler dependency |
| D6 | Rebuild / reconcile need company-wide data scope | They change or read every branch of the company |

### 11.3 Risks and mitigations
| Risk | Mitigation |
|---|---|
| Deadlocks between parallel ledger consumers on balance rows | Keys sorted per transaction; shared advisory lock; Wolverine retry |
| Swap blocks consumers on a large company | Exclusive lock only for the set-based swap step; shadow load outside it |
| Drift reported for postings in flight | Grace re-check; probe-based pending count shown separately |
| Clock skew between services in production (freshness, newest-wins) | Lag measured on Reporting's own clock (`pending_since`); `dataAsOf` is the Engine's `PostedAt` and shown as such |
| Many companies loaded at once after the migration (C1 companies → `NotLoaded`) | Worker handles one company at a time; page size bounded; local test data volume is small |
| Year close in RP-11 is slow (12 periods) | Accepted (YearEnd suite already does it); run once per suite |

### 11.4 Open questions for the user
| # | Question | Proposal |
|---|---|---|
| Q1 | (from C1) 503 code while a company is not loaded: new `reporting.not_ready` (building-block change) or `dependency_unavailable` with a clear message? Needed by C3 | `dependency_unavailable` + message (no shared change) |
| Q2 | Should a Drift trigger an automatic rebuild? | **No** – show it, audit it, notify in C7; a person decides |
| Q3 | Should a System Administrator see the status of other companies without switching organisation? | **No in C2** – active company only (consistent with every other screen) |
| Q4 | Allow a Development-only rebuild pause (`Reporting:Testing:RebuildPauseSeconds`, default 0, refused outside Development) so RB-02 can post during a rebuild deterministically? | **Yes** – same pattern as the Sample harness flag |
| Q5 | Keep rebuild runs 90 days like reconciliation runs? | **Yes** |

---

© 2026 NEXORA. All rights reserved.
