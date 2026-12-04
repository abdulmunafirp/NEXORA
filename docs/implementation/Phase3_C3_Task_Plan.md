# Phase 3 – Checkpoint C3 Execution Task Plan: Report Foundation, Statement Layouts, Trial Balance, P&L, Balance Sheet, Ledgers

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 13, **C3** |
| Status | **Revision 3 – G1 APPROVED by the user 2026-11-26** ("Approve G1 as recommended"): X1–X12 as recommended (X3 option A), X13 closed, E1, E5, security sign-off S-1, risk acceptance A-1. Implementation S0–S5 authorised (done). **G2 APPROVED by the user 2026-11-26** ("Approve as drafted"): the four trees of spec §1.1.6 seeded; S6 seeding, S7 statements, S8 tests, S9 performance check done (§10). **G3 APPROVED 2026-11-27 – C3 closed** (follow-up of the G1 findings included, 431/431). |
| Specification | `docs/sprints/FinancialReports.md` (revised 2026-11-26; kept consistent with this plan) |
| Readiness review | Accepted by the user 2026-11-26 with decisions D1–D13 and mandatory requirements R1–R5 |
| Scope | **APIs only** (D5): report foundation, statement layouts (CRUD / reset / validate), Trial Balance, Profit and Loss, Balance Sheet, General Ledger, Account Ledger. **Not in C3:** screens / menu / viewer / export (C6), comparatives, cash flow and CF layouts (C4) |
| Author | admin@nexroa.com · © 2026 NEXORA |

## 0. Dependency status: C2

Verified from the project records (not inferred from a test result):

| Record | Content |
|---|---|
| User message 2026-11-26 | "C2 is now **formally approved** … C2 is closed. Do not make any additional C2 changes unless specifically requested." GetHead decision: neither option for now |
| `Phase3_Implementation_Plan.md` §17, row *C2 remediation* (line 455) | "**C2 formally approved and closed by the user 2026-11-26 (385/385). C3 not authorised yet.**" |
| `context.md` line 205 | "**C2 FORMALLY APPROVED AND CLOSED 2026-11-26** (no further C2 changes unless requested); do NOT start C3 before the user's explicit approval." |
| `Phase3_C2_GetHead_Benchmark.md` | Status closed; user decision recorded |

**C2 remediation and final approval are complete; C3 is not blocked by them.** C3 is blocked only by its own gate G1
(this plan and the decisions in §7).

**X13 – resolved (2026-11-26).** The 126 dead-lettered reference events found in this review were analysed and fixed in
separately approved follow-ups, all verified with the complete runtime suite including outage tests:

| Follow-up | Result | Snapshot |
|---|---|---|
| C2 follow-up X13: root cause (C1 `xmin` row version on the company row + parallel chart consumers; removed by C2 D7), Fix A (sync requests keep the latest time), Fix B (outdated events request a re-read), Development-only sync pause, all 126 replayed and verified | 394/394 | `YOA-pre-P3-C2F-20261126-162045.zip` |
| Plan 1: reference-data reconciliation (chart, calendar, parties; kind `Reference`; automatic re-read) | 402/402 | `YOA-pre-P3-X13R4-20261126-174821.zip` |
| Plan 2: one lock order (company row first) – no deadlock between events and re-reads | 404/404 | `YOA-pre-P3-X13R2-20261126-184744.zip` |
| Plan 3: organisation re-sync with the Reporting service token; organisations reconciled | 408/408 | `YOA-pre-P3-X13R1-20261126-195214.zip` |

Consequences for C3: the reference data statements use (accounts, groups, periods, parties, organisation units) is now
reconciled every 30 minutes and repaired automatically; a reference difference shows as `reconciliationStatus = Drift`
in every report answer until the re-read is confirmed (FR-32). Remaining accepted limits (readiness review 2026-11-26):
a reference row present only in Reporting stays reported (it never appears in reports – they start from ledger rows);
year status is not compared (C3 uses periods); reference events of one company are serialised.

## 1. Approved decisions and where they are implemented

| # | Decision (approved 2026-11-26) | Implemented in |
|---|---|---|
| D1 | One read-only `REPEATABLE READ` transaction per report | `ReportSession` (§3.3); scope of the snapshot in §3.5 |
| D2 | One mandatory parameterised branch-scope helper, fail closed; negative isolation tests for every endpoint | `ReportScope` + `ReportCommand` (§3.3); FR-30 |
| D3 | 503 `dependency_unavailable` + Q1 message | `ReportGate` (reuses the C2 `NotReadyMessage` constant – read only, no C2 change) |
| D4 | 413 mapped locally | `ReportTooLargeException` + Reporting exception filter (§3.4) |
| D5 | APIs only; layout CRUD / reset / validation in C3; comparatives in C4 | §2; `comparative` refused (`report.parameter_unsupported`) |
| D6 | Spec parameters + `group:{depth}`; Engine comparison where supported | Spec §1.3 / §1.6; FR-10, FR-20 |
| D7 | Foreign `unitIds` → 403 `data_scope.denied` | `ReportScope.Resolve` |
| D8 | Layout trees for review; not seeded before approval | Seed files only after **gate G2** |
| D9 | Lazy loading; 503 with retry; no duplicate loads | `ReportGate` → `ReportingCompanyGuard` (tracks the company; sync worker loads under row lock; `ux_rebuild_runs_running`); FR-04 |
| D10 | Serve during drift with the status | `meta.reconciliationStatus`; FR-31 |
| D11 | Projection reconciliation + tests; no runtime report-vs-Engine | Tests FR-10..FR-13, FR-20 |
| D12 | C2 checksum unchanged; full-column equivalence tests | FR-28 |
| D13 | Offset paging + 5 000 cap | Ledger reader |
| R1 | Dead letters and freshness semantics verified | §3.5, §3.6; FR-23 |
| R2 | Ledger-first, no dropped rows | §3.2; Account Ledger rule §3.7; FR-22 |
| R3 | Collation documented and tested | Spec §1.2.7; deployment note at close-out; FR-24 |
| R4 | Consistent during posting and rebuild | D1; FR-25, FR-26 |
| R5 | Equivalent before / after rebuild | FR-27, FR-28 |

## 2. Code affected

### 2.1 Within the C3 scope (Reporting service, new or C3-owned code)

| Area | Change |
|---|---|
| Reporting Application `ReportingCatalogs.cs` | Add permissions `reports.statements.view`, `reports.ledger.view`, `reports.layout.view`, `reports.layout.configure`; setting `reports.statement.standard` (additions only) |
| Reporting Domain / Application / Infrastructure / Api | New report and layout components (§3.1) |
| `ReportingDbContext` / mappings | `DbSet`s and mappings for the two layout tables (additions only) |
| `ReportingInfrastructure.cs`, `Program.cs` | Registrations; options `LayoutFiles`, `InteractiveMaxRows` (validated); local 413 filter |
| `appsettings.json` (Reporting) | `Reporting:LayoutFiles`, `Reporting:InteractiveMaxRows` |
| Migration | `StatementLayouts` (§4) |
| Tests | New `FinancialReports.Tests.ps1`; register the suite in `Invoke-RuntimeTests.ps1` |

### 2.2 Changes outside the C3 scope – reported separately, **each needs its own approval**

| # | Change | Where | Why | Status |
|---|---|---|---|---|
| E1 | RP-01 expected Reporting permission list extended by the four new keys | `tests/runtime/ReportingProjections.Tests.ps1` (C1 suite) | RP-01 asserts the exact list; without the update it fails. The assertion is widened, not weakened | Proposed – needs approval |
| E2 | Fix of the reference-projector concurrency defect (X13) | Reporting C1/C2 reference event path | 126 dead-lettered reference events | **Done** as the separately approved C2 follow-up X13 and Plans 1–3 (§0) – not part of C3 |
| E3 | Company-scoped failure ledger written by the consumers (X3 option B) | Reporting C2 consumer path | Robust dead-letter attribution | Not planned – only if chosen |
| E5 | Runtime test: a service token is refused by User Administration `PermissionService`, `ApproverCheck` and the REST API (security gap from the readiness review – today verified by code reading only) | New test case in `tests/runtime/ReportingReferenceSync.Tests.ps1` (RS-15) | Proof that the Plan 3 opening stays limited to two organisation reads | Proposed with G1 – test only, no code change |
| E4 | Default statement standard from the company chart profile (X4 option) | Contracts `account_lookup.proto` + Accounting Configuration + Reporting projection | Follow the chart's standard | Not planned – only if chosen |

**Not changed by C3:** Accounting Engine, Accounting Configuration, User Administration (menus are C6), Identity,
Audit, BuildingBlocks, Contracts, Gateway (`/api/v1/reports/*` already routed), frontend (C6), the closed C2 code
paths (consumers, rebuild, reconciliation, freshness worker, checksum).

## 3. Design

### 3.1 New components

| Layer | Component | Purpose |
|---|---|---|
| Domain | `Layouts/StatementLayout`, `StatementLayoutLine`, `LayoutKinds`, `LineKinds`, `Signs`, `LayoutFormula` | Aggregate with row version; copy from standard; replace lines; formula parsing and cycle check |
| Application | `Reports/ReportGate`, `ReportScope` (port `IReportScopeResolver`), `ReportMeta` | Gate order (spec §1.2.1), D2 / D7, envelope |
| Application | `Reports/Balances/IBalanceReader` | Cumulative and movement totals per account / unit / class |
| Application | `TrialBalance`, `ProfitAndLoss`, `BalanceSheet`, `GeneralLedger`, `AccountLedger` | Queries, validators, handlers |
| Application | `Layouts/LayoutService`, `LayoutValidator`, `StatementEvaluator` | Spec §1.1 |
| Infrastructure | `Reports/ReportSession` | `BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY` on the context connection |
| Infrastructure | `Reports/ReportCommand` | The only way to create report SQL; requires a `ReportScope`; refuses SQL without a `{scope:alias}` placeholder |
| Infrastructure | `Reports/BalanceReader`, `LedgerReportReader` | SQL (§3.2) |
| Infrastructure | `Reports/DeadLetterReader` | Company-scoped dead-letter summary (§3.6; only if X3 option A is approved) |
| Infrastructure | `Layouts/LayoutSeeder` | Start-up loader (seed files after G2) |
| Api | `ReportsController`, `LayoutsController`, `ReportExceptionFilter` | Endpoints, local 413 |

### 3.2 Calculation SQL (sketch; every statement carries `{scope:alias}` and bound parameters)

Cumulative balance as of `@d` per account (and unit for branch columns), all classes – ledger-first (R2):

```sql
WITH p AS (SELECT id, end_date FROM reporting.financial_periods WHERE organization_id = @org)
SELECT b.ledger_account_id, b.organization_unit_id, sum(b.debit_total) AS debit, sum(b.credit_total) AS credit
FROM reporting.period_balances b JOIN p ON p.id = b.period_id AND p.end_date <= @d            -- whole known periods
WHERE b.organization_id = @org {scope:b}
GROUP BY 1, 2
UNION ALL
SELECT l.ledger_account_id, l.organization_unit_id, sum(l.debit), sum(l.credit)
FROM reporting.ledger_lines l LEFT JOIN p ON p.id = l.period_id
WHERE l.organization_id = @org {scope:l} AND l.posting_date <= @d
  AND (p.end_date > @d OR p.id IS NULL)                     -- partial period, and rows of periods not yet synchronised
GROUP BY 1, 2
```
Note: a balance row of an unknown period is never joined in the first part (inner join), and its rows are taken from
`ledger_lines` by posting date in the second part – so nothing is dropped and nothing is counted twice.

Movement over a period range (first / last period start dates), optional class filter:

```sql
SELECT b.ledger_account_id, b.organization_unit_id, sum(b.debit_total), sum(b.credit_total)
FROM reporting.period_balances b JOIN reporting.financial_periods p ON p.id = b.period_id
WHERE b.organization_id = @org {scope:b} AND p.start_date BETWEEN @first_start AND @last_start
  AND (@classes IS NULL OR b.journal_class = ANY(@classes))
GROUP BY 1, 2
UNION ALL   -- rows whose period is not synchronised: by posting date inside the range
SELECT l.ledger_account_id, l.organization_unit_id, sum(l.debit), sum(l.credit)
FROM reporting.ledger_lines l LEFT JOIN reporting.financial_periods p ON p.id = l.period_id
WHERE l.organization_id = @org {scope:l} AND p.id IS NULL AND l.posting_date BETWEEN @range_start AND @range_end
  AND (@classes IS NULL OR l.journal_class = ANY(@classes))
GROUP BY 1, 2
```

Accounts are joined **after** aggregation with `LEFT JOIN reporting.accounts` – an account id without a reference row
is kept with `isUnsynchronised = true` (code `?`, name "Account not yet synchronised"); statements place it on
`UNCLASSIFIED`.

Ledger lines (D13): `count(*)` first (413 above the cap); opening per account in one grouped query (cumulative query
with `@d = from − 1` and the account filter); lines ordered by `account code (unsynchronised last), posting_date,
journal_number, line_no, gl_entry_id`; running sum via a window over the bounded range, then `OFFSET / LIMIT`;
`LEFT JOIN` accounts, parties, organizations.

### 3.3 Session and scope (D1, D2)

```
ReportGate.RunAsync(family, unitIds, work):
  permission → ReportingCompanyGuard.ActiveCompanyAsync (tracks → lazy load)
  → status Live | Rebuilding, else 503
  → scope = ReportScope.Resolve(dataScope, unitIds)        (403 data_scope.denied / fail closed)
  → settings read (external, §3.5)
  → using session = ReportSession.Begin()                   (REPEATABLE READ READ ONLY)
  → snapshot reads: company row, layout, balances / lines, dead-letter summary (§3.5)
  → commit (read-only) → answer
```
`ReportCommand.Create(session, scope, sql)` replaces `{scope:alias}` by `AND alias.organization_unit_id =
ANY(@scope_units)` (company-wide without `unitIds`: empty) and binds `@scope_units`. A statement without the placeholder
throws – fail closed. Scope resolution failure, ignored scope outside a sanctioned system call, or an empty unit set of a
branch-limited caller → 403 `data_scope.denied`.

### 3.4 Errors (local, D4)
`ReportTooLargeException(rowCount, limit)` → 413 (body in spec §1.8). All other errors through the shared handler.

### 3.5 Metadata sources and snapshot coverage (D1)

| Field | Source | Read inside the Reporting `REPEATABLE READ READ ONLY` snapshot? | Time / consistency semantics |
|---|---|---|---|
| `companyId` | Active organisation of the request (token / session) | n/a (request input) | – |
| `generatedAt` | Reporting application clock (`TimeProvider`) when the answer is built | No | Application clock |
| Report rows, totals, check rows | `ledger_lines`, `period_balances`, `accounts`, `account_groups`, `financial_periods`, `parties`, `organizations` | **Yes** | One snapshot – consistent with each other |
| `layoutId`, `layoutVersion`, `layoutSource`, `unclassified` | `statement_layouts` / `_lines` | **Yes** | Same snapshot |
| `standardCode` (which standard applies) | Setting `reports.statement.standard` from the Configuration service (cached settings provider) | **No** – read before the snapshot | Cache semantics of the settings provider; the layout chosen with it is then read in the snapshot |
| `dataAsOf` | `reporting_companies.last_posted_at` | **Yes** | Written in the same transaction as the lines it describes |
| `ledgerLineCount` (used for `pendingPostings`) | `reporting_companies.ledger_line_count` | **Yes** | Same transaction as the lines |
| `engineLineCount` (used for `pendingPostings`) | `reporting_companies.engine_line_count` = Engine `GetHead.entry_count` written by the freshness probe | The **column** is read in the snapshot, but its **value is an independent sample of the Engine** taken at `engineCheckedAt` | Engine state at the last successful probe, not at the snapshot |
| `pendingSince` (used for `lagSeconds`) | `reporting_companies.pending_since` | Yes (column) | Set by the probe with the Reporting **database** clock (`now()`) |
| `engineCheckedAt` | `reporting_companies.engine_checked_at` | Yes (column) | Reporting database clock at the last successful probe; unchanged while the Engine is down |
| `reconciliationStatus`, `lastReconciledAt` | `reporting_companies` | **Yes** | Result of the last finished reconciliation run (up to 30 min old) |
| `warnSeconds` (used for `stale`) | Setting `reports.freshness.warn-seconds` (Configuration service, cached) | **No** | Cache semantics |
| `deadLetters` (X3) | `wolverine.wolverine_dead_letters` in the same `nexora_reporting` database | **Yes**, if read through the session (same database) | State of the dead-letter store at the snapshot; written by Wolverine independently of projection transactions, so it says nothing about rows not yet attempted |
| `referenceDataPending` | Derived from the snapshot rows | **Yes** | – |
| `branchFiltered`, `unitIds` | Data scope (User Administration, cached / gRPC) + request | **No** – resolved before the snapshot | Scope at request time |

The snapshot guarantees consistency **only among Reporting tables**. It does not make the Engine sample
(`engineLineCount`), the settings or the data scope part of that snapshot.

### 3.6 Freshness definitions and gap detection (R1)

Timestamps – **never compared with each other or treated as interchangeable**:

| Timestamp | Meaning | Clock |
|---|---|---|
| Engine `journals.posted_at` → Reporting `ledger_lines.posted_at` → `reporting_companies.last_posted_at` | Journal posting time, taken when the posting starts, before commit | Engine application clock |
| Engine `gl_entries.created_at` → `GetHead.last_posted_at` → `reporting_companies.engine_last_posted_at` | GL row creation time (a separate, slightly later reading of the same clock – 33 µs to 1.5 ms later on local data), before commit | Engine application clock |
| `engine_checked_at`, `pending_since` | Probe times | Reporting **database** clock |
| `generatedAt`, the `now` of `lagSeconds` | Answer time | Reporting **application** clock |

`engine_last_posted_at` is **not** used by any C3 report field (it is GL `created_at`; `dataAsOf` is journal `posted_at`).

Definitions (unchanged C2 behaviour, `ReportingCompany.FreshnessAt`):

| Field | Calculation |
|---|---|
| `dataAsOf` | `last_posted_at` = max `posted_at` of the applied GL rows; null before the first row |
| `pendingPostings` | `max(0, engine_line_count − ledger_line_count)` where `engine_line_count` is **`GetHead.entry_count`** (count of the company's `gl_entries`); 0 until the first successful probe |
| `lagSeconds` | `pendingPostings > 0` and `pending_since` set → `generatedAt − pending_since` in whole seconds (≥ 0); else 0 |
| `stale` | `lagSeconds > reports.freshness.warn-seconds` (120 by default) |
| `engineCheckedAt` | `engine_checked_at` |

Limits of count-based gap detection (documented in the spec and covered by FR-23):
1. It compares **counts**, sampled at different times: a missing row and an extra (tampered) row cancel out; a row
   applied after the probe can make the difference temporarily 0 (clamped).
2. It sees only GL rows: dead-lettered **reference** events (accounts, groups, periods, parties – the 126 local cases)
   and dead-lettered `OpenItemChangedV1` are invisible to it.
3. It lags by up to one probe interval (30 s) and freezes while the Engine is down (`engineCheckedAt` shows it).
4. `dataAsOf` is not a completeness watermark: an older posting can still be pending while a newer one is applied.

Authority for completeness stays the reconciliation (balances per account / branch / period, GL row count, open items)
every 30 minutes; since X13 Plan 1 / 3 it also reconciles the reference data (chart, calendar, parties, organisation units) and requests the re-read on drift, so limit 2 is covered by reconciliation within 30 minutes.

**Dead-letter counting (X3 – proposed, not approved).** Facts: Wolverine stores the dead letter in
`wolverine.wolverine_dead_letters` (same database) with `message_type`, exception, `archived_at` and the **binary
envelope** in `body`; the event JSON (with `organizationId`) is embedded in that envelope (verified: 126 of 126 bodies
contain `"organizationId":"<id>"`), but there is no company column.
- **Event types counted:** every event the Reporting service consumes – ledger: `LedgerEntriesPostedV1`,
  `OpenItemChangedV1`; reference: `AccountGroupChangedV1`, `LedgerAccountCreatedV1`, `LedgerAccountUpdatedV1`,
  `LedgerAccountStatusChangedV1`, `FinancialYearCreatedV1`, `FinancialYearStatusChangedV1`,
  `FinancialPeriodStatusChangedV1`, `PartyCreatedV1`, `PartyUpdatedV1`, `PartyStatusChangedV1`,
  `OrganizationCreatedV1`, `OrganizationUpdatedV1`, `OrganizationStatusChangedV1`; not archived (`archived_at IS NULL`).
- **Never global for ordinary users:** a platform-wide count is cross-company operational information and is not
  exposed in report answers.
- **Option A (recommended):** company-scoped summary `meta.deadLetters = { ledger: n, reference: m }` for the active
  company only, matched by extracting `"organizationId":"<active company>"` from the stored body text in one
  `DeadLetterReader` (read-only, Reporting-owned table). Limitation: depends on Wolverine's storage format (body =
  envelope with JSON payload); if the format changes, FR-23 fails and the field is reported as `unknown`, never as 0.
- **Option B:** a Reporting-owned failure record `(company, event type, event id)` written by the consumers when they
  give up – robust, but changes the closed C2 consumer path (E3, separate approval).
- **Option C:** no dead-letter field in report answers; rely on `pendingPostings`, `stale` and reconciliation; dead
  letters visible only on the existing service dead-letter screen for administrators.

### 3.7 Account Ledger and unknown accounts (R2)

| Case (for `accountId`, and each id in `accountIds` of the General Ledger) | Answer |
|---|---|
| Account exists in `reporting.accounts` | Normal answer (also when it has no rows in the range / scope) |
| Account not in `reporting.accounts`, but ledger rows with that `ledger_account_id` exist **within the caller's effective scope** | 200 with the rows; account details are placeholders (`code` `?`, `name` "Account not yet synchronised", `normalBalance` null, `isUnsynchronised = true`); `meta.referenceDataPending = true` |
| Neither an account reference nor any ledger row in the caller's effective scope | 404 `Ledger account` |

Existence is checked inside the caller's scope, so a branch-limited user cannot learn that an unsynchronised account
has postings in other branches (the 404 is the same as for an id that does not exist). The chart sync for the unknown
account was already requested by the ledger consumer (C2).

## 4. Database migration proposal (Reporting only)

Migration `StatementLayouts` (timestamp fixed at implementation; not created or applied until G1):

`statement_layouts` – as spec §1.1.7: PK `id`; `ck_statement_layouts_kind` (`BS`,`PL`,`CF`);
`ck_statement_layouts_standard` (`IFRS`,`IND_AS`); `ux_statement_layouts_company_kind` (`organization_id`,
`statement_kind`) WHERE `organization_id IS NOT NULL AND active`; `ux_statement_layouts_standard` (`standard_code`,
`statement_kind`, `version`) WHERE `organization_id IS NULL`; FK `source_layout_id` → `statement_layouts(id)` ON DELETE
RESTRICT; row version `xmin`.

`statement_layout_lines` – as spec §1.1.7, with **database-level parent integrity**:
- PK `id`;
- `ux_statement_layout_lines_layout_id_id` UNIQUE (`layout_id`, `id`) – target of the composite key;
- **`fk_statement_layout_lines_parent` FOREIGN KEY (`layout_id`, `parent_line_id`) REFERENCES
  `statement_layout_lines` (`layout_id`, `id`) ON DELETE CASCADE** (MATCH SIMPLE: a root line with
  `parent_line_id IS NULL` is not checked) – a parent from another layout is impossible in the database;
- `ck_statement_layout_lines_not_own_parent` CHECK (`parent_line_id IS NULL OR parent_line_id <> id`);
- FK `layout_id` → `statement_layouts(id)` ON DELETE CASCADE;
- `ux_statement_layout_lines_layout_code` UNIQUE (`layout_id`, `code`); `ck_…_kind`, `ck_…_sign`;
- longer cycles (A → B → A) and the depth limit (≤ 6) are checked by `LayoutValidator` before save (a recursive check
  constraint is not possible in PostgreSQL without a trigger; a trigger is not proposed).

No change to existing tables; **no new index on `ledger_lines` / `period_balances`** (existing indexes cover the queries;
verified with `EXPLAIN` in S9 – any needed index is proposed to the user, not added silently). No data step; seeds by the
start-up seeder after G2. Down migration drops both tables.

## 5. Implementation sequence and dependencies

| Step | Work | Depends on | Gate |
|---|---|---|---|
| S0 | User approves this plan, the revised spec and the decisions in §7 that are needed before implementation (X1–X13, E1); then pre-C3 snapshot `YOA-pre-P3-C3-*` | – | **G1** |
| S1 | Permissions and setting registration; options; (E1 if approved); (E5 test if approved) | S0 | |
| S2 | Report foundation: `ReportGate`, `ReportScope`, `ReportCommand`, `ReportSession`, meta (§3.5), local 413, `DeadLetterReader` (per X3) | S1 | |
| S3 | `BalanceReader` (cumulative / movement / unknown period / unknown account) | S2 | |
| S4 | Trial Balance | S3 | |
| S5 | General Ledger and Account Ledger (incl. §3.7) | S2, S3 | |
| S6 | Layout migration, domain, validation, CRUD / reset / validate APIs, audits; **seed files written and loaded only after G2** | S2 | **G2** – user approves the IFRS and Ind AS trees (spec §1.1.6), separately from G1 |
| S7 | `StatementEvaluator`; Profit and Loss and Balance Sheet | S3, S6 | |
| S8 | Runtime suite `FinancialReports.Tests.ps1` (§6) | S4–S7 | |
| S9 | Performance check (synthetic company ≈ 100 000 GL rows; EXPLAIN of every report query) | S4–S7 | findings reported |
| S10 | Close-out: Release + Debug non-incremental 0 / 0; frontend typecheck / lint / build / rule check (no frontend change expected); complete runtime suite with outage tests; docs; report; **stop for review** | S8, S9 | **G3** |

G2 was approved before S7 started, so S7 and FR-01 / FR-13 run against the seeded standards. X13 is resolved (§0); no follow-up runs before S1.

## 6. Test matrix (`tests/runtime/FinancialReports.Tests.ps1`, runtime only – no unit tests)

| # | Area | Type | Scenario | Expected |
|---|---|---|---|---|
| FR-00 | Set-up | – | Companies (IFRS + Ind AS), branches B1 / B2, FY2026 / FY2027, postings in several periods / branches, reversal, opening journal, users (statements viewer, ledger viewer, layout configurer, branch-limited, no permission, other company) | Live, equal to the Engine |
| FR-01 | Layouts | positive | Seeds present as approved (G2); effective layout follows the setting | as approved |
| FR-02 | Layouts | negative / concurrency | Customise twice 409; stale row version 409; every validation code; standard read-only 409; other company's copy 404; reset; audits `Report`; **a line whose `parent_line_id` belongs to another layout is refused by the database** (direct SQL insert in the test → FK violation) and by the API (400 `layout.tree_invalid`) | as stated |
| FR-03 | Layouts | boundary | Account picked by no line | `UNCLASSIFIED`, warning; profit and check exact |
| FR-04 | Gate | boundary / concurrency | First request of an unloaded company: 503 + Q1 message + `Retry-After`; 5 parallel first requests → exactly one load run; `Rebuilding` served; non-financial organisation 400 | as stated |
| FR-05 | Parameters | negative | Every 400 code; unknown period 404; `comparative` refused | codes |
| FR-10 | TB | equivalence | vs Engine TB: as-of (period start / mid / end / year end), single period, `account` and every `group:{d}`, company-wide and per unit, include-zero, inactive account, opening-difference flag | identical |
| FR-11 | TB | equivalence | Range mode across a year end vs Engine-derived SQL; branch columns sum to totals | identical |
| FR-12 | P&L | equivalence | Profit vs Engine SQL (Closing excluded) before / after year close and after re-open; `level=account`; branch columns | identical |
| FR-13 | BS | equivalence | Check 0 before / after year close; `CurrentProfit`; IFRS and Ind AS | as stated |
| FR-20 | Ledgers | equivalence | GL / account ledger vs Engine ledger across pages; party filter; journal ids | identical |
| FR-21 | Ledgers | boundary | 5 000 lines allowed; 5 001 → 413 with `rowCount` / `limit` | as stated |
| FR-22 | Ledger-first | boundary | Account / year events held back (their Reporting queues unbound, restored in `finally`), then a posting to the new account in the new year: **(a)** TB shows the row on an unsynchronised account line, `referenceDataPending`; **(b)** P&L / BS put it on `UNCLASSIFIED`, profit and check exact; **(c) Account Ledger with that `accountId` → 200, rows, placeholder details, `isUnsynchronised = true`**; **(d) General Ledger with `accountIds` = that id → same**; **(e) Account Ledger with a random id (no account, no rows) → 404**; **(f) branch-limited user whose scope has none of the rows → 404** for the unsynchronised id; (g) after the events are released: correct names, classification, line placement; flags cleared | as stated |
| FR-23 | Dead letters / freshness | negative | **(a)** `LedgerEntriesPostedV1` of company A dead-lettered (queue held, poisoned copy delivered): `pendingPostings` > 0 within one probe, `stale` after the threshold, reconcile → Drift; **(b)** per X3: option A – `meta.deadLetters.ledger` = 1 for company A and **0 for company B** (no cross-company information); option C – no field; **(c)** a dead-lettered **reference** event (account renamed) leaves `pendingPostings` = 0 – documents limit 2; **(d)** `dataAsOf` newer than a still-pending older posting – documents limit 4; **(e)** `engineCheckedAt` frozen while the Engine is down; **(f)** replay → current, flags cleared; dead letters created by the test are removed afterwards | as stated |
| FR-24 | Ordering | equivalence | Both databases have the same collation and provider; ledger order equals the Engine order (several journals on one date, journal numbers of different length) | identical |
| FR-25 | Concurrency | concurrency | Posting loop while TB / BS / GL are requested repeatedly | every answer internally consistent |
| FR-26 | Concurrency | concurrency | Reports during the paused rebuild and right after the swap | equal to the baseline |
| FR-27 | Rebuild | equivalence | Every endpoint and mode before / after a rebuild | identical except `generatedAt`, `dataAsOf`, `pendingPostings`, `lagSeconds`, `stale`, `engineCheckedAt` |
| FR-28 | Rebuild | equivalence | Every column of `ledger_lines` / `period_balances`, live vs rebuilt | identical |
| FR-30 | Isolation | negative | For **each** endpoint (trial-balance, profit-and-loss, balance-sheet, general-ledger, account-ledger, layouts GET / GET by id / validate / customise / PUT / reset): branch user sees only own units; foreign `unitIds` 403; no-permission 403; another company invisible (404 / own data only); layout configure 403 for a branch user (if X5 approved); **unsynchronised-account existence not disclosed across branches (FR-22 f)**; **dead-letter metadata never shows another company's count (FR-23 b)**; scope unavailable → 403 (fail closed) | as stated |
| FR-31 | Drift | positive | Tampered projection → Drift; reports served with the status | as stated |
| FR-32 | Reference drift | positive | A damaged reference row (account classification) → reconciliation `Drift` with a `Reference` difference; reports served with `reconciliationStatus = Drift`; after the automatic re-read and the next reconciliation `Matched` and the statement line placement correct | as stated |
| FR-40 | Outage | outage | Engine stopped: reports served, `engineCheckedAt` frozen, `stale` later; Configuration stopped: standard and warn-seconds from cache / default; User Administration stopped + unknown organisation: 503 | as stated |
| FR-41 | Outage | outage | Reporting restarted during a request burst | no partial answers; correct afterwards |

Outage cases with `-IncludeOutageTests`. The complete suite (all existing suites + FR) runs at close-out. Tests that
unbind queues or create dead letters restore the broker bindings and remove their own dead letters in `finally`.

## 7. Decisions still requiring the user's approval (all **proposed**, none approved)

Gate **G1** covers this plan and every decision below except the layout trees; gate **G2** covers only the IFRS and
Ind AS layout trees (spec §1.1.6).

| # | Question | Recommendation (proposed) |
|---|---|---|
| X1 | `Heading` lines: caption only (no amount), totals as explicit `Total` lines | Caption only |
| X2 | Ledger ranges: `periodFrom` / `periodTo` **or** `from` / `to` dates (the Engine ledger uses dates) | Accept both (exactly one pair) |
| X3 | Dead-letter metadata in report answers: A company-scoped summary from the stored body (format-dependent), B Reporting failure ledger (changes the C2 consumer path – E3), C none in reports | **A**, with B as a later hardening; never a global count for ordinary users |
| X4 | Effective standard: setting `reports.statement.standard` (default `IFRS`) as specified, or default from the company chart profile (E4) | Setting as specified |
| X5 | Layout customise / edit / reset need full-company scope (403 for branch users) | Yes |
| X6 | Standard layouts at classification granularity (Ind AS expense lines and equity lines combined); detail through company copies | Accept for Phase 3 |
| X7 | Statement `level`: `line` / `account`; TB `account` / `group:{depth}` | As proposed |
| X8 | Ledger balances debit-positive (Engine-comparable) with `normalBalance` | As proposed |
| X9 | P&L range may span financial years (Closing excluded) | Allowed |
| X10 | `Faulted` companies answer the same 503 Q1 message | As proposed |
| X11 | FR-22 / FR-23 temporarily unbind Reporting queues and create dead letters (restored / removed in `finally`) | Accept |
| X12 | Account Ledger unknown-id rule of §3.7 (existence checked within the caller's scope) | As proposed |
| X13 | The 126 dead-lettered reference events | **Resolved – close** (C2 follow-up X13 and Plans 1–3, §0; 408/408) |
| E1 | RP-01 expected permission list extended (C1 test file) | Approve |
| E5 | Runtime test RS-15: a service token is refused by User Administration `PermissionService`, `ApproverCheck` and the REST API | Approve (test only) |
| S-1 | Security sign-off for X13 Plan 3: User Administration accepts the Reporting service token for `GetOrganization` / `GetDescendants` only, with `admin.organization.view`; Identity client `nexora-reporting` holds that permission | Sign off |
| A-1 | Accept the remaining risks of the readiness review: reconciliation fails without claiming drift while a source is down; a Reporting-only reference row stays reported; year status not compared; reference events of one company serialised; first load needs User Administration (optional fixes R2 / R3 / R5 later) | Accept |

## 8. Technical risks and unresolved conflicts

| # | Risk / conflict | Mitigation / status |
|---|---|---|
| K1 | Reference-projector concurrency defect (X13) | **Closed** – fixed and verified (§0) |
| K2 | X3 option A depends on Wolverine's dead-letter storage format | FR-23 detects a format change; field becomes `unknown`, never 0 |
| K3 | Count-based freshness cannot prove completeness (§3.6 limits) | Reconciliation remains authoritative and now includes reference data (X13 Plan 1 / 3); the remaining limits are those of a count compared every 30 s |
| K4 | Report SQL without scope | `ReportCommand` refuses it; FR-30 per endpoint |
| K5 | Production collation differs | Deployment requirement; FR-24 |
| K6 | Long snapshots on large reports | 5 000-row cap; aggregated balances; S9 measurements |
| K7 | Layout seed content not approved in time | G2 separate; S7 testable with API-created layouts |
| K8 | Settings / data scope are read outside the snapshot | Documented (§3.5); a setting change during a request affects only that request's layout choice |

## 9. Close-out and reporting
After S10: changed files, implementation summary, every FR result, complete runtime suite with outage tests, builds,
frontend checks, performance findings, remaining risks; checkpoint row in `Phase3_Implementation_Plan.md` §17,
`Phase3_Overview.md` §7, `Local_Development_Setup.md` (suite, collation requirement), `context.md`. **Stop and wait for
the user's review; C4 is not started without approval.**

## 10. S9 performance check (2026-11-26)

Method: a synthetic company inserted into the live reporting store **inside one transaction that was rolled back** –
100 000 ledger lines over 12 periods, 60 accounts, 3 branches, 200 parties, balances aggregated, `ANALYZE`; every report
query of `SqlReportReader` run with `EXPLAIN (ANALYZE, BUFFERS)` (local PostgreSQL 18, shared with ≈ 120 other test companies).

| # | Query (report) | Plan | Time |
|---|---|---|---|
| Q1 | Cumulative as of 15 Dec, company-wide (TB as of, BS) | balances: seq scan of the small table; partial period: seq scan of the company's lines | 31 ms |
| Q2 | Cumulative, one branch (scope predicate) | bitmap on `ix_ledger_lines_organization_id_organization_unit_id` | 14 ms |
| Q3 | Movement Jan–Dec, Regular + Opening (P&L, TB range) | balances join; unknown-period branch is an anti-join over the company's lines (0 rows) | 32 ms |
| Q4 | Ledger totals, whole year, all accounts (GL count before the cap) | parallel seq scan | 196 ms |
| Q5 | Account ledger page (one account, one month) | parallel seq scan – the account id was a sub-select in the test; the service binds it as a parameter, which matches `ix_ledger_lines_ledger` (as Q6 / Q8 show) | 142 ms |
| Q6 | General ledger page (one week ≈ 1 900 lines) | index range on `ix_ledger_lines_ledger`, window, sort | 9 ms |
| Q7 | Opening with a party filter | `ix_ledger_lines_organization_id_party_id` | 0.5 ms |
| Q8 | X12 existence | index-only scan | 0.03 ms |

Findings (no change made – reported for G3): every query is below 200 ms at 100 000 lines. Q1 / Q3 / Q4 read the company's
lines sequentially (partial period, unknown periods, whole-year totals) and grow linearly – about 2 s at 1 million lines.
Possible later hardening, each a separate decision: answer the unknown-period part from `period_id NOT IN (known periods)`
with the `(organization_id, period_id)` index, and take whole-year ledger totals from `period_balances` when no party filter
is given. Not needed for the current volumes.
