# Phase 3 – Checkpoint C4 Execution Task Plan: Cash Flow (indirect), Cash-Flow Layouts, Comparatives

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 14, **C4** |
| Status | **G1-C4 APPROVED 2026-11-27** ("C4 approved all recommendations": Y1–Y13 as recommended); **G2-C4 APPROVED 2026-11-27** (CF trees of §2.4 as drafted, seeded); S0–S8 done (§10); **G3-C4 APPROVED 2026-11-27 – C4 closed** |
| Specification | `docs/sprints/FinancialReports.md` §1.1 (layouts), §1.4 (comparatives), §1.5 (cash flow) – updated from this plan after G1-C4 |
| Depends on | C3 (closed 2026-11-27, 431/431): report foundation, `StatementEvaluator`, layouts, P&L / BS; C2 journal classes; `ChartOfAccounts.md` (cash-flow categories), `OpeningBalances.md` (opening journal) |
| Scope | **APIs only** (as C3, D5): Cash Flow statement, `CF` layouts (validation, CRUD through the existing layout APIs, standard seeds after G2-C4), comparatives for P&L, Balance Sheet and Cash Flow, the C3 outage cases FR-40 / FR-41 (carried). **Not in C4:** screens (C6), exports (C10), Trial Balance comparatives (Y9), Balance Sheet branch columns (closed at C3 G3), S9 hardening (deferred at C3 G3) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-11-27, read-only)

| # | Fact | Consequence for C4 |
|---|---|---|
| F1 | Cash-flow categories exist on every account (`Operating`, `Investing`, `Financing`, `Cash`, `None`); a blank category defaults to **Financing for equity**, otherwise **Operating** (`CashFlowCategories.DefaultFor`). Projected data: ASSET Cash 528, Investing 418 (+ 286 contra), Operating 1 192 (+ 11 contra); EQUITY Financing 561; LIABILITY Financing 308, Operating 1 188; no account has `None` | Sections can be built from categories. Correction of an earlier statement: share capital / retained earnings are Financing, not Operating |
| F2 | Both chart templates put **accumulated depreciation / amortisation** (IFRS 1519; Ind AS 1019, 1039, 1049 – contra) in **Investing** | Without a rule, depreciation is either shown as an investing inflow or counted twice – §2.2, decision Y1 |
| F3 | Standard layouts may only select by classification (C3 rule); depreciation expense shares `OPERATING_EXPENSE` with rent, salaries, … | A standard layout cannot add depreciation back from the P&L side – the add-back must come from the balance-sheet side (§2.2) |
| F4 | The opening journal is dated the first day of the first financial year and refuses income / expense lines (`OpeningBalances.md` §1) | Opening-class rows touch only balance-sheet accounts: P&L profit (Regular + Opening) equals the Regular-only profit; only opening **cash** needs a rule (§2.1, Y3) |
| F5 | Layout lines already have `cash_flow_section` and `non_cash` columns and the line kinds `NetProfit` / `CashMovement` (C3 schema; refused for BS / PL) | No new table; one selector column (Y1) |
| F6 | C3 test matrix FR-40 / FR-41 (outage) were **not implemented** in C3 (found while preparing this plan) | Carried into C4 (S7, Y12) |

## 1. Scope and deliverables

1. `GET /api/v1/reports/cash-flow` – indirect method, from the effective `CF` layout.
2. `CF` layout kind: validation, customise / edit / reset / validate through the existing layout endpoints, standard IFRS and Ind AS `CF` layouts seeded after **G2-C4**.
3. Comparatives (`comparative=previousPeriod|previousYear`) on Profit and Loss, Balance Sheet and Cash Flow.
4. Carried C3 outage cases FR-40 / FR-41.
5. Spec update (`FinancialReports.md` §1.1, §1.4, §1.5, §1.8, §3), docs, complete runtime suite.

## 2. Design

### 2.1 Cash flow calculation (indirect)

For a range of whole periods `[from, to]` (may span years, as P&L – X9):

| Element | Definition |
|---|---|
| Net profit (`NetProfit` line) | −Σ (debit − credit) of INCOME and EXPENSE rows in the range, **Regular** class (equals the P&L profit, F4). Closing class excluded (no double counting of the year close) |
| Section lines (`Accounts` lines) | Balance-sheet accounts (ASSET / LIABILITY / EQUITY) **except `Cash` and `None` categories**; value = credit − debit of their **Regular** movement (sign `Reverse`: an increase in a receivable uses cash). The selector (classification, category, contra – Y1) decides the line |
| Non-cash P&L lines (`Accounts`, `nonCash = true`) | May also select INCOME / EXPENSE accounts (company layouts with group / account selectors, e.g. depreciation expense); value = debit − credit (`AsIs`) of their Regular movement – added back |
| `UNCLASSIFIED` (automatic) | Balance-sheet non-cash accounts picked by no line (and accounts with rows but no reference data yet), credit − debit; the seeded net-change formula includes it, so nothing is dropped |
| Not in cash flow (note) | Accounts of category `None` that moved: listed in `notInCashFlow`, **in no line** – `None` asserts "no cash effect"; if they did move cash, the check shows it (Y5) |
| Cash movement (`CashMovement` line) | Σ (debit − credit) of `Cash`-category accounts, Regular class |
| Check (`Check` line) | Seeded: `+NET_CHANGE -CASH_MOVEMENT` – zero whenever every non-cash movement is on a line or `UNCLASSIFIED`; never plugged; `checkPassed` |
| Opening cash | Cumulative `Cash` balances through `from − 1` (all classes) **plus Opening-class cash rows inside the range** (Y3) |
| Closing cash | Cumulative `Cash` balances through `to` (all classes); `cashReconciles` = (opening + cash movement = closing) |

Why the check is zero: every journal is balanced and has one class, so Σ (debit − credit) of all Regular rows in the range is 0.
Hence cash movement = net profit + Σ (credit − debit) of the non-cash balance-sheet movements = the sum of all section lines
plus `UNCLASSIFIED`. With a branch filter a journal with lines in several branches may not balance per branch – the answer
then carries `branchFiltered` (as BS).

### 2.2 Depreciation and contra accounts (F2, F3) – decision Y1

Depreciation `Dr 6400 / Cr 1519`: profit −d. With 1519 in Investing the investing section shows +d (wrong section), and a
non-cash add-back of the expense would count it twice (check ≠ 0).

| Option | Change | Effect |
|---|---|---|
| **A (recommended)** | New optional selector attribute **`contra`** (true / false / not set) on layout lines (Reporting only, one column). Standard CF: "Depreciation and amortisation" = non-current assets, category Investing, `contra = true`, in the operating section (non-cash); investing lines use `contra = false` | Correct presentation from classifications alone; no other service changed; works for existing companies |
| B | Change the templates: accumulated depreciation → category `None` / Operating; correct existing companies' accounts (Accounting Configuration change + data correction, other service) | Cross-service change; standard layouts still cannot add depreciation back (F3) |
| C | No rule; document | Depreciation shown as investing inflow – misleading |

Known limitation (Y2): on a **disposal** (`Dr Bank, Dr 1519, Cr 1511, Cr gain`) the totals and the check are right, but the
investing line shows the cost removed and the adjustment line the accumulated depreciation removed, while the gain stays
in profit (no reclassification of gains to investing). Company layouts can refine with account selectors.

### 2.3 `CF` layouts

- Kinds: `Heading`, `Accounts`, `Total`, `Check`, `NetProfit`, `CashMovement` (already defined); `CurrentProfit` not allowed.
- `Accounts` lines need `cashFlowSection` (`Operating` / `Investing` / `Financing`); `nonCash` lines belong to `Operating`.
- New validation rules (codes reuse the C3 families):

| Rule | Code |
|---|---|
| Exactly one `NetProfit`, one `CashMovement`, one `Check` line | `layout.check_missing` |
| An `Accounts` line without `nonCash` selects only balance-sheet classifications; a `nonCash` line may also select INCOME / EXPENSE | `layout.selector_invalid` |
| A selector naming category `Cash` or `None` | `layout.selector_invalid` |
| `cashFlowSection` missing / invalid on an `Accounts` line, or set on another kind | `layout.selector_invalid` |
| Ambiguity / coverage as C3 (over balance-sheet non-cash accounts) | `layout.account_ambiguous`, `layout.unclassified_accounts` |

- `contra` selector attribute (Y1) is available to every layout kind (BS / PL unaffected unless used).

### 2.4 Standard cash-flow layout trees – **DRAFT for G2-C4** (classifications, categories and `contra` only)

**IFRS – Statement of cash flows (CF, `IFRS`, version 1; IAS 7 indirect)**

| Code | Parent | Kind | Label | Selector / formula | Section | Sign |
|---|---|---|---|---|---|---|
| `OPERATING` | – | Heading | Cash flows from operating activities | | | |
| `NET_PROFIT` | OPERATING | NetProfit | Profit for the period | | | |
| `DEPRECIATION_AMORTISATION` | OPERATING | Accounts (non-cash) | Depreciation and amortisation | NON_CURRENT_ASSET · Investing · contra | Operating | Reverse |
| `CHANGE_CURRENT_ASSETS` | OPERATING | Accounts | (Increase) / decrease in current assets | CURRENT_ASSET · Operating | Operating | Reverse |
| `CHANGE_CURRENT_LIABILITIES` | OPERATING | Accounts | Increase / (decrease) in current liabilities | CURRENT_LIABILITY · Operating | Operating | Reverse |
| `OTHER_OPERATING` | OPERATING | Accounts | Other operating items | NON_CURRENT_ASSET, NON_CURRENT_LIABILITY, EQUITY · Operating | Operating | Reverse |
| `NET_OPERATING` | OPERATING | Total | Net cash from operating activities | `+NET_PROFIT +DEPRECIATION_AMORTISATION +CHANGE_CURRENT_ASSETS +CHANGE_CURRENT_LIABILITIES +OTHER_OPERATING` | | |
| `INVESTING` | – | Heading | Cash flows from investing activities | | | |
| `NON_CURRENT_ASSETS_NET` | INVESTING | Accounts | Purchase and disposal of property, plant, equipment and other non-current assets | NON_CURRENT_ASSET · Investing · not contra | Investing | Reverse |
| `OTHER_INVESTING` | INVESTING | Accounts | Investments and other investing items | CURRENT_ASSET, CURRENT_LIABILITY, NON_CURRENT_LIABILITY, EQUITY · Investing | Investing | Reverse |
| `NET_INVESTING` | INVESTING | Total | Net cash from investing activities | `+NON_CURRENT_ASSETS_NET +OTHER_INVESTING` | | |
| `FINANCING` | – | Heading | Cash flows from financing activities | | | |
| `BORROWINGS` | FINANCING | Accounts | Borrowings and lease liabilities | NON_CURRENT_LIABILITY, CURRENT_LIABILITY · Financing | Financing | Reverse |
| `EQUITY_FINANCING` | FINANCING | Accounts | Share capital, reserves and dividends | EQUITY · Financing | Financing | Reverse |
| `OTHER_FINANCING` | FINANCING | Accounts | Other financing items | CURRENT_ASSET, NON_CURRENT_ASSET · Financing | Financing | Reverse |
| `NET_FINANCING` | FINANCING | Total | Net cash from financing activities | `+BORROWINGS +EQUITY_FINANCING +OTHER_FINANCING` | | |
| `NET_CHANGE` | – | Total | Net increase / (decrease) in cash and cash equivalents | `+NET_OPERATING +NET_INVESTING +NET_FINANCING +UNCLASSIFIED` | | |
| `CASH_MOVEMENT` | – | CashMovement | Movement of cash and cash-equivalent accounts | | | |
| `CHECK` | – | Check | Net change less cash movement | `+NET_CHANGE -CASH_MOVEMENT` | | |

The answer also carries `openingCash`, `closingCash`, `cashReconciles` and the `notInCashFlow` note (§2.1).

**Ind AS – Statement of Cash Flows (CF, `IND_AS`, version 1; Ind AS 7 indirect)** – the same lines and selectors, labels:
`A. Cash flow from operating activities`, `Profit for the period`, `Depreciation and amortisation expense`,
`(Increase) / decrease in trade receivables, inventories and other current assets`, `Increase / (decrease) in trade
payables and other current liabilities`, `Other operating items`, `Net cash generated from / (used in) operating
activities (A)`, `B. Cash flow from investing activities`, `Purchase / sale of property, plant and equipment and
intangible assets`, `Investments, other bank balances and other investing items`, `Net cash from / (used in) investing
activities (B)`, `C. Cash flow from financing activities`, `Proceeds from / (repayment of) borrowings and lease
liabilities`, `Share capital, reserves and dividends`, `Other financing items`, `Net cash from / (used in) financing
activities (C)`, `Net increase / (decrease) in cash and cash equivalents (A + B + C)`, `Movement of cash and cash
equivalents`, `Check`.

Notes for the review: (1) every balance-sheet classification × {Operating, Investing, Financing} is on exactly one line, so
the templates leave nothing on `UNCLASSIFIED`; (2) Ind AS 7 practice often starts from profit **before** tax with taxes
paid shown separately – the standard cannot separate tax payable from other current liabilities by classification, so
both standards start from profit for the period (company copies can refine, Y13); (3) interest and dividends paid /
received follow the accounts' categories (no reclassification); (4) Ind AS 1145 "Bank balances other than cash and cash
equivalents" (Investing) correctly stays out of cash.

### 2.5 Comparatives (P&L, Balance Sheet, Cash Flow) – decisions Y6–Y11

| Statement | `previousPeriod` | `previousYear` |
|---|---|---|
| P&L, Cash Flow (range of N periods) | The N periods immediately before `periodFrom` in calendar order (may cross a year boundary) | Each end of the range moved to the period with the same number in the previous financial year |
| Balance Sheet (as of a date) | The end date of the period before the period containing `asOf` | `asOf` one year earlier (29 Feb → 28 Feb) |

- Both columns use the **same layout** and the **same snapshot** (D1); the comparative is computed with the same rules.
- Answer: `comparative { kind, periodFrom, periodTo, from, to | asOf, available, reason }`; every line and listed account gets
  `comparativeAmount` and `variance` (current − comparative); the comparative `netProfit` / `check` / cash figures are
  returned alongside.
- Comparative range not available (no such periods / date outside the calendar): **200** with `available = false`, a reason
  and null comparative amounts (Y7).
- `comparative` with `columns=branch` → 400 `report.parameter_unsupported` in C4 (Y8); Trial Balance keeps refusing
  `comparative` (Y9).

### 2.6 API

| Method | Route | Permission | Parameters | Answer |
|---|---|---|---|---|
| GET | `/api/v1/reports/cash-flow` | `reports.statements.view` | `periodFrom`, `periodTo`, `level` (`line` / `account`), `unitIds`, `includeZero`, `columns` (`total` / `branch`, Y10), `comparative` | `{ periodFrom, periodTo, from, to, level, columns, layout, lines, netProfit, cashMovement, check, checkPassed, openingCash, closingCash, cashReconciles, unclassified, notInCashFlow, comparative?, branchFiltered, meta }` |
| GET | `/api/v1/reports/profit-and-loss`, `/balance-sheet` | as C3 | + `comparative` | + `comparative`, `comparativeAmount`, `variance` |
| GET / POST / PUT | `/api/v1/reports/layouts…` | as C3 | `kind=CF` accepted | as C3 |

Errors as C3 (400 codes, 404 periods, 403 scope, 503 not ready, 409 layout); `layout.kind_invalid` no longer for `CF`.

## 3. Code affected

### 3.1 Within C4 (Reporting service only, under the recommended options)

| Area | Change |
|---|---|
| Domain `StatementLayout` | `LayoutKinds.Supported` + CF; `LineKinds.AllowedFor(CF)` unchanged; line attribute `ContraFilter` (bool?) |
| Application `Layouts` | `LayoutSelector` honours `contra`; CF validation rules (§2.3); `LayoutLineInput` + `contra` |
| Application `Reports` | `StatementEvaluator` extended (NetProfit, CashMovement, non-cash P&L lines, `None` note, Reverse `UNCLASSIFIED` for CF); `CashFlow.cs` (request, validator, handler); comparative resolution (`ReportComparatives`) used by P&L / BS / CF |
| Infrastructure | Migration `CashFlowLayouts` (column `contra_filter boolean null` on `statement_layout_lines`; check constraints for CF sections if needed); `SqlReportReader` – no new SQL expected (movement by class and cumulative reads exist) |
| Api | `ReportsController` cash-flow endpoint and `comparative` on P&L / BS; seed files `Layouts/ifrs.json`, `Layouts/ind-as.json` + CF layouts (after G2-C4) |
| Tests | `FinancialReports.Tests.ps1` (§6) |

### 3.2 Outside C4 – none under the recommended options

Option B of Y1 would change Accounting Configuration templates and existing companies' accounts (other service, data
correction) – separate approval if chosen. No building-block, contract, Engine or closed-C2 change is planned.

## 4. Database migration proposal (Reporting only)

`CashFlowLayouts`: `ALTER TABLE reporting.statement_layout_lines ADD contra_filter boolean NULL;` (null = no filter). No data
change; seeds are inserted by the start-up loader after G2-C4 (version 1 of `CF` per standard).

## 5. Implementation sequence

| Step | Work | Depends on | Gate |
|---|---|---|---|
| S0 | Snapshot `YOA-pre-P3-C4-*`; spec update from the approved decisions | G1-C4 | **G1-C4** |
| S1 | Layout extension: `CF` kind, `contra` selector + migration, CF validation | S0 | |
| S2 | Evaluator extension and Cash Flow handler / endpoint (tested with API-created CF layouts) | S1 | |
| S3 | Comparatives for P&L, BS, CF | S2 | |
| S4 | CF seed files and loader entries | S1 | **G2-C4** – user approves §2.4 |
| S5 | Runtime tests (§6) | S2–S4 | |
| S6 | Performance check of the CF and comparative reads (synthetic 100 000 lines, rolled back, as C3 S9) | S2, S3 | findings reported |
| S7 | Carried C3 outage cases FR-40 / FR-41 | – | |
| S8 | Close-out: Release + Debug 0 / 0, complete runtime suite with outage tests, docs, report; **stop** | S5–S7 | **G3-C4** |

## 6. Test matrix (runtime only – no unit tests)

| # | Area | Scenario | Expected |
|---|---|---|---|
| FR-14 | Cash flow | Postings across operating / investing / financing accounts; CF vs Engine: net profit, cash movement (Σ cash accounts, Regular), opening / closing cash (Engine TB) | identical; check 0; `cashReconciles` |
| FR-15 | Depreciation / disposal | Purchase, depreciation, disposal with a gain | depreciation on the adjustment line (not investing); check 0; disposal presentation as §2.2 |
| FR-16 | Opening / closing classes | First-year range with the opening journal; year close and re-open (as FR-12) | opening cash includes Opening-class cash; Closing journal changes nothing; check 0 |
| FR-17 | CF layouts | Customise CF; every new validation code; `contra` selector; `None` account in `notInCashFlow` and the check difference it causes; `UNCLASSIFIED` | as §2.3 |
| FR-18 | Comparatives | P&L / BS / CF `previousPeriod` and `previousYear` equal the separately requested reports; variance; `level=account` | identical |
| FR-19 | Comparatives – boundaries | No prior year (`available = false`); range crossing a year; 29 Feb; `comparative` + `columns=branch` 400; TB `comparative` 400 | as §2.5 |
| FR-01 / 05 / 22 / 27 / 30 (ext.) | Seeds, parameters, ledger-first, rebuild equivalence, isolation | CF seeds as approved; CF / comparative parameters; unsynchronised account on `UNCLASSIFIED`; CF and comparatives identical after a rebuild; CF branch isolation | as C3 |
| FR-40 | Outage (carried) | Engine stopped: reports served, `engineCheckedAt` frozen, `stale` later; Configuration stopped: standard from cache / default; User Administration stopped + unknown organisation: 503 | as stated |
| FR-41 | Outage (carried) | Reporting restarted during a request burst | no partial answers; correct afterwards |

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation |
|---|---|---|
| Y1 | Depreciation / contra accounts (§2.2) | **A** – `contra` selector attribute, Reporting only |
| Y2 | Disposal presentation limitation (§2.2) | Accept for Phase 3 |
| Y3 | Opening cash includes Opening-class cash rows inside the range | Yes |
| Y4 | Cash-flow movements use the Regular class only (Opening and Closing excluded) | Yes (as `JournalClasses`) |
| Y5 | `None`-category accounts: note only, not in any line; their cash effect shows as a check difference | Yes |
| Y6 | Comparative definitions of §2.5 | As proposed |
| Y7 | Comparative not available → 200 with `available = false` (not 400) | Yes |
| Y8 | `comparative` + `columns=branch` refused in C4 | Yes |
| Y9 | No Trial Balance comparatives in C4 | Yes |
| Y10 | Cash Flow supports `columns=branch` (as P&L) | Yes |
| Y11 | Answer shape of §2.5 / §2.6 (`comparativeAmount`, `variance`, `comparative` block) | As proposed |
| Y12 | Carry FR-40 / FR-41 (C3 outage cases not implemented) into C4 | Yes |
| Y13 | Both standards start from profit for the period (no separate taxes-paid line) | Yes (G2-C4 confirms the trees) |

## 8. Risks

| # | Risk | Mitigation |
|---|---|---|
| K1 | A non-current contra account in Investing that is not depreciation (e.g. an impairment allowance) lands on the depreciation line | Also non-cash – total correct; label "Depreciation, amortisation and impairment" possible at G2-C4 |
| K2 | Disposal presentation (Y2) | Documented; company layouts refine |
| K3 | Branch-filtered cash flow may not reconcile when journals span branches | `branchFiltered`, check shown, never plugged |
| K4 | Comparative periods before the company's first year | `available = false` |
| K5 | Comparatives double the reads per report | Same snapshot; S6 measures; reads are the C3 ones |
| K6 | Customised CF copies built before a standard version change | As C3: copies keep their source version |

## 9. Close-out and reporting

After S8: plan §17 row, Overview §7, `FinancialReports.md` §3 (as built), `context.md`; report with test results, builds,
snapshot, findings and remaining risks; stop for G3-C4. C6 (screens) not started without the user's go-ahead.

## 10. Results (2026-11-27)

- Snapshot `YOA-pre-P3-C4-20261127-103046.zip`. Migration `CashFlowLayouts` (column `contra_filter`, check of `cash_flow_section`).
- FinancialReports suite with outage tests 29/29 (FR-14..FR-19, FR-40, FR-41 new; FR-01, FR-02, FR-05, FR-13, FR-27 extended).
  Runs that failed on the way: (1) the runner started a build older than the migration (my process slip – the runner does
  not build; fixed by building first); (2) one run lost FR-00 to a transient 503 `AUTHORIZATION_UNAVAILABLE` while creating
  the customer and cascaded – the logs were overwritten by FR-40's restarts, so FR-40 now restarts services under their own
  log names; the next two runs passed in full.
- **S6 performance** (synthetic 100 000 lines in a rolled-back transaction, as C3 S9): cash balances with the account filter
  2.6 ms (index `ix_ledger_lines_ledger`); Regular-class movement Jun–Dec 27 ms; Opening-class movement 19 ms (sequential
  read of the company's lines for the unknown-period part, as C3 Q3). A cash flow is about 50 ms; a comparative doubles the
  reads. No change; the C3 §10 hardening options apply equally.
- Complete runtime suite with outage tests: run 1 435/439, run 2 437/439. All failures were outside C4 and passed on their
  own: RB-10 / RB-11 (timing under load), RS-08 (replay history checked before the scheduled replay wrote it – now waits),
  ID-16 (12 logins could straddle two fixed windows – now 21), US-06 / US-08 (login projection changed the row version
  after it was read – now waits). The three test fixes are test-only; no product code changed for them.
