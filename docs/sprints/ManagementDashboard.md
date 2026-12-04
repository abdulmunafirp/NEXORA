# Management Dashboard

| Item | Value |
|---|---|
| Phase / checkpoint | 3 – **C11** (Sprint 16: management dashboard; work package 3.8) |
| Status | **Closed 2026-11-30 (G3-C11 approved)**; approved 2026-11-30 (G1-C11) (with `docs/implementation/Phase3_C11_Task_Plan.md` §7 decisions K1–K16 and cross-service items E-C11-1..4) |
| Services | Reporting (`GET /api/v1/reports/dashboard`, key `reports.dashboard.view`); App (dashboard on the Overview page, date filter, charts) |
| Depends on | `FinancialReports.md` (Trial Balance, Profit and Loss, Cash Flow, General Ledger), `RegistersAndSubledgerReports.md` (ageing, journal register), `ReportingProjections.md` (freshness, `meta`); existing Workflow / Engine APIs for **Needs attention** |
| Not in scope | Background exports (C10 – **moved to the backlog 2026-11-30**), budgets / targets, comparison with a previous range, saved dashboard layouts |
| Decisions | P3-Q9 (report permissions), P3-Q18 (`recharts`, theme-token colours), P3-Q20 (no browser checklist) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Date filter

### 1.1 Presets (App) → `from` / `to`

| Preset | From | To |
|---|---|---|
| **Today** | today | today |
| **Yesterday** | today − 1 | today − 1 |
| **This week** | Monday of this week | today |
| **Last week** | Monday of last week | Sunday of last week |
| **This month** | 1st of this month | today |
| **Last month** | 1st of last month | last day of last month |
| **This quarter** | start of the current 3-month block counted from the financial-year start | today |
| **This financial year** | start of the financial year containing today | today |
| **Last financial year** | start of the previous financial year | its end date |
| **Custom range** | picked | picked (not after today) |

- Financial years come from the company's reporting calendar (the report form endpoint); without a year containing
  today the financial-year and quarter presets are disabled.
- Weeks start on Monday (ISO 8601).
- "This …" presets end **today** (period to date). A range never ends after today, so balances and ageing are never
  shown for a future date.
- Default: **This financial year**. The selected preset and branches are shown in the header and kept in the URL
  (`?range=thisMonth` or `?from=&to=`), so a link opens the same view (no browser storage – D-C11-1).

### 1.2 What the range means for each widget

| Widget | Uses |
|---|---|
| Cash and bank position | Balances at **`to`**, plus the change over the range (balance at `to` − balance the day before `from`) |
| Receivables / Payables | Ageing **as at `to`** (a point-in-time view) |
| Profit and loss trend | Income / expense / net profit **over the range**, split into chart points (§1.3) |
| Cash flow trend | Cash in / out, opening and closing cash **over the range**, same chart points |
| Recent postings | The last 10 posted journals **within the range** |
| Needs attention | **Not filtered** – always the current state (what waits now) |

### 1.3 Chart points (granularity)

| Range length | One point per | Example |
|---|---|---|
| ≤ 31 days | **day** | Today (1 point), This week, This month |
| 32–92 days | **week** (Monday–Sunday, cut at the range ends) | This quarter |
| > 92 days | **accounting period** (cut at the range ends; dates outside the calendar: one point per calendar month) | This financial year (12 points) |

At most `Reporting:Dashboard:MaxPoints` (technical, default 36) points; a longer custom range answers 400
`dashboard.range_too_long` ("Choose a range of at most 36 accounting periods."). Day / week limits are technical
settings (`Reporting:Dashboard:DailyMaxDays` 31, `WeeklyMaxDays` 92). Days without postings are zero points (no gaps).

## 2. Dashboard API – `GET /api/v1/reports/dashboard`

Query: `from`, `to` (dates, both required, `from ≤ to ≤ today`), `unitIds` (optional branch filter). One read-only
snapshot (the report gate: active company ready, branch scope, `REPEATABLE READ`), answer with the standard `meta`
(`dataAsOf`, `lagSeconds`, `stale`, reconciliation status, `branchFiltered`) and the `granularity` used. Read-only –
nothing is stored, viewing is not audited (overview §4.3).

### 2.1 Widgets and the report each one equals (exit criterion X11)

| Widget | Content | Rule (same arithmetic as the report) | Equals |
|---|---|---|---|
| **Cash and bank position** | Per account with control kind `Cash` or `Bank`: code, name, kind, balance at `to`, change over the range; totals for cash, bank and both | Cumulative debit − credit of all journal classes through the date | Trial Balance closing balance of the same accounts at `to` (and at `from − 1` for the change), same branches |
| **Receivables** | Ageing bucket totals (labels from `reports.ageing.buckets`), unallocated, balance; the five parties with the largest balance; reconciliation flag | Ageing of open items at `to` with the company's basis and buckets (`AgeingCalculator`) | Receivable ageing report at `to`, `Total` row |
| **Payables** | As receivables, for the payable ledger | As above | Payable ageing report at `to`, `Total` row |
| **Profit and loss trend** | Per chart point: income, expense, net profit; totals for the range | Movement of `INCOME` / `EXPENSE` accounts, Regular and Opening journals (Closing excluded) – the P&L rule; by posting date | Whole-period points: Profit and Loss of that period. Day / week / cut points: General Ledger totals of the income and expense accounts for the same dates |
| **Cash flow trend** | Per chart point: opening cash, cash in, cash out, net change, closing cash; totals for the range | The Cash Flow rule: accounts with cash-flow category `Cash`; movement of Regular journals; cash in = debits, cash out = credits, net = in − out; opening = balance before the point + Opening-class cash rows in it; closing = balance at the point's end | Whole-period points: Cash Flow of that period (`cashMovement`, `openingCash`, `closingCash`). Other points: General Ledger / Trial Balance of the cash accounts for the same dates |
| **Recent postings** | The last 10 posted journals and vouchers within the range, newest first: number, date, type, branch, narration, amount (total debit), reversal marker | The journal-register query (header branch scope, posted journals only); "last" = register order (date, number) – the accounting date, not the posting time | The last 10 rows of the Journal register for the same dates and branches |

Rules:
- Every figure comes from the reporting projections (`period_balances`, `ledger_lines`, `open_items`). Whole periods
  inside the range read `period_balances` (as the reports); days, weeks and cut periods read `ledger_lines` by
  posting date (as the General Ledger). The two sources always agree – the projections keep them equal and the
  reconciliation job checks it.
- Amounts are base currency, `numeric(19,4)`; income and expense are shown positive, net profit = income − expense.
- Accounts not yet synchronised count in the totals (as in the reports) and set `meta.referenceDataPending`.
- The cash flow trend uses the cash-flow category `Cash` (as the Cash Flow statement), the position widget the control
  kinds `Cash` / `Bank`; Accounting Configuration requires every Cash / Bank account to have category `Cash`, so the two
  differ only by cash-equivalent accounts without a control kind.
- Cash in / out are gross: a transfer between two cash or bank accounts appears in both and does not change the net.
- A range may cross financial years; dates outside every financial year still count (as in the General Ledger).

### 2.2 Permissions

- `reports.dashboard.view` (new) opens the dashboard.
- Each widget also needs the view key of the report it summarises: cash / bank, P&L trend and cash flow trend →
  `reports.statements.view`; recent postings → `reports.registers.view`; receivables → `reports.receivables.view`;
  payables → `reports.payables.view`. A widget the user may not see is returned as `null` with its name in
  `hiddenWidgets` – the dashboard never shows figures the user could not open as a report.
- Branch scope as every report: a branch-limited user sees only their branches; a foreign `unitIds` value → 403
  `data_scope.denied` (audited).

### 2.3 Errors

| Case | Answer |
|---|---|
| `from` / `to` missing, `from > to`, `to` after today | 400 `dashboard.range_invalid` with the reason |
| More than the maximum chart points | 400 `dashboard.range_too_long` |
| Company still loading / registers data not upgraded | 503 `dependency_unavailable` + `Retry-After` |
| No dashboard key | 403 (audited) |
| Engine unavailable | Answered from the projections; `meta.stale` / lag as the reports |

### 2.4 Needs attention (live data, not from the reporting store; not date-filtered)

Built by the App from **existing** APIs of the owning services – no Reporting, Workflow or Engine change. Shown for the
active company; each part is hidden without its permission; the card is hidden when every visible part is empty.

| Part | Source (existing API) | Permission | Content | Click |
|---|---|---|---|---|
| **Awaiting my approval** | Workflow `GET /api/v1/workflow/approvals/mine` (the My approvals list; eligibility decided by Workflow) | `workflow.approval.view` | Count per transaction type (`transactionTypeName`: journal entries, receipt / payment / contra vouchers); the five oldest: reference, type, date, amount, branch, submitted by, waiting time | My approvals (`/accounts/approvals`); a row opens it there |
| **Posting exceptions** | Engine `GET /api/v1/accounts/posting-exceptions?status=Open` | `accounts.posting-exception.view` | Count of open exceptions, oldest age | Posting exceptions screen |

- Decisions (approve / reject) stay on the My approvals screen (comments, trail, bulk approval); the card only lists.
- Expenses are paid and booked through payment vouchers and journals, which reach approval like any other journal –
  they appear under **Awaiting my approval** (NEXORA has no expense-claim module).
- Because the figures are live, they are not compared with a report; they equal the My approvals and Posting
  exceptions screens at the same moment.
- Workflow or the Engine unavailable → only this card shows its error with retry; the rest of the dashboard is
  unaffected. The card follows the dashboard's Refresh (no polling of its own).

## 3. Screen – Overview (`/`)

The Overview page (the landing page after sign-in) shows the **Management dashboard** above the platform-status cards
when the user holds `reports.dashboard.view`; otherwise it is unchanged.

- **Filter bar:** date-range preset selector (§1.1) with a range picker for **Custom range**, the resolved dates shown
  ("1 Apr 2026 – 30 Nov 2026"), **Branches** multi-select (only the user's branches), **Refresh**; "Data as of …" and
  the stale warning from the shared report viewer. Changing the range or branches reloads the reporting widgets.
- **Needs attention** card (first, when it has items – §2.4).
- **Cash and bank** card: total at the end date and its change over the range, cash / bank split, account list (click →
  account ledger for that account and range).
- **Receivables** and **Payables** cards: balance as at the end date, a stacked bar of the ageing buckets, top five
  parties (click → the ageing report at the same date and branches); a warning icon when the control-account
  reconciliation is flagged.
- **Profit and loss trend** chart: income and expense bars, net-profit line per point; range totals above the chart.
  Click a point → Profit and Loss for that period (period points) or General Ledger for those dates (day / week points).
- **Cash flow trend** chart: cash-in and cash-out bars, closing-cash line per point; click → Cash Flow (period points) or
  General Ledger of the cash accounts (day / week points).
- **Recent postings** list: number, date, type tag, branch, narration, amount; click → the journal / voucher view;
  **View all** → Journal register for the same range and branches.
- Hidden widgets are left out; no empty boxes. Loading skeletons per card; one error banner with retry for the reporting
  widgets, a separate one for Needs attention.
- Charts: ApexCharts (`apexcharts` 4.7.0 / `react-apexcharts` 1.7.0, the last MIT releases; replaced `recharts` at the
  G3 review, D-C11-10). Layout: KPI tiles, then trends, then ledgers and cash, then recent postings. Colours come from
  `chartColors` in the theme tokens, amounts formatted with the shared number
  formatter, axis labels by granularity (day "12 Nov", week "w/c 10 Nov", period name), accessible labels and a table
  fallback ("Show as table") for each chart.
- No automatic polling: data loads on open, on a filter change and on **Refresh**.

## 4. Settings, permissions

No business setting: the range replaces a fixed trend length. Technical limits in `appsettings.json`
(`Reporting:Dashboard`): `MaxPoints` 36, `DailyMaxDays` 31, `WeeklyMaxDays` 92, `TopParties` 5, `RecentPostings` 10.

Permission: `reports.dashboard.view` – "View the management dashboard of the active company (each widget also needs the
view permission of the report it summarises; limited to the user's branches)." System Administrator receives it
automatically.

## 5. Acceptance criteria

| # | Criterion |
|---|---|
| MD-AC1 | Cash / bank balances equal the Trial Balance closing balances of the Cash and Bank accounts at the end date (and the change equals the difference to the day before the start), same branches |
| MD-AC2 | Receivable and payable figures equal the ageing reports' `Total` rows (buckets, unallocated, balance) at the end date and branches |
| MD-AC3 | P&L trend: each whole-period point equals the Profit and Loss of that period; each day / week point equals the General Ledger totals of the income and expense accounts for the same dates; the range total is the sum of the points |
| MD-AC4 | Without `reports.dashboard.view` → 403; widgets without their report permission are hidden; branch users see only their branches |
| MD-AC5 | Every answer carries the reporting `meta`; a company that is not ready answers 503; the Engine being down does not stop the dashboard |
| MD-AC6 | Cash flow trend: whole-period points equal the Cash Flow of that period; other points equal the cash accounts' General Ledger / Trial Balance figures; closing cash of a point = opening of the next |
| MD-AC7 | Recent postings equal the last rows of the Journal register for the same range and branches, newest first |
| MD-AC8 | Needs attention lists the same pending approvals as My approvals and the open posting exceptions; hidden without the permissions; an outage of Workflow / the Engine affects only this card |
| MD-AC9 | Every preset resolves to the dates of §1.1 (weeks from Monday, quarters and years from the financial calendar, never after today); invalid or too long ranges are refused with the reason; the granularity follows §1.3 |

## 6. As built in C11 (2026-11-30)

Implemented as specified; the implementation record, deviations D-C11-1..9 and the verification are in
`docs/implementation/Phase3_C11_Task_Plan.md` §10. Points to note for users: the date range is kept in the URL only (no
remembered preset – the App allows no browser storage); stretches outside the financial calendar are charted per
calendar month; the filter bar reads the report form with `report=dashboard`.

## CLAUDE **Important**
- Show the execution task plan (`Phase3_C11_Task_Plan.md`) before changing existing code; changes to closed screens and
  test suites outside C11 need their own approval (E-C11-1..4).
- Never compute a dashboard figure with rules different from the report it summarises; never hardcode accounts, ageing
  buckets or date limits. No unit tests; runtime suite `Dashboard.Tests.ps1` DB-xx.

© 2026 NEXORA. All rights reserved.
