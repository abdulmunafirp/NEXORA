# Phase 3 – Checkpoint C11 Execution Task Plan: Management Dashboard

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 16, **C11** |
| Status | **G1-C11 APPROVED 2026-11-30** ("C11 approved all recommendations": K1–K16 as recommended, E-C11-1..4 approved). **Implemented 2026-11-30. G3-C11 APPROVED 2026-11-30 – C11 closed** (deviations D-C11-1..10 accepted; findings F-C11-1 / F-C11-2 fixed). Gates: **G1-C11** (this plan, `docs/sprints/ManagementDashboard.md`, decisions K1–K16 of §7, cross-service items E-C11-1..4), **G3-C11** (review of the result) |
| Specification | `docs/sprints/ManagementDashboard.md` (new, draft) |
| Depends on | C3 / C4 (Trial Balance, Profit and Loss, Cash Flow, General Ledger), C5 (ageing, journal register), C6 (report viewer, URL parameters) – all closed. **C10 moved to the backlog (user, 2026-11-30)** – C11 does not depend on it |
| Scope | Reporting dashboard endpoint with a date range and permission; App dashboard on the Overview page with the date filter, Needs attention and `recharts`; runtime suite. **Not in C11:** background exports (backlog), budgets / targets, previous-range comparison, saved layouts, automatic refresh |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-11-30, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Reporting has the report gate (`ReportGate`: ready company, `ReportScope`, snapshot) and readers `CumulativeAsync` (any date: whole periods from `period_balances` + rows of the open period from `ledger_lines`), `PeriodsAsync`, `AccountsAsync`, sub-ledger `OpenItemsAtAsync` / `ControlBalancesAsync` / `RegisterAsync` | Balances, ageing and recent postings reuse them |
| F2 | `IReportReader.MovementAsync(from, to, classes)` counts **only whole periods** inside the range (plus rows without a period) – a partial period is left out | Day / week / cut-period movement needs a **new reader method** (`MovementByPointAsync`, §2.2) – additive, the existing method and the reports are not changed |
| F3 | `ledger_lines` index `ix_ledger_lines_register` (`organization_id`, `posting_date`, `journal_number`) | Date-range reads are indexed – no migration |
| F4 | `reporting.accounts.control_kind` holds `Cash` / `Bank` / `Receivable` / `Payable`; Accounting Configuration forces cash-flow category `Cash` for cash and bank | No hardcoded account codes |
| F5 | P&L rule: −Σ(debit − credit) of `INCOME` / `EXPENSE`, Regular + Opening classes; Cash Flow rule: category `Cash`, Regular movement, opening = before + Opening-class cash rows, closing = cumulative at the end | Same rules per chart point |
| F6 | `reports.dashboard.view` listed in the overview §4.5 but **not registered** | Registered in C11 (catalogue / count tests change) |
| F7 | App: `/` = `OverviewPage` (system health + environment cards, no permission); `recharts` not installed; report pages read their parameters from the URL; the report form endpoint returns the financial years and periods; Workflow `approvals/mine` and Engine `posting-exceptions` services exist in `domains/accounts` | Dashboard on the Overview page (K1); presets from the financial calendar; drill-down by URL; Needs attention reuses the services |
| F8 | Gateway route `/api/v1/reports/{everything}` exists | No gateway change |

## 1. Deliverables

1. Reporting: `GetDashboard` query, validator and handler (`Reports/Dashboard.cs`), `GET /api/v1/reports/dashboard`
   (action on `ReportsController`, K11), key `reports.dashboard.view`, options `Reporting:Dashboard`, new reader method
   `MovementByPointAsync`.
2. App `domains/dashboard`: `dateRangePresets.ts` (preset → from / to from the financial calendar), `DashboardFilterBar`,
   `dashboardService`, `useDashboard`, `ManagementDashboard`, cards (Needs attention, Cash and bank, Receivables /
   Payables, P&L trend, Cash flow trend, Recent postings), `chartTheme.ts`; Overview page shows it with the key (E-C11-1);
   Needs attention reuses `approvalService` / `postingExceptionService` (E-C11-4).
3. Dependency `recharts` (exact pinned version, MIT, `npm audit` checked) (E-C11-2).
4. `tests/runtime/Dashboard.Tests.ps1` DB-00..DB-13; runner registration; catalogue / count assertions (E-C11-3).
5. Docs: sprint file "as built", overview change log, implementation plan §17, context.md.

## 2. Design

### 2.1 API answer

```
DashboardDto(
  DateOnly From, DateOnly To, string Granularity,          // Day | Week | Period
  CashPositionDto? Cash,            // accounts[{id, code, name, kind, balance, change}], cashTotal, bankTotal, total, change
  AgeingSummaryDto? Receivables,    // asOf, bucketLabels, buckets[], unallocated, balance, topParties[{id, label, balance}], reconciliationFlagged
  AgeingSummaryDto? Payables,
  ProfitTrendDto? ProfitTrend,      // points[{label, from, to, periodId?, wholePeriod, income, expense, netProfit}], totals
  CashFlowTrendDto? CashFlowTrend,  // points[{label, from, to, periodId?, wholePeriod, openingCash, cashIn, cashOut, netChange, closingCash}], totals
  RecentPostingsDto? RecentPostings,// rows[{journalId, number, date, type, unitId, unitName, narration, amount, reversed}]
  IReadOnlyList<string> HiddenWidgets,
  ReportMeta Meta)
```

### 2.2 Chart points and the new reader method

`DashboardPoints.Build(from, to, periods, options)` → granularity by length (≤ 31 days Day, ≤ 92 Week, else Period;
limits from `Reporting:Dashboard`), point list cut at the range ends; a point is `wholePeriod` when it covers exactly
one accounting period. More than `MaxPoints` → `dashboard.range_too_long`.

`IReportReader.MovementByPointAsync(company, scope, points, classes, accountIds?)` – **one** query per call returning
(point index, account, journal class, debit, credit):
- whole-period points → `period_balances` of that period (the reports' source);
- other points → `ledger_lines` with `posting_date BETWEEN point.from AND point.to` (the General Ledger's source);
- points passed as two bound arrays (`from[]`, `to[]`, `whole_period_id[]`) joined with `unnest … WITH ORDINALITY`;
  branch scope through the existing `{scope:b}` / `{scope:l}` placeholders.

### 2.3 Handler (one snapshot)

1. Validate the range (`from ≤ to ≤ today`) → 400 `dashboard.range_invalid`; `ReportGate.OpenAsync(unitIds)`;
   `RegistersGate.EnsureReady` only when a ledger widget is visible.
2. Visible widgets: the controller evaluates the four report view keys with `IPermissionEvaluator.EvaluateAsync` (no
   denial audit for a hidden widget; `Unavailable` → 503) and passes them in the query – K3.
3. Cash: ids with control kind `Cash` / `Bank`; `CumulativeAsync(to)` and `CumulativeAsync(from − 1)` → balance and
   change per account (TB arithmetic).
4. Receivables / payables at `to`: the ageing steps of `GetAgeingHandler` for the totals (company basis and buckets,
   `AgeingCalculator`), top parties, reconciliation flag from `ControlBalancesAsync`; the closed handler is **not**
   changed (K5).
5. P&L trend: `MovementByPointAsync(points, Regular + Opening, INCOME / EXPENSE accounts)` → income, expense, net per
   point; totals = sum of points.
6. Cash flow trend: cash ids = category `Cash`; opening of the first point = `CumulativeAsync(from − 1)` on them;
   `MovementByPointAsync(points, Regular + Opening, cash ids)` → per point cash in / out (Regular debits / credits), net
   change, opening-class rows added to the point's opening; closing = opening + Opening-class rows + net change;
   next opening = previous closing (equals `CumulativeAsync` at each point end – DB-10 checks it).
7. Recent postings: `ISubledgerReader.RegisterAsync(from, to)` – one-row page for the total, then the last
   `RecentPostings` rows by offset, reversed to newest first; branch names through `UnitNamesAsync`.
8. `ReportGate.MetaAsync`.

Cost: about 8 queries per answer whatever the range (no per-point loop); DB-09 records the time.

### 2.4 App

- `dateRangePresets.ts`: pure functions (Today, Yesterday, This / Last week, This / Last month, This quarter, This / Last
  financial year, Custom) using the financial years and periods of the report form endpoint; weeks from Monday;
  never after today; FY / quarter presets disabled without a year containing today.
- `DashboardFilterBar`: antd `Select` of presets + `DatePicker.RangePicker` for Custom (future dates disabled), resolved
  dates shown, branch multi-select, Refresh; state in the URL (`range` or `from` / `to`, `unitIds`); last preset in
  local storage (try / catch, optional).
- Cards (≤ 30 lines per function, no nested ternaries): `NeedsAttentionCard` (not date-filtered; each part gated by
  `usePermissions().has`; own loading / error state), `CashCard`, `AgeingCard` (×2), `ProfitTrendCard`,
  `CashFlowTrendCard`, `RecentPostingsCard`; `StatusStrip` reused; `chartTheme.ts` from antd tokens (light / dark);
  axis labels by granularity; table fallback per chart; drill-down URLs with `toSearch(...)`.

## 3. Code affected

### 3.1 Within C11

`Api/src/Services/Reporting/*` (new `Reports/Dashboard.cs`, `Dashboard` options, controller action, catalogue entry,
**additive** reader method `MovementByPointAsync` in `IReportReader` / `SqlReportReader` – existing methods unchanged),
`App/src/domains/dashboard/*`, `tests/runtime/Dashboard.Tests.ps1`.

### 3.2 Changes outside C11 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C11-1** | App (closed Phase 1 screen) | `OverviewPage` renders `ManagementDashboard` above the platform cards when the user holds `reports.dashboard.view`; nothing else changes |
| **E-C11-2** | App dependencies | `recharts` (exact version, MIT) in `package.json` / lock file |
| **E-C11-3** | Test suites (closed checkpoints) | Expected Reporting permission catalogue and counts (RP-01, AZ-01 / AZ-02 counts, permission-matrix X6 list) updated for one key; runner registers the `Dashboard` suite |
| **E-C11-4** | App (closed Phase 2A / 2B services, read-only reuse) | `NeedsAttentionCard` calls the existing `approvalService.mine` (Workflow) and `postingExceptionService` (Engine) – no change to those services, their APIs or the closed screens |

No Engine, Accounting Configuration, User Administration, Workflow, Notification, Document, gateway or database change;
no migration; no new business setting.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P3-C11-*`, baseline build | – |
| S1 | Reporting: key, options, points builder, `MovementByPointAsync`, `GetDashboard` handler, endpoint | – |
| S2 | `Dashboard.Tests.ps1`, runner, catalogue / count updates (E-C11-3); Dashboard suite run | – |
| S3 | App: `recharts` (E-C11-2), presets and filter bar, cards, Needs attention (E-C11-4), Overview change (E-C11-1) | – |
| S4 | Builds (Release + Debug), frontend checks, complete suite with outage tests, docs; stop | **G3-C11** |

## 5. Test matrix (`tests/runtime/Dashboard.Tests.ps1`, runtime only)

| Id | Case |
|---|---|
| DB-00 | Set-up: `RT-` company with two branches, chart (cash, two bank accounts, receivable / payable control accounts, income, expense), year with ≥ 3 periods, postings on several days in several periods and branches (incl. today), invoices and part payments, a bank-to-bank transfer, a reversal; users: full, branch-limited, dashboard-only, no dashboard key, approver |
| DB-01 | Key `reports.dashboard.view` registered; no key → 403 (audited) |
| DB-02 | Cash / bank: balances equal the Trial Balance at `to`; change equals TB(`to`) − TB(`from − 1`) – for a period range and for "today" |
| DB-03 | Receivables / payables equal the ageing `Total` rows at `to`; bucket labels follow `reports.ageing.buckets` |
| DB-04 | P&L trend: financial-year range → Period points, each equal to the Profit and Loss of that period; one-week range → Day points, each equal to the General Ledger totals of the income / expense accounts for that day; totals = sum of points |
| DB-05 | Permissions per widget: dashboard key + receivables only → the other widgets `null` and listed in `hiddenWidgets` |
| DB-06 | Branch scope: branch user's figures equal the branch-filtered reports; a foreign `unitIds` → 403 |
| DB-07 | Range validation: missing dates, `from > to`, `to` after today → 400 `dashboard.range_invalid`; more than 36 periods → 400 `dashboard.range_too_long`; granularity Day (≤ 31 days), Week (32–92), Period (> 92); `meta` present |
| DB-08 (outage) | Engine stopped: dashboard still answers from the projections (200, `meta` present) |
| DB-09 | Performance note: response time for a financial-year and a one-day range recorded (no hard limit) |
| DB-10 | Cash flow trend: Period points equal the Cash Flow of that period (`cashMovement`, `openingCash`, `closingCash`); Day / Week points' closing equals the TB of the cash accounts at the point end; closing of a point = opening of the next; the bank-to-bank transfer raises cash in and out equally |
| DB-11 | Recent postings: equal the last 10 rows of the Journal register for the same range and branches, newest first; the reversal is marked; a branch user sees only their branch |
| DB-12 | Needs attention sources (API level, as the card calls them): an approver's `approvals/mine` lists the submitted journal and voucher, the submitter's does not; `posting-exceptions?status=Open` lists a forced exception; both 403 without their permissions; with Workflow stopped (outage run) the dashboard endpoint still answers |
| DB-13 | Week points cut at the range ends (a range starting on a Wednesday: first point Wednesday–Sunday); a range crossing a period boundary has cut points read from `ledger_lines` and still equals the General Ledger |

Preset date resolution (§1.1 of the sprint file) is App logic in one pure module; with no unit tests (CLAUDE.md) it is
covered by typecheck, review and the G3 check of the screen, and the API side of every preset shape by DB-04 / DB-07 /
DB-13.

## 6. Verification

Build 0 / 0 (Release + Debug non-incremental), frontend typecheck / lint / build / `Check-FrontendRules`, Dashboard
suite, FinancialReports / Registers / ReportingProjections suites, complete suite with outage tests. No browser
checklist (P3-Q20).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| K1 | Where the dashboard lives | **On the Overview page (`/`)** for holders of `reports.dashboard.view`; platform cards stay below – no menu or route change | New `/dashboard` route and menu item (User Administration seed, help screen, routes.json) |
| K2 | Widgets | **Needs attention, cash / bank position, receivables, payables, P&L trend, cash flow trend, recent postings** (plan §9 WP 3.8; cash flow trend, recent postings and needs attention added at the user's request 2026-11-30) | More KPIs (e.g. expense by group) now |
| K3 | Permissions | **`reports.dashboard.view` + each widget's report view key**; hidden widgets returned `null` and listed | Dashboard key alone shows every widget |
| K4 | Figures | **Computed live in one snapshot from the projections** with the reports' rules | Cached / precomputed dashboard table |
| K5 | Ageing reuse | **Use the public `AgeingCalculator` / `AgeingBuckets`; the closed `GetAgeingHandler` is not changed**; DB-03 proves equality | Refactor the ageing handler into a shared summary service (changes closed C5 code) |
| K6 | Trend length | **Follows the selected date range** (§K16); the setting `reports.dashboard.trend-periods` of the first draft is dropped | Keep a fixed period count beside the range |
| K7 | Trend content | **Income, expense (bars) and net profit (line) per chart point**, range totals above | Net profit only |
| K8 | Top parties | **Five largest balances per ledger** (technical `Reporting:Dashboard:TopParties`, default 5) | None |
| K9 | Refresh | **On open, on a filter change and on Refresh; no polling** | Poll every *n* seconds |
| K10 | Charts | **`recharts`** (P3-Q18, exact version pinned), theme-token colours, table fallback per chart | Plain SVG |
| K11 | Endpoint | **Action on `ReportsController`** (`GET /api/v1/reports/dashboard?from=&to=&unitIds=`) | Separate controller |
| K12 | C10 in the backlog | **Recorded in the overview §2 / §7, plan §17 and context; P3-EX-07 (X7) leaves the Phase 3 exit suite until C10 returns**; `report.ready` notification type stays registered (unused); the viewer's "background exports arrive with a later release" text stays | Remove the unused `report.ready` type now |
| K13 | Cash flow trend | **Cash Flow statement rule** (category `Cash`, Regular class, gross in / out, opening / closing cash) per chart point; chart: in / out bars + closing-cash line | Net change only; control kinds Cash / Bank instead of the category |
| K14 | Recent postings | **Last 10 posted journals / vouchers within the range by the register order (accounting date, number)**, `reports.registers.view`, newest first; count technical (`RecentPostings`) | By posting time (`posted_at`); include drafts / pending approvals |
| K15 | Needs attention | **App-only card from existing APIs**: approvals waiting for me (`workflow.approval.view`) – counts by type + five oldest; open posting exceptions (`accounts.posting-exception.view`); list and link only; **not date-filtered** | Approve / reject on the card; a Reporting endpoint aggregating Workflow / Engine; my rejected / draft journals (needs an Engine list filter) |
| K16 | Date filter | **Presets Today, Yesterday, This / Last week, This / Last month, This quarter, This / Last financial year, Custom range**; weeks from Monday; quarters and years from the financial calendar; "This …" = to date, never after today; default **This financial year**; state in the URL, last preset remembered per browser; balances and ageing at the end date, cash change over the range; chart points by day (≤ 31 days), week (≤ 92) or accounting period, at most 36 (technical limits); **new additive reader method** for partial-period movement (whole periods still from `period_balances`) – added at the user's request 2026-11-30 | Whole accounting periods only (no Today / week); calendar quarters; default This month; future end dates allowed |

## 8. Risks

| Risk | Mitigation |
|---|---|
| Dashboard and reports disagree | Reports' rules and sources (whole periods from `period_balances`, partial ranges from `ledger_lines` as the General Ledger); DB-02..DB-04, DB-10, DB-13 compare against TB, P&L, Cash Flow and GL |
| New SQL (partial periods) | One additive reader method, bound parameters, branch-scope placeholders of the existing readers, indexed by `ix_ledger_lines_register`; existing methods untouched |
| Information leak through summary figures | Widget-level report permissions (K3) and branch scope; 403 audited |
| Slow landing page | About 8 queries per answer regardless of range; default range one financial year; cards render independently; DB-09 timing |
| Preset logic not runtime-tested | One pure module, typecheck / review, API cases for every point shape, G3 screen check |
| New dependency | Exact pinned `recharts` version, MIT licence, `npm audit` before and after |
| Closed-screen change (Overview) | Additive only; users without the key see the page unchanged |

## 9. Close-out

Stop for **G3-C11** with results, deviations and remaining risks. C12 (exit suite and close-out) is not started without
the user's go-ahead.

## 10. As built (2026-11-30)

Snapshot `YOA-pre-P3-C11-20261130-064341.zip`.

### 10.1 Delivered

- **Reporting:** `Reports/DashboardPoints.cs` (options `Reporting:Dashboard`, granularity, chart points), `Reports/Dashboard.cs`
  (`GetDashboard`, `DashboardWorkspace`, cash / ageing / trend / recent-postings builders), additive reader method
  `IReportReader.MovementByPointAsync` (one query: whole periods from `period_balances`, other points from `ledger_lines`),
  `GET /api/v1/reports/dashboard` on `ReportsController` (widget keys evaluated with `IPermissionEvaluator`, no denial
  audit; `Unavailable` → 503), key `reports.dashboard.view`, appsettings `Reporting:Dashboard`.
- **App:** `domains/dashboard` – `dateRangePresets.ts`, `useDashboardFilter` (URL state), `useDashboardData`
  (dashboard, filter form, Needs attention), `DashboardFilterBar`, `ManagementDashboard`, `CashCard`, `AgeingCard`,
  `ProfitTrendCard`, `CashFlowTrendCard`, `RecentPostingsCard`, `NeedsAttentionCard`, `ChartCard` (chart / table),
  `chartTheme.ts`, `trendDrill.ts`, `models/attention.ts`; `OverviewPage` shows the dashboard (lazy chunk) for holders of
  the key (E-C11-1); `recharts` **3.10.1** pinned (E-C11-2; MIT; production `npm audit` 0 vulnerabilities).
- **Tests:** `Dashboard.Tests.ps1` DB-00..DB-13 (DB-08 outage); runner registration; RP-01 catalogue + `reports.dashboard.view`
  (E-C11-3; AZ-01 / AZ-02 count dynamically – unchanged).

### 10.2 Deviations

| # | Deviation | Reason |
|---|---|---|
| D-C11-1 | The last preset is **not remembered per browser**; the choice lives in the URL only, a new visit starts at This financial year | `Check-FrontendRules.ps1` forbids browser storage in the App (K16 asked for local storage as a convenience) |
| D-C11-2 | "Not after today" accepts the UTC date **+ 1 day** | A browser east of UTC is already on the next calendar day; its "Today" must not be refused |
| D-C11-3 | The report form endpoint accepts `report=dashboard` (needs `reports.dashboard.view`) | The filter bar needs the financial years and the caller's branches for every dashboard user, also one without a report family key (additive branch in `ReportFormPermissions`) |
| D-C11-4 | `ReportAccount` gains an optional `ControlKind` (filled by `SqlReportReader.AccountsAsync`) | The cash / bank widget selects by control kind; the record had none (additive, default null) |
| D-C11-5 | Stretches of a range outside the financial calendar get **one point per calendar month** (not one point) | Readable charts and a meaningful 36-point limit for long custom ranges |
| D-C11-6 | Needs attention reads open posting exceptions with its own call (`pageSize=100`) instead of `postingExceptionService.search` | The existing service asks for `pageSize=200`, which the Engine refuses (400, limit 100) – see §10.4 |
| D-C11-7 | The dashboard is a lazily loaded chunk; the Overview page is 7xl wide (was 6xl) | Users without the key do not download `recharts`; room for three cards per row |
| D-C11-8 | DB-08 stops the Engine **and** Workflow together (the Workflow outage part of DB-12 moved there) | One outage restart instead of two |
| D-C11-9 | A cash-flow point's closing also adds Closing-class cash rows | Closing then always equals the cumulative balance (Trial Balance) at the point end; year-end closing journals do not touch cash in practice |
| D-C11-10 | **Charts use ApexCharts, not `recharts`; the screen is redesigned** (G3 review, see §10.5). This replaces K10 / E-C11-2. | User at G3-C11: "the dashboard UI does not look good … use apex chart" |

### 10.3 Verification

Release and Debug non-incremental builds 0 warnings / 0 errors; App typecheck, lint, build clean, `Check-FrontendRules`
0 violations (465 files, 36 routes, 35 help screens); Dashboard suite **14 / 14** with the outage case (timing: year
≈ 100 ms, one day ≈ 100 ms on the test company).

Complete suite with outage tests (2026-11-30): **513 / 514**. The one failure, RB-13 (ReportingRebuild, C2 follow-up), is
a timing failure in its "after the restart" step (see F-C11-2). Rerun on its own, ReportingRebuild passed **16 / 16** with
the outage tests.

### 10.5 G3 review change – redesign with ApexCharts (2026-11-30)

**Request (user, at G3-C11):** a more professional, modern and richer dashboard, with ApexCharts for the charts.

**Licence decision (user):** `apexcharts` 5.1 and later, and `react-apexcharts` 1.8 and later, are not MIT. They are
free only for organisations under USD 2M revenue, and a product used by others needs a paid OEM licence. The user chose
the last MIT releases:
- **`apexcharts` 4.7.0** and **`react-apexcharts` 1.7.0**, exact versions pinned;
- `recharts` removed;
- production `npm audit`: 0 vulnerabilities.

**Screen** (data, API, permissions and drill-downs unchanged), from top to bottom:
1. **Header:** company name, the resolved date range, and the filters in one row on the right (date preset with a
   calendar icon, custom range, branches, an icon-only refresh button).
2. **KPI tiles** (only those the user may see):
   - Cash and bank: total, change over the range shown with an arrow, closing-cash sparkline.
   - Net profit: margin and income, net-profit sparkline.
   - Receivables and Payables: balance, overdue amount and its share of the open items (all buckets), share bar.
3. **Needs attention:** two panels, each with an icon, a count and an action button (Review / Resolve). The approvals
   panel adds a tag per transaction type and the oldest items with how long they have waited.
4. **Profit and loss and Cash flow:**
   - P&L: income and expense columns plus a net-profit line.
   - Cash flow: cash in and out columns plus a closing-cash area.
   - Both: 4px rounded column tops, a 2px surface gap between bars, monotone curves (no overshoot between points), a
     shared hover tooltip, totals with colour keys as the legend, and a chart / table switch.
5. **Receivables, Payables, Cash and bank** (three columns on wide screens):
   - Ageing cards: one horizontal bar per bucket, light → dark with age, value labels only on non-empty buckets; the
     largest balances with share bars.
   - Cash and bank: one row per account with a Cash / Bank icon, a share bar and the change.
6. **Recent postings:** full width, type tags, bold amounts.

**Colours:** `chartColors` in `shared/theme/theme.ts`, checked with the data-viz palette validator on the white surface:
- three categorical slots `#2f6fb3`, `#d9773a`, `#2a9d8f` (all checks pass);
- a 6-step one-hue ordinal ramp for the ageing buckets (passes);
- 7–9 buckets get colours blended between the ramp steps; every bar is named on its axis.

**New files:**
- `ApexChart.tsx`: resolves the CommonJS default export of react-apexcharts 1.7.0. Under Vite's dev pre-bundling the
  plain default import is the exports object, not the component, and the screen failed to render.
- `KpiTiles.tsx`, `Sparkline.tsx`, `SeriesStat.tsx`, `Delta.tsx`.
- `overdueOf` / `overdueShare` in `dashboardModels.ts`.

**Verification:**
- App typecheck, lint and build clean; `Check-FrontendRules` 0 violations (470 files).
- Dashboard chunk 605 kB (165 kB gzip), still loaded only for holders of the dashboard key.
- Rendered and checked against an RT dashboard test company at 1440 px and 390 px: no overflow and no clipped labels.
- No backend or test change, so the runtime suites are unaffected.

**Overview page (user, G3 review):** holders of `reports.dashboard.view` now see only the management dashboard. The
"Overview" heading, its "Platform status…" line and the API Gateway status / Environment cards are removed for them.
Users without the key still see that platform-status page, so their landing page is never empty.
The dashboard also has no centred `max-w-7xl` cap any more (user, G3 review: "remove left and right padding"). It uses
the full content width; the app shell's standard gutter stays, as on every page.

### 10.4 Finding outside C11 (reported, not changed)

**F-C11-1 (pre-existing, Phase 2B):** `App/src/domains/accounts/services/postingExceptionService.ts` lists exceptions with
`pageSize=200`; the Engine validates 1–100 and answers 400 "'Page Size' must be between 1 and 100", so the **Posting
exceptions** screen cannot load its list. Fix (one value, 200 → 100) needs approval – closed screen.
**Fixed 2026-11-30 (user approval):** `pageSize=100`. The Engine accepts this page size on the same endpoint (Dashboard DB-12).

**F-C11-2 (pre-existing, test timing):** In RB-13, the rebuild started straight after the Engine restart can fail. The
failure message was "Accounting Engine (ledger feed) did not answer (Unavailable)", even though `/health/ready` already
answered 200. Reporting's Engine client refuses the first call after the outage. This happened once in the complete run;
the test passed when its suite was rerun. Possible fix (needs approval – closed checkpoint): the test waits until a
Reporting call to the Engine succeeds, or retries the rebuild once.
**Fixed 2026-11-30 (user approval):** the new `Invoke-RbRebuildAfterRestart` in `ReportingRebuild.Tests.ps1` retries
the rebuild once, and only when the first run failed with "did not answer". ReportingRebuild with the outage tests:
**16 / 16**.

---

© 2026 NEXORA. All rights reserved.
