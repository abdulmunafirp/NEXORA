This file defines **Financial Reports** (statement layouts, Trial Balance, Profit and Loss, Balance Sheet, Cash Flow, General Ledger, Account Ledger and the report viewer) requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoints | 3 – **C3** (report foundation, statement layouts with CRUD / reset / validation APIs, Trial Balance, Profit and Loss, Balance Sheet, General Ledger, Account Ledger – **APIs only**), **C4** (cash flow, comparatives, CF layouts), **C6** (Reports menu, screens, viewer, drill-down, client export / print) |
| Status | **Revised 2026-11-26 after the C3 readiness review; refreshed after the X13 follow-ups (reference data reconciled) – for the user's review.** Decisions D1–D13 approved 2026-11-26; layout trees (§1.1.6) **approved by the user 2026-11-26 (G2, "Approve as drafted") and seeded** (D8) |
| Services | Reporting (C3–C4); App (C6) |
| Depends on | `ReportingProjections.md` (store, journal classes, data scope, freshness, rebuild, reconciliation), `Phase3_Overview.md` §4.1–§4.3, `ChartOfAccounts.md` §1.2 (eleven classifications, cash-flow categories), `YearEndClosing.md` (closing journal), `OpeningBalances.md`, Engine `PostingEngine.md` §1.5 (Engine trial balance and ledger – the comparison reference) |
| Decisions | P3-Q4 (Engine TB / GL endpoints kept), P3-Q5 (layouts in Reporting, by classification), P3-Q6, P3-Q7 (comparatives – C4), P3-Q9 (permission families), P3-Q10; C2 Q1 (503 text); **C3 readiness decisions D1–D13** (§0); BaseWorkflow §2.2 ("financial statements … driven by configuration, never hardcoded positions") |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 0. Approved C3 decisions (user, 2026-11-26)

| # | Decision |
|---|---|
| D1 | Every report runs in **one read-only `REPEATABLE READ` transaction** (one snapshot for all its statements) |
| D2 | One **mandatory, parameterised branch-scope helper** for all report SQL; it **fails closed**; negative isolation tests for every report endpoint |
| D3 | Company not ready → **HTTP 503 `dependency_unavailable`** "Reporting data is still being prepared. Please try again shortly." (Q1) |
| D4 | **413 `report.too_large`** mapped locally in Reporting (no building-block change) |
| D5 | C3 = **APIs only**; screens in C6; layout CRUD, reset and validation APIs in C3; **comparatives in C4** |
| D6 | The specification's parameters plus **`group:{depth}`**; equivalence tests against the Engine for the parameters the Engine supports |
| D7 | `unitIds` outside the caller's scope → **403 `data_scope.denied`** |
| D8 | IFRS and Ind AS layout trees drafted for review (§1.1.6); **not seeded before approval** |
| D9 | **Lazy loading**: the first report request of an unloaded company starts its initial load and answers 503 with the retry message; duplicate concurrent loads are prevented |
| D10 | Reports are served during reconciliation **drift** and carry the reconciliation status |
| D11 | Correctness by projection reconciliation and comprehensive tests; runtime report-to-Engine comparison deferred |
| D12 | The closed C2 checksum is not changed; C3 adds **full-column live-versus-rebuilt equivalence tests** |
| D13 | **Offset paging** with the 5 000-row interactive cap; keyset paging deferred |

Additional mandatory requirements (user, 2026-11-26): (R1) dead-lettered event detection and freshness timestamp
semantics verified explicitly (§1.2.6) – the pending-postings indicator is not treated as complete gap detection; (R2)
report SQL starts from ledger data and never drops rows because reference data has not synchronised (§1.2.4); (R3)
production collation requirement documented and ledger ordering tested against the Engine (§1.2.7); (R4) every report
consistent during concurrent posting and rebuild (§1.2.2); (R5) every report equivalent before and after a rebuild
apart from freshness fields (§1.2.8).

## 1. Financial reports

### 1.1 Statement layouts (C3; CF layouts C4)
A layout says which lines a statement has, in which order, and which accounts each line adds up. Standard layouts are
seeded; a company may customise its own copy.

#### 1.1.1 Key Entities
- **Statement layout**: kind (`BS`, `PL`; `CF` from C4), standard (`IFRS`, `IND_AS`), name, owner (null = standard
  template, otherwise a company), version, active, source layout (for a company copy).
- **Layout line**: code (unique in the layout, `^[A-Z][A-Z0-9_]{0,49}$`), parent line, sort order, kind, label,
  selector, sign, formula, flags.

| Kind | Meaning | Amount |
|---|---|---|
| `Heading` | Caption that groups its child lines | **None** (caption only – totals are explicit `Total` lines, so nothing is counted twice) |
| `Accounts` | Sums the accounts its selector picks | Σ of its accounts, signed (§1.1.4) |
| `Total` | Formula over other line codes | Formula result (§1.1.5) |
| `CurrentProfit` | BS only: profit not yet closed into retained earnings | −Σ cumulative (debit − credit) of **all** INCOME and EXPENSE accounts as of the date, all journal classes (profit is positive) |
| `Check` | Formula that must be zero (BS: assets − equity and liabilities); shown flagged when not zero, never plugged | Formula result |
| `NetProfit`, `CashMovement` | CF only (C4) | – |

- **Selector** (`Accounts` lines): `classificationCodes` (statement classifications), optional `cashFlowCategories`;
  in **company layouts only** also `accountGroupIds` (the group and its descendants), `accountIds` and
  `excludeAccountIds`. An account is picked when it matches the classification list (if given) **and** the
  category list (if given) **and** (group list / account list, if given), and is not excluded.
- **Sign**: `AsIs` (debit − credit) or `Reverse` (credit − debit); income, liability and equity lines use `Reverse` so
  they print positive.
- **Reserved code `UNCLASSIFIED`** (never stored): the automatic line holding every account of the statement's account
  types that no `Accounts` line picks; amount = Σ (debit − credit) (`AsIs`). Formulas may reference it (the seeded `Check`
  and profit formulas do, so no figure is dropped).

#### 1.1.2 Workflow / Process
1. Seed files `Layouts/ifrs.json`, `Layouts/ind-as.json` (`Reporting:LayoutFiles`), loaded at start-up like the chart
   templates: unchanged code + version skipped, a new version added (the previous standard version stays for company
   copies made from it). Concurrent start-ups are safe (unique index, insert-if-missing). Seed content as approved in
   §1.1.6 (G2, 2026-11-26); each layout is validated with the standard-layout rules before it is installed.
2. Effective standard of a company: setting `reports.statement.standard` (Enum `IFRS` / `IND_AS`, scope Organisation,
   default `IFRS`; see remaining decision X4). Until customised, the company uses the newest standard layout directly.
3. **Customise** – `POST /api/v1/reports/layouts/{kind}/customise` copies the effective standard to the company (409
   `layout.already_customised` when an active copy exists).
4. **Edit** – `PUT /api/v1/reports/layouts/{id}` replaces the line tree of a company layout (row version; validated
   before saving).
5. **Reset** – `POST /api/v1/reports/layouts/{id}/reset` deletes the company copy; the company is back on the standard.
6. **Validate** – `POST /api/v1/reports/layouts/{id}/validate` (also run on every save) returns errors, warnings and
   information (§1.1.3).
7. `GET /api/v1/reports/layouts?kind=` returns the effective layout with its validation result; `GET /layouts/{id}`
   one layout (a standard or the caller's company copy).
8. Every change is audited (category `Report`): `reports.layout.customised`, `reports.layout.changed` (before / after
   line trees), `reports.layout.reset`.

#### 1.1.3 Validation rules

| Rule | Severity | Code |
|---|---|---|
| Line codes unique, valid pattern; `UNCLASSIFIED` not used as a stored code | Error | `layout.code_invalid` |
| Parent exists in the same layout, no cycles, depth ≤ 6 | Error | `layout.tree_invalid` |
| Kind allowed for the statement (`CurrentProfit` BS only; `NetProfit` / `CashMovement` CF only) | Error | `layout.kind_invalid` |
| `Accounts` line has a non-empty selector; classification codes exist and belong to the statement's account types (BS: ASSET, LIABILITY, EQUITY; PL: INCOME, EXPENSE); group / account ids exist in the company (company layouts only); categories valid | Error | `layout.selector_invalid` |
| Formula syntax `±CODE ±CODE …` (at least one term, no constants), every code exists (or `UNCLASSIFIED`), no cycle through formulas | Error | `layout.formula_invalid` |
| An account picked by more than one `Accounts` line | Error (save refused) | `layout.account_ambiguous` (lists the accounts and lines) |
| BS has exactly one `Check` line and exactly one `CurrentProfit` line | Error | `layout.check_missing` |
| Accounts of the statement's types picked by no line (active, or with any balance) | Warning (shown on the `UNCLASSIFIED` line) | `layout.unclassified_accounts` |
| Group / account ids in a standard layout | Error | `layout.selector_invalid` |

#### 1.1.4 Business Rules
- Statements are built only from layouts and account attributes; no account code, group code or position is
  hardcoded (BaseWorkflow §10.4–10.5).
- Figures are never dropped: unpicked accounts appear on `UNCLASSIFIED` with a warning, and the seeded profit and check
  formulas include `UNCLASSIFIED`.
- `Accounts` line value = sign applied to Σ (debit − credit) of its accounts for the statement's measure (§1.4).
- Classifications stay fixed in Phase 3 (no new classifications).
- `BS` and `PL` layouts since C3, `CF` since C4 (§1.5).

#### 1.1.5 Formula evaluation
Lines are evaluated after their children; a `Total` / `Check` value is the sum of the referenced line values with their
signs (values as displayed, i.e. after each `Accounts` line's sign). `Heading` lines have no value. Cycles are refused
at save time, so evaluation is a single topological pass. Amounts are `numeric` (no rounding; four decimals as stored).

#### 1.1.6 Standard layout trees – **APPROVED (G2, 2026-11-26) – seeded from `Layouts/ifrs.json` / `Layouts/ind-as.json`**

Only the eleven classifications are used (standard layouts may not name groups or accounts). `level=account` expands
every `Accounts` line into its accounts.

**IFRS – Statement of financial position (BS, `IFRS`, version 1)**

| Code | Parent | Kind | Label | Selector / formula | Sign |
|---|---|---|---|---|---|
| `ASSETS` | – | Heading | Assets | | |
| `NON_CURRENT_ASSETS` | ASSETS | Accounts | Non-current assets | NON_CURRENT_ASSET | AsIs |
| `CURRENT_ASSETS` | ASSETS | Accounts | Current assets | CURRENT_ASSET | AsIs |
| `TOTAL_ASSETS` | ASSETS | Total | Total assets | `+NON_CURRENT_ASSETS +CURRENT_ASSETS` | |
| `EQUITY_AND_LIABILITIES` | – | Heading | Equity and liabilities | | |
| `EQUITY` | EQUITY_AND_LIABILITIES | Heading | Equity | | |
| `SHARE_CAPITAL_AND_RESERVES` | EQUITY | Accounts | Share capital and reserves | EQUITY | Reverse |
| `CURRENT_PROFIT` | EQUITY | CurrentProfit | Profit for the year not yet closed | – | (profit positive) |
| `TOTAL_EQUITY` | EQUITY | Total | Total equity | `+SHARE_CAPITAL_AND_RESERVES +CURRENT_PROFIT` | |
| `LIABILITIES` | EQUITY_AND_LIABILITIES | Heading | Liabilities | | |
| `NON_CURRENT_LIABILITIES` | LIABILITIES | Accounts | Non-current liabilities | NON_CURRENT_LIABILITY | Reverse |
| `CURRENT_LIABILITIES` | LIABILITIES | Accounts | Current liabilities | CURRENT_LIABILITY | Reverse |
| `TOTAL_LIABILITIES` | LIABILITIES | Total | Total liabilities | `+NON_CURRENT_LIABILITIES +CURRENT_LIABILITIES` | |
| `TOTAL_EQUITY_AND_LIABILITIES` | EQUITY_AND_LIABILITIES | Total | Total equity and liabilities | `+TOTAL_EQUITY +TOTAL_LIABILITIES` | |
| `CHECK` | – | Check | Assets less equity and liabilities | `+TOTAL_ASSETS -TOTAL_EQUITY_AND_LIABILITIES +UNCLASSIFIED` | |

**IFRS – Statement of profit or loss (PL, `IFRS`, version 1; IAS 1 analysis by function)**

| Code | Parent | Kind | Label | Selector / formula | Sign |
|---|---|---|---|---|---|
| `REVENUE` | – | Accounts | Revenue | REVENUE | Reverse |
| `COST_OF_SALES` | – | Accounts | Cost of sales | COST_OF_SALES | AsIs |
| `GROSS_PROFIT` | – | Total | Gross profit | `+REVENUE -COST_OF_SALES` | |
| `OTHER_INCOME` | – | Accounts | Other income | OTHER_INCOME | Reverse |
| `OPERATING_EXPENSES` | – | Accounts | Operating expenses | OPERATING_EXPENSE | AsIs |
| `OPERATING_PROFIT` | – | Total | Operating profit | `+GROSS_PROFIT +OTHER_INCOME -OPERATING_EXPENSES` | |
| `FINANCE_COSTS` | – | Accounts | Finance costs | FINANCE_COST | AsIs |
| `PROFIT_BEFORE_TAX` | – | Total | Profit before tax | `+OPERATING_PROFIT -FINANCE_COSTS -UNCLASSIFIED` | |
| `INCOME_TAX` | – | Accounts | Income tax expense | TAX_EXPENSE | AsIs |
| `PROFIT_FOR_THE_PERIOD` | – | Total | Profit for the period | `+PROFIT_BEFORE_TAX -INCOME_TAX` | |

**Ind AS – Balance Sheet (BS, `IND_AS`, version 1; Schedule III Division II order)**

| Code | Parent | Kind | Label | Selector / formula | Sign |
|---|---|---|---|---|---|
| `ASSETS` | – | Heading | ASSETS | | |
| `NON_CURRENT_ASSETS` | ASSETS | Accounts | (1) Non-current assets | NON_CURRENT_ASSET | AsIs |
| `CURRENT_ASSETS` | ASSETS | Accounts | (2) Current assets | CURRENT_ASSET | AsIs |
| `TOTAL_ASSETS` | ASSETS | Total | Total assets | `+NON_CURRENT_ASSETS +CURRENT_ASSETS` | |
| `EQUITY_AND_LIABILITIES` | – | Heading | EQUITY AND LIABILITIES | | |
| `EQUITY` | EQUITY_AND_LIABILITIES | Heading | (1) Equity | | |
| `EQUITY_SHARE_CAPITAL_AND_OTHER_EQUITY` | EQUITY | Accounts | Equity share capital and other equity | EQUITY | Reverse |
| `CURRENT_PROFIT` | EQUITY | CurrentProfit | Surplus in the statement of profit and loss (not yet closed) | – | (profit positive) |
| `TOTAL_EQUITY` | EQUITY | Total | Total equity | `+EQUITY_SHARE_CAPITAL_AND_OTHER_EQUITY +CURRENT_PROFIT` | |
| `LIABILITIES` | EQUITY_AND_LIABILITIES | Heading | Liabilities | | |
| `NON_CURRENT_LIABILITIES` | LIABILITIES | Accounts | (2) Non-current liabilities | NON_CURRENT_LIABILITY | Reverse |
| `CURRENT_LIABILITIES` | LIABILITIES | Accounts | (3) Current liabilities | CURRENT_LIABILITY | Reverse |
| `TOTAL_LIABILITIES` | LIABILITIES | Total | Total liabilities | `+NON_CURRENT_LIABILITIES +CURRENT_LIABILITIES` | |
| `TOTAL_EQUITY_AND_LIABILITIES` | EQUITY_AND_LIABILITIES | Total | Total equity and liabilities | `+TOTAL_EQUITY +TOTAL_LIABILITIES` | |
| `CHECK` | – | Check | Total assets less total equity and liabilities | `+TOTAL_ASSETS -TOTAL_EQUITY_AND_LIABILITIES +UNCLASSIFIED` | |

**Ind AS – Statement of Profit and Loss (PL, `IND_AS`, version 1; Schedule III Division II order)**

| Code | Parent | Kind | Label | Selector / formula | Sign |
|---|---|---|---|---|---|
| `REVENUE_FROM_OPERATIONS` | – | Accounts | I. Revenue from operations | REVENUE | Reverse |
| `OTHER_INCOME` | – | Accounts | II. Other income | OTHER_INCOME | Reverse |
| `TOTAL_INCOME` | – | Total | III. Total income (I + II) | `+REVENUE_FROM_OPERATIONS +OTHER_INCOME` | |
| `EXPENSES` | – | Heading | IV. Expenses | | |
| `COST_OF_MATERIALS_AND_GOODS` | EXPENSES | Accounts | Cost of materials consumed, purchases of stock-in-trade and changes in inventories | COST_OF_SALES | AsIs |
| `FINANCE_COSTS` | EXPENSES | Accounts | Finance costs | FINANCE_COST | AsIs |
| `OTHER_OPERATING_EXPENSES` | EXPENSES | Accounts | Employee benefits, depreciation and amortisation and other expenses | OPERATING_EXPENSE | AsIs |
| `TOTAL_EXPENSES` | EXPENSES | Total | Total expenses (IV) | `+COST_OF_MATERIALS_AND_GOODS +FINANCE_COSTS +OTHER_OPERATING_EXPENSES` | |
| `PROFIT_BEFORE_TAX` | – | Total | V. Profit before tax (III − IV) | `+TOTAL_INCOME -TOTAL_EXPENSES -UNCLASSIFIED` | |
| `TAX_EXPENSE` | – | Accounts | VI. Tax expense | TAX_EXPENSE | AsIs |
| `PROFIT_FOR_THE_PERIOD` | – | Total | VII. Profit for the period (V − VI) | `+PROFIT_BEFORE_TAX -TAX_EXPENSE` | |

Notes on the draft:
- Schedule III separates employee benefits, depreciation and amortisation and other expenses; with only the eleven
  classifications they share `OPERATING_EXPENSE`, so the standard shows one line (expandable by account). A company
  splits them in its copy with group selectors (the Ind AS chart template has groups 6000 / 7500 / 7800). Remaining
  decision X6.
- Share capital and other equity share `EQUITY` (one line); same remedy in a company copy.
- Contra accounts (accumulated depreciation, expected credit loss allowance, sales returns) carry their own type's
  classification and reduce their line through the sign rule – no special handling.
- `PROFIT_FOR_THE_PERIOD` equals −Σ (debit − credit) of all INCOME and EXPENSE accounts for the range (Closing excluded),
  including unclassified ones (FR-05).
- BS `CHECK` is zero whenever the trial balance balances: Σ all accounts (debit − credit) = 0 ⇒ picked assets −
  (picked equity and liabilities + current profit) + `UNCLASSIFIED` = 0.

#### 1.1.7 Table Design

TableName :statement_layouts

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company; null = standard template | uuid | No | | reporting_companies |
| statement_kind | `BS`, `PL`, `CF` | varchar(2) | Yes | | |
| standard_code | `IFRS`, `IND_AS` | varchar(20) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| version | Template version (from the file); company copies keep the version they were copied from | integer | Yes | 1 | |
| source_layout_id | Standard it was copied from | uuid | No | | statement_layouts |
| active | Active flag | boolean | Yes | true | |
| created_at/by, modified_at/by | Audit columns | timestamptz / varchar(100) | Yes / No | | |
| row_version | Concurrency (`xmin`) | xid | Yes | | |

Constraints: `ck_statement_layouts_kind` (`BS`,`PL`,`CF`), `ck_statement_layouts_standard` (`IFRS`,`IND_AS`);
unique `ux_statement_layouts_company_kind` (`organization_id`, `statement_kind`) WHERE `organization_id IS NOT NULL AND
active`; unique `ux_statement_layouts_standard` (`standard_code`, `statement_kind`, `version`) WHERE `organization_id IS
NULL`.

TableName :statement_layout_lines

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| layout_id | Layout | uuid | Yes | | statement_layouts (ON DELETE CASCADE) |
| parent_line_id | Parent line (same layout) | uuid | No | | statement_layout_lines |
| code | Line code, unique per layout | varchar(50) | Yes | | |
| sort_order | Order among siblings | integer | Yes | | |
| line_kind | §1.1.1 kinds | varchar(20) | Yes | | |
| label | Printed label | varchar(200) | Yes | | |
| classification_codes | Selector | varchar(50)[] | No | | |
| account_group_ids, account_ids, exclude_account_ids | Selector (company layouts) | uuid[] | No | | |
| cash_flow_categories | Selector | varchar(20)[] | No | | |
| sign | `AsIs` / `Reverse` | varchar(10) | Yes | `AsIs` | |
| formula | `Total` / `Check` formula | varchar(1000) | No | | |
| cash_flow_section | `Operating`, `Investing`, `Financing` (C4) | varchar(20) | No | | |
| non_cash | CF add-back line (C4) | boolean | Yes | false | |
| show_when_zero | Print zero lines | boolean | Yes | true | |

Constraints: unique `ux_statement_layout_lines_layout_code` (`layout_id`, `code`); `ck_…_kind`, `ck_…_sign`;
index `ix_statement_layout_lines_layout_id`. **Parent integrity in the database:** unique (`layout_id`, `id`) and the
composite foreign key (`layout_id`, `parent_line_id`) → (`layout_id`, `id`) ON DELETE CASCADE, so a parent line always
belongs to the same layout; CHECK `parent_line_id <> id`; longer cycles and the depth limit are checked before save. Layouts are company configuration, not branch data: not `IUnitScoped`.

### 1.2 Common report rules (C3)

#### 1.2.1 Report gate (every report endpoint, in this order)
1. Authenticated; permission of the report family (§1.8) – otherwise 403 (standard permission error).
2. Active organisation required (`organization_required`, 400) and a financial entity
   (`organization_not_financial_entity`, 400) – the C2 `ReportingCompanyGuard`.
3. **Lazy load (D9):** the company row is tracked (inserted as `NotLoaded` when unknown – the sync worker then starts
   the initial load). Status `Live` or `Rebuilding` → continue (reports read the live rows during a rebuild); any other
   status (`NotLoaded`, `Loading`, `Faulted`) → **503 `dependency_unavailable`** "Reporting data is still being
   prepared. Please try again shortly." with `Retry-After: 5`. Duplicate concurrent loads are impossible: one company
   row, worked under `FOR UPDATE SKIP LOCKED`, and `ux_rebuild_runs_running` allows one running load / rebuild per company.
4. Parameter validation (400, §1.3–§1.6).
5. **Branch scope (D2, D7):** the scope helper resolves the caller's unit set; explicit `unitIds` must all be inside it,
   otherwise **403 `data_scope.denied`**.
6. One read-only `REPEATABLE READ` transaction (D1) for every statement of the report, including the freshness and
   reconciliation fields.
7. Row cap: line reports above `Reporting:InteractiveMaxRows` (5 000) → **413 `report.too_large`** with
   `{ rowCount, limit }` (D4, D13).

#### 1.2.2 Consistency (D1, R4)
- Each report reads one snapshot: ledger consumers commit lines and balances in one transaction, the rebuild swap
  commits in one transaction, so a report sees a posting completely or not at all, and the data either before or after
  a swap – never a mix (opening from one state and lines from another cannot happen).
- Reports take no locks and never block consumers or the rebuild (`REPEATABLE READ READ ONLY` needs no serialisation
  retries for read-only transactions).

#### 1.2.3 Branch scope helper (D2)
- One helper (`ReportScope`) builds the unit predicate for every report statement as a **bound parameter**
  (`organization_unit_id = ANY(@scope_units)`); no report SQL is executable without a `ReportScope` value (the report
  command builder takes it as a required argument).
- Company-wide caller (`AllUnits` and no own / assigned restriction): no unit predicate, unless `unitIds` is given.
- Branch-limited caller: the unit set from the data scope (descendants already expanded); `unitIds` must be a subset
  (else 403); effective set = `unitIds` or the full scope set.
- **Fails closed:** scope unavailable, not resolved, ignored outside a sanctioned system call, or an empty unit set for a
  branch-limited caller → the request is refused (403 `data_scope.denied`), never answered without the predicate.
- `OwnOnly` / `AssignedOnly` have no effect on ledger rows (they have no owner) – the same as the Engine.
- Party, account, group, period and branch names are company reference data; they are shown only on rows the caller may see.
- Every report endpoint has a negative isolation test (FR-30).

#### 1.2.4 Ledger-first queries (R2)
- Every amount comes from `ledger_lines` / `period_balances`; reference tables are joined with **outer joins**.
- A row whose account is not yet in `accounts` is reported on a line "Account not yet synchronised (`<id>`)" (TB / ledgers)
  or on `UNCLASSIFIED` (statements), with `meta.referenceDataPending = true`; the chart sync is already requested by the
  ledger consumer (C2).
- A row whose period is not yet in `financial_periods` is placed by its `posting_date` (as-of and range filters use the
  posting date when the period end date is unknown); `referenceDataPending = true`.
- Unknown branch or party: the id is shown instead of the name.

#### 1.2.5 Answer envelope
Standard `ApiResponse`. Every report `data` carries `meta`:

| Field | Meaning |
|---|---|
| `companyId`, `generatedAt` | Company; server time of the answer |
| `dataAsOf` | Engine journal `posted_at` of the newest **applied** GL row (`reporting_companies.last_posted_at`) – see §1.2.6 |
| `pendingPostings`, `lagSeconds`, `stale`, `engineCheckedAt` | Freshness (C2 D1) – definitions in §1.2.6 |
| `reconciliationStatus`, `lastReconciledAt` | `NotRun` / `Matched` / `Drift` (D10: reports are served during drift) |
| `deadLetters` | **Proposed (X3, not approved):** `{ ledger, reference }` – dead-lettered Reporting events **of the active company only**; never a platform-wide count. Omitted if X3 option C is chosen |
| `referenceDataPending` | Rows used an account or period not yet synchronised (§1.2.4) |
| `branchFiltered`, `unitIds` | A branch filter or a branch scope limits the rows; the effective units |
| `layoutId`, `layoutVersion`, `layoutSource` (`Standard` / `Company`), `standardCode` | Statements only |
| `unclassified` | Statements: accounts on `UNCLASSIFIED` (id, code, name, amount) |

#### 1.2.6 Freshness timestamp semantics and gap detection (R1)
- Two different Engine timestamps exist and are **never compared or treated as interchangeable**: journal `posted_at`
  (posting start, before commit; carried into `ledger_lines.posted_at` and `last_posted_at`) and GL `created_at` (a
  separate, slightly later reading of the same Engine clock; returned by `GetHead` as `last_posted_at` and stored as
  `engine_last_posted_at`). No report field uses `engine_last_posted_at`.
- Definitions:
  - `dataAsOf` = `last_posted_at` = max journal `posted_at` of the applied GL rows (null before the first row);
  - `pendingPostings` = max(0, `engine_line_count` − `ledger_line_count`), where `engine_line_count` is
    **`GetHead.entry_count`** written by the 30-second probe; 0 before the first successful probe;
  - `lagSeconds` = `generatedAt` − `pending_since` in seconds when `pendingPostings` > 0 (else 0); `pending_since` is set
    by the probe with the Reporting database clock;
  - `stale` = `lagSeconds` > `reports.freshness.warn-seconds` (120);
  - `engineCheckedAt` = `engine_checked_at`, the Reporting database time of the last successful probe (frozen while the
    Engine is down).
- `dataAsOf` is **not** a completeness watermark: an older posting may still be pending (long transaction, out-of-order
  delivery, dead letter) while a newer one is applied.
- Limits of the count-based indicator (tested in FR-23): (1) counts sampled at different times – a missing and an extra
  row cancel out, a row applied after the probe can hide a gap until the next probe; (2) only GL rows – dead-lettered
  **reference** events (accounts, groups, periods, parties) and `OpenItemChangedV1` are invisible to it; (3) up to one
  probe interval late and frozen during an Engine outage; (4) `dataAsOf` as above.
- Reconciliation (every 30 min) remains the authority for balances and counts and, since the X13 follow-ups (Plans 1 / 3,
  2026-11-26), also compares the reference data (accounts, groups, years, periods, parties, organisation units) and
  requests the re-read on drift; reports show it as `reconciliationStatus = Drift` until the repair is confirmed.
  Which metadata is read inside the report snapshot is listed in the task plan §3.5.

#### 1.2.7 Ordering and collation (R3)
- Ledger order: `posting_date`, `journal_number`, `line_no`, GL id – identical to the Engine ledger.
- `journal_number` ordering uses the database collation. **Production requirement:** `nexora_reporting` and
  `nexora_acct_engine` are created with the **same collation and provider** (today both `English_United States.1252`,
  libc); the deployment documentation states it and FR-24 asserts both the equal collation and the equal order.

#### 1.2.8 Rebuild equivalence (R5, D12)
Every report gives the same answer before and after a rebuild, except `meta.generatedAt`, `dataAsOf`,
`pendingPostings`, `lagSeconds`, `stale`, `engineCheckedAt`. Proven by FR-27 (every endpoint, every mode) and FR-28
(every column of every live row equals the rebuilt row).

#### 1.2.9 Measures
- **Cumulative balance** of an account as of date *d* = Σ (debit − credit) of all its rows with `posting_date ≤ d`, all
  journal classes (P2B-Q12: P&L accounts are back at zero after a year close).
  Computation: Σ `period_balances` of periods with `end_date ≤ d` + Σ `ledger_lines` with `posting_date ≤ d` of the
  period containing *d* (and of rows whose period is unknown, §1.2.4).
- **Movement** over a period range = Σ `period_balances` of the periods in the range (by period start date between the
  range's first and last period), filtered by journal class where the report says so.
- **Journal classes:** TB, BS and ledgers include all classes; P&L excludes `Closing` (Regular + Opening; Opening rows on
  P&L accounts are refused by the Engine).

### 1.3 Trial Balance (C3)

`GET /api/v1/reports/trial-balance` (`reports.statements.view`)

| Parameter | Rule |
|---|---|
| `asOf` (date) **or** `periodFrom` + `periodTo` (period ids) | Exactly one mode (`report.mode_invalid`); `periodFrom` not after `periodTo` (`report.range_invalid`); unknown period → 404 `Financial period`; `asOf` outside every financial year → 400 `report.date_outside_calendar` |
| `level` | `account` (default) or `group:{depth}` (depth ≥ 1; deeper than the chart = account's own group) – `report.level_invalid` |
| `unitIds` | Optional, repeated; subset of the caller's scope (D7) |
| `includeZero` | Default false |
| `columns` | `total` (default) or `branch` |

Answer: rows (account or group: id, code, name, account type, normal balance, active, `isOpeningDifference`,
`isUnsynchronised`; opening debit / credit, period debit / credit, closing debit / credit – the positive side of each
net amount, as in the Engine), ordered by account type (ASSET, LIABILITY, EQUITY, INCOME, EXPENSE) then code;
`totals`; **check row** `balanced` (Σ closing debit = Σ closing credit); `branchFiltered` (a branch-filtered TB may not
balance – journals span branches – and is then informational, not an error); with `columns=branch` each row also has
`branches: [{ unitId, closingDebit, closingCredit }]`.
- As-of mode: opening = 0, period columns = cumulative to the date (Engine convention); range mode: opening = cumulative
  before the first period's start, period = movement of the range, closing = opening + period.
- Same figures as the Engine trial balance for the parameters the Engine supports (`asOf`; `periodFrom = periodTo`;
  one unit; `account` / `group:{depth}`) – FR-10.

### 1.4 Profit and Loss and Balance Sheet (C3; comparatives C4)

`GET /api/v1/reports/profit-and-loss?periodFrom=&periodTo=&level=&unitIds=&includeZero=&columns=` (`reports.statements.view`)
- Layout `PL` (effective). `Accounts` line = sign(Σ movement of its accounts in the range, Regular + Opening classes).
  Range may span financial years (remaining decision X9).
- `level`: `line` (default) or `account` (each `Accounts` line lists its accounts). `columns=branch`: every line value
  also per branch.
- Net profit from the layout formula; `meta.unclassified` lists unpicked INCOME / EXPENSE accounts.

`GET /api/v1/reports/balance-sheet?asOf=&level=&unitIds=&includeZero=` (`reports.statements.view`)
- Layout `BS`. `Accounts` line = sign(cumulative balance as of the date); `CurrentProfit` per §1.1.1; `Check` per
  formula – `checkPassed` = (|check| = 0); never plugged.
- With a branch filter or branch scope the BS may not balance (inter-branch postings) – `branchFiltered` explains it.

Business rules
- The BS balances whenever the TB balances (both from the same rows in one snapshot).
- P&L profit for a range = −Σ (debit − credit) of INCOME and EXPENSE rows in the range excluding Closing (FR-12); after a
  year close the closed year's P&L still shows its profit; `CurrentProfit` is then zero.
- Comparatives (`comparative=previousPeriod|previousYear`, C4 – Y6–Y11): P&L and Cash Flow compare the N periods
  immediately before the range (`previousPeriod`, may cross a year) or the periods with the same numbers in the previous
  year (`previousYear`); the Balance Sheet compares the end of the period before the date's period or the date one year
  earlier (29 Feb → 28 Feb). Same layout, same snapshot; every line / account gets `comparativeAmount` and `variance`
  (current − comparative); a comparative outside the calendar answers 200 with `comparative.available = false` and a
  reason (Y7); `comparative` + `columns=branch` → 400 `report.parameter_unsupported` (Y8); an unknown kind → 400
  `report.comparative_invalid`; the Trial Balance refuses `comparative` (Y9).

### 1.5 Cash Flow – indirect method (C4)

`GET /api/v1/reports/cash-flow?periodFrom=&periodTo=&level=&unitIds=&includeZero=&columns=&comparative=`
(`reports.statements.view`), layout `CF` (approved C4 decisions Y1–Y13, `Phase3_C4_Task_Plan.md` §2):
1. **Net profit** of the range: −Σ (debit − credit) of income and expense, Regular class (equal to the P&L profit – the
   opening journal cannot touch income / expense).
2. **Non-cash adjustments**: `nonCash` lines (Operating section). The standards add depreciation back from the balance-sheet
   side – non-current assets of category Investing that are **contra** accounts (selector `contra = true`, Y1); company
   layouts may also add income / expense accounts back with group / account selectors.
3. **Operating / Investing / Financing**: balance-sheet accounts except the `Cash` and `None` categories, credit − debit of
   their Regular movement (an increase in a receivable uses cash), placed by the line selectors (classification, category,
   `contra`); unpicked ones (and accounts not yet synchronised) on `UNCLASSIFIED` (credit − debit).
4. **Net change** = sections + `UNCLASSIFIED`; **cash movement** = debit − credit of `Cash`-category accounts, Regular class;
   **check line** = net change − cash movement, flagged when not zero (never plugged).
5. **Opening cash** = cash balances through the day before the range **plus Opening-class cash rows inside the range** (Y3);
   **closing cash** = cash balances at the range end; `cashReconciles` = opening + cash movement = closing.

Business Rules
- Movements are Regular class only (Opening and Closing excluded, Y4), so the year close is not counted twice.
- Accounts with category `None` are on no line and listed in `notInCashFlow` when they moved; their movement then shows as
  the check difference (Y5).
- Disposals (Y2): the investing line shows the cost removed, the adjustment line the accumulated depreciation removed, the
  gain stays in profit – totals and the check are right; company layouts can refine.
- `columns=branch` is offered (Y10); with a branch filter a journal spanning branches may leave a check difference
  (`branchFiltered`).
- CF layouts: exactly one `NetProfit`, `CashMovement` and `Check` line; `Accounts` lines carry a section (non-cash lines:
  Operating), may not name the `Cash` / `None` categories, and only non-cash lines may select income / expense
  (`layout.check_missing`, `layout.selector_invalid`). Standard IFRS / Ind AS CF trees: `Phase3_C4_Task_Plan.md` §2.4,
  **approved at G2-C4 (2026-11-27)** and seeded from the same `Layouts/*.json` files.

### 1.6 General Ledger and Account Ledger (C3)

`GET /api/v1/reports/general-ledger` and `GET /api/v1/reports/account-ledger` (`reports.ledger.view`)

| Parameter | General ledger | Account ledger |
|---|---|---|
| Range | `periodFrom` + `periodTo` **or** `from` + `to` (dates) – exactly one pair (remaining decision X2) | same |
| Accounts | `accountIds` (optional, repeated; empty = every account with rows or an opening balance) | `accountId` (required) |
| `partyId` | – | optional |
| `unitIds` | optional (D7) | optional (D7) |
| Paging | `pageNumber`, `pageSize` (shared limits, max 100) over the ordered lines | same |

Answer per account: account (id, code, name, normal balance, active), `openingBalance`, lines (posting date, journal id,
journal number, journal type, journal class, line no, description, party id / name, document ref, branch id / code,
debit, credit, `runningBalance`), `totalDebit`, `totalCredit`, `closingBalance`; paging info.
- Order: account code, then §1.2.7 order. Paging is offset paging over that order (D13); the running balance continues
  from the opening plus Σ of the rows before the page (as the Engine).
- **Opening** = cumulative balance before the range start (all classes, same units). Balances are **debit-positive**
  (Engine-comparable); `normalBalance` lets the client show them on the normal side (remaining decision X8).
- **Unknown account ids (ledger-first, R2)** – for `accountId` and every id in `accountIds`: account in the projection →
  normal answer; not in the projection but ledger rows with that id exist **within the caller's effective scope** → 200
  with the rows, placeholder details (`code` `?`, name "Account not yet synchronised", `normalBalance` null,
  `isUnsynchronised = true`) and `meta.referenceDataPending = true`; neither → 404 `Ledger account` (existence is
  checked within the caller's scope, so nothing is disclosed across branches).
- More than 5 000 lines in the range (all accounts of the request) → 413 `report.too_large`.
- Each line carries `journalId` for the link to the Engine journal / voucher view (C6).
- Same lines, order, opening, running and closing balances as the Engine ledger for the same account, dates and unit –
  FR-20.

### 1.7 Export, print and the report viewer (C6)

1. Reports menu (§1.8) with one page per report using a shared **report viewer**: parameter bar (company, branches,
   period range / as-of, level, comparative, columns), "Data as of …" with the lag warning, check-row banner (green /
   red), Unclassified warning with a link to the layouts screen, expandable lines (statement → accounts → account
   ledger → journal), export menu.
2. **CSV / PDF** client-side through the existing exporters (`createPdf`, `pdf-settings.json` `exports.<report>`).
   Before the file is produced the viewer calls `POST /api/v1/reports/{report}/export-log { format, parameters, rowCount }`
   – checks `reports.<family>.export` (CSV) or `.print` (PDF) and audits `reports.exported` / `reports.printed`
   (category `Report`); a 403 stops the export.
3. **Statement layouts** screen (`/reports/layouts`): kind tabs; standard in use; tree of lines; customise, edit line
   (selector pickers), formula editor, validation result, reset to standard.
4. Trial balance and General ledger menu items move from Accounts to Reports; `/accounts/trial-balance` and
   `/accounts/ledger` redirect. The Engine endpoints stay for verification (P3-Q4).

Business Rules: PDF above `reports.pdf.max-rows` (5 000) is not offered; viewing is not audited, export and print are;
drill-down keeps the parameters.

**As built (C6a, 2026-11-27 – Phase3_C6_Task_Plan.md §2, §10):**

| Route | Screen | Permission | Notes |
|---|---|---|---|
| `/reports/trial-balance` | Trial balance | `reports.statements.view` | as of / periods; level account / group n; columns total / branch; balanced banner; account → Account ledger |
| `/reports/profit-and-loss` | Profit and loss | `reports.statements.view` | periods; detail lines / accounts; branch columns or comparative (+ variance, %); net profit; layout tag |
| `/reports/balance-sheet` | Balance sheet | `reports.statements.view` | as of; detail; comparative; check banner; current profit "not yet closed" |
| `/reports/cash-flow` | Cash flow | `reports.statements.view` | periods; detail; branch columns or comparative; check banner; opening / movement / closing cash with "Cash reconciles"; "Not in cash flow" list |
| `/reports/general-ledger` | General ledger | `reports.ledger.view` | periods or dates; accounts (empty = all); per-account opening / totals / closing; paged lines with running balance; journal drawer |
| `/reports/account-ledger` | Account ledger | `reports.ledger.view` | account (required); party search; periods or dates; journal drawer |
| `/reports/layouts` | Statement layouts | `reports.layout.view` (changes `reports.layout.configure` + company-wide scope) | tabs BS / PL / CF; validation; customise / edit (tree editor, selector pickers, formula autocomplete) / validate / reset |

Parameters live in the URL (shareable; Back returns to the report). The parameter lists come from
`GET /api/v1/reports/form?report=<key>` (branches of the caller's scope, years, periods, accounts, groups,
classifications, default period) and `GET /api/v1/reports/form/parties` (A-C6-1). A 503 is retried every 5 s, six times,
then a Retry button; 413 asks to narrow the range; 400 shows the field messages. PDF / print above
`reports.pdf.max-rows` is refused by `export-log` (400 `report.pdf_too_large`, "export CSV instead").

### 1.8 Permissions, data scope, settings, API summary

| Permission | Reports / APIs | Data scope |
|---|---|---|
| `reports.statements.view` | Trial Balance, Profit and Loss, Balance Sheet (Cash Flow in C4) | Branch scope applies (§1.2.3) |
| `reports.ledger.view` | General Ledger, Account Ledger | Branch scope applies |
| `reports.layout.view` | `GET /layouts`, `GET /layouts/{id}`, `POST /layouts/{id}/validate` | Company-level configuration |
| `reports.layout.configure` | customise, edit, reset | **Full-company scope required** (403 `data_scope.denied` for a branch-limited user – remaining decision X5) |
| `reports.statements.export` / `.print`, `reports.ledger.export` / `.print` | C6 export-log | – |

Settings: `reports.statement.standard` (Enum `IFRS` / `IND_AS`, default `IFRS`, scope Organisation – X4),
`reports.pdf.max-rows` (C6). Technical: `Reporting:LayoutFiles`, `Reporting:InteractiveMaxRows` (5 000).

API (gateway `/api/v1/reports/{everything}` → Reporting 7181; the existing route already covers them):

| Method | Path | Success | Errors (besides 401 / 403 permission) |
|---|---|---|---|
| GET | `/reports/trial-balance` | 200 | 400 `report.mode_invalid`, `report.range_invalid`, `report.level_invalid`, `report.columns_invalid`, `report.date_outside_calendar`, `organization_required`, `organization_not_financial_entity`; 403 `data_scope.denied`; 404 `Financial period`; 503 `dependency_unavailable` |
| GET | `/reports/profit-and-loss` | 200 | as TB + 400 `report.parameter_unsupported` (comparative in C3) |
| GET | `/reports/balance-sheet` | 200 | as TB (as-of only) |
| GET | `/reports/general-ledger` | 200 | as TB + 404 `Ledger account` (an id with neither an account nor ledger rows in the caller's scope, §1.6), 413 `report.too_large` |
| GET | `/reports/account-ledger` | 200 | as general ledger + 400 `ledger.account_required` |
| GET | `/reports/layouts?kind=` | 200 | 400 `layout.kind_invalid`; 404 while no standard is installed and the company has no copy |
| GET | `/reports/layouts/{id}` | 200 | 404 `Statement layout` (another company's copy is 404) |
| POST | `/reports/layouts/{kind}/customise` | 201 | 409 `layout.already_customised`; 409 `layout.standard_missing` (no standard installed – before G2 seeding); 403 `data_scope.denied` |
| PUT | `/reports/layouts/{id}` | 200 | 400 `layout.*` (§1.1.3) with every failure listed; 404; 409 row version; 409 `layout.standard_read_only` (a standard layout id) |
| POST | `/reports/layouts/{id}/reset` | 200 `{ resetLayoutId, effective }` (`effective` null while no standard is installed) | 404; 409 `layout.standard_read_only` |
| POST | `/reports/layouts/{id}/validate` | 200 (result, even with errors) | 404 |

413 body: `{ "success": false, "errors": [{ "code": "report.too_large", "message": "The report has {rowCount} lines; the
limit for on-screen reports is {limit}. Narrow the range or use a background export." }], "data": { "rowCount", "limit" } }`.

Audit (category `Report`): `reports.layout.customised`, `reports.layout.changed`, `reports.layout.reset` (C3);
`reports.exported`, `reports.printed` (C6). Viewing reports is not audited.

## 2. Acceptance criteria

Runtime suite `FinancialReports.Tests.ps1` (C3; numbering proposed – details in `Phase3_C3_Task_Plan.md` §6).

| # | Criterion |
|---|---|
| FR-00 | Set-up: own company (IFRS) and a second company (Ind AS), branches B1 / B2, chart, FY2026 / FY2027, customer, postings in several periods and branches, a reversal, an opening journal, users (statements viewer, ledger viewer, layout configurer, branch-limited user, no-permission user, other company) |
| FR-01 | Permissions and settings registered; standard layouts IFRS and Ind AS BS / PL seeded **as approved**; the effective layout follows `reports.statement.standard` |
| FR-02 | Customise / edit / reset; row version 409; every validation rule (§1.1.3) refused with its code; audited (`Report`); another company's layout 404; standard read-only |
| FR-03 | An account picked by no line appears on `UNCLASSIFIED` with a warning; P&L profit and BS check still exact |
| FR-04 | Report gate: 503 `dependency_unavailable` + message + `Retry-After` on first request of an unloaded company, which then loads once (no duplicate run); `Rebuilding` served; 400 for the organisation rules |
| FR-05 | Parameter validation (every 400 code), 404 unknown period / account, comparative refused (C4) |
| FR-10 | TB equals the Engine TB: as-of (period start, mid-period, period end, year end), single period, account level and every group depth, company-wide and per unit, include-zero on / off, inactive accounts with balances, opening-difference flag |
| FR-11 | TB range mode (several periods, across a year end) equals Engine-derived SQL; branch columns sum to the total |
| FR-12 | P&L profit = −Σ income / expense rows of the range excluding Closing (Engine SQL); before / after year close and after re-open; `level=account`; branch columns |
| FR-13 | BS check zero before and after a year close; `CurrentProfit` zero for a closed year, equal to the open profit otherwise; Ind AS layout too |
| FR-20 | General / account ledger equal the Engine ledger (opening, every line, order, running balance, closing) across pages; party filter; journal links |
| FR-21 | 413 above 5 000 lines (5 000 allowed, 5 001 refused) |
| FR-22 | Ledger-first: a posting to a not-yet-synchronised account / year is reported (never dropped) and flagged in TB, P&L / BS (`UNCLASSIFIED`), **Account Ledger and General Ledger (200, placeholder details, `isUnsynchronised`)**; an id with neither account nor rows → 404; a branch user without those rows in scope → 404; correct after the sync |
| FR-23 | Dead letters and freshness: a dead-lettered `LedgerEntriesPostedV1` shows `pendingPostings` > 0 (from `GetHead.entry_count`), `stale`, drift after reconciliation; dead-letter metadata per X3 – only the active company's count, another company sees 0; a dead-lettered reference event is **not** visible in `pendingPostings` (documented limit); `dataAsOf` newer than a pending posting; `engineCheckedAt` frozen during an Engine outage; replay restores |
| FR-24 | Collation: both databases equal; ledger order equals the Engine order (several journals on one date, journal numbers of different length) |
| FR-25 | Consistency during concurrent posting: repeated TB / BS / GL answers while journals post are always internally consistent (TB balanced, opening + lines = closing, BS check 0) |
| FR-26 | Consistency during a rebuild: reports requested during the paused rebuild and across the swap equal the baseline |
| FR-27 | Rebuild equivalence: every endpoint and mode identical before and after a rebuild apart from freshness fields |
| FR-28 | Full-column live-versus-rebuilt equivalence of `ledger_lines` and `period_balances` |
| FR-30 | Isolation for **every** endpoint (TB, P&L, BS, General Ledger, Account Ledger, every layout API): branch user sees only their units; foreign `unitIds` 403; no-permission 403; other company never visible; layout configure 403 for a branch user (X5); unsynchronised-account existence not disclosed across branches; dead-letter metadata never shows another company; scope unavailable → 403 (fail closed) |
| FR-02 (addition) | A layout line whose parent belongs to another layout is refused by the database (composite foreign key) and by the API |
| FR-31 | Drift: reports served with `reconciliationStatus = Drift` |
| FR-32 | Reference drift (X13 Plan 1): a damaged account classification → reconciliation Drift (kind `Reference`), reports served with the status; after the automatic re-read Matched and the statement line correct |
| FR-40 | *(outage)* Engine stopped: reports still served, `stale` after the threshold; Configuration down: standard falls back (cached / default); User Administration down for an unknown organisation: 503 |
| FR-41 | *(outage)* Reporting restarted during a request burst: no partial answers; reports correct after restart |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, groups or statement positions; statements come from layouts and classifications only
- Never plug a difference: check rows show it
- Never drop a ledger row because reference data is missing
- No unit tests (runtime suites only)

## 3. As built in C3 (G1 scope and G2 scope, 2026-11-26; C3 approved and closed at G3, 2026-11-27)

- **Ledger answer shape** (both ledgers): `{ from, to, partyId, accounts: [{ id, code, name, normalBalance, active, isUnsynchronised,
  openingBalance, totalDebit, totalCredit, closingBalance }], lines: Paged<{ accountId, postingDate, journalId, journalNumber,
  journalType, journalClass, lineNo, description, partyId, partyName, documentRef, unitId, unitCode, debit, credit,
  runningBalance }>, meta }` – one page of lines across the accounts in ledger order; per-account totals for the whole range.
- **Trial Balance answer:** `{ mode (asOf | range), asOf, periodFrom, periodTo, from, to, level, columns, rows, totals, balanced,
  branchFiltered, meta }`; rows as §1.3 with `isUnsynchronised`.
- **Calendar check:** an as-of date must lie in a financial year (or a known period) – a period not yet synchronised never
  refuses its dates (R2).
- **Error answers are immediate:** the not-ready (503) and row-cap (413) answers are business answers for the message
  handler pipeline (never retried); the Reporting exception filter maps them, 503 with `Retry-After: 5`.
- **Branch scope:** every ledger statement is built by one command builder that refuses SQL without the scope placeholder;
  the scope is resolved before the snapshot and fails closed.
- **Layouts:** tables, validation and the CRUD / reset / validate APIs; the four standard layouts of §1.1.6 (approved at G2)
  are installed at start-up by `LayoutSeedLoader` from `Reporting:LayoutFiles` (default `Layouts/ifrs.json`,
  `Layouts/ind-as.json`, copied with the API): an existing standard + kind + version is skipped, each layout is validated
  with the standard rules first (an invalid file is logged and skipped, never fatal), a concurrent insert is tolerated.
  `layout.standard_missing` (409) remains for a company whose standard has no installed layout.
- **Statement evaluation (`StatementEvaluator`):** every account of the statement's types lands on exactly one place – the
  first `Accounts` line in layout order whose selector picks it (so an ambiguous company copy, refused on save, can never
  count an account twice), else `UNCLASSIFIED`; accounts with rows but no reference data yet are on `UNCLASSIFIED` in both
  statements and set `meta.referenceDataPending`. Totals / checks are evaluated once each from their signed terms.
- **Profit and Loss answer:** `{ periodFrom, periodTo, from, to, level (line | account), columns (total | branch), layout
  { id, standard, name, version, isCompanyLayout }, lines, netProfit, unclassified, branchFiltered, meta }`; a line is
  `{ code, parentCode, depth, kind, label, amount (null for a heading), flagged, branches, accounts }`. `netProfit` is computed
  from the rows (−Σ of every income / expense account of the range, Regular + Opening, unsynchronised accounts included) and
  equals the layout's profit line whenever the formulas include `UNCLASSIFIED` (the seeded ones do). The unclassified accounts
  are a top-level `unclassified` list (the shared `meta` record stays the same for every report).
- **Balance Sheet answer:** `{ asOf, level, layout, lines, currentProfit, check, checkPassed, unclassified, branchFiltered, meta }`
  (no branch columns – §1.4 lists none); `check` is the value of the layout's `Check` line.
- **Tests:** `FinancialReports.Tests.ps1` FR-00..FR-05, FR-10..FR-13, FR-20..FR-28, FR-30..FR-32. FR-12 closes and re-opens
  FY2026 of the test company to compare the P&L with the Engine (Closing journals and their reversals excluded) and the BS
  `CurrentProfit` at each stage; FR-13 switches the company to `IND_AS` and back. The runner lowers
  `Reporting:InteractiveMaxRows` to 60 so the cap is reached with a small posting.

## 4. As built in C4 (2026-11-27; C4 approved and closed at G3-C4)

- **Decisions:** Y1–Y13 approved (G1-C4, "C4 approved all recommendations"); CF trees approved as drafted (G2-C4).
- **Layouts:** `CF` accepted by every layout endpoint; new optional selector `contra` (column `contra_filter`, migration
  `CashFlowLayouts`, which also checks `cash_flow_section`); validation as §1.5. The standard CF layouts (19 lines each)
  are seeded next to BS / PL; every balance-sheet classification × category is on exactly one line, so the standards leave
  nothing unclassified.
- **Cash Flow answer:** `{ periodFrom, periodTo, from, to, level, columns, layout, lines, netProfit, cashMovement, check,
  checkPassed, openingCash, closingCash, cashReconciles, unclassified, notInCashFlow, comparative, branchFiltered, meta }`.
- **Comparatives:** P&L / BS / CF answers carry `comparative { kind, available, reason, periodFrom, periodTo, from, to,
  asOf, netProfit, currentProfit, check, cashMovement, openingCash, closingCash }`; lines and listed accounts carry
  `comparativeAmount` and `variance`. Both columns are evaluated with every line and account; a row is dropped only when it
  is zero in both (unless `includeZero`).
- **Tests:** FR-14 (cash flow equal to the Engine over Jan–Feb, the closed year and Dec–Jan; isolation), FR-15 (depreciation
  and disposal; unsynchronised account), FR-16 (opening journal), FR-17 (CF validation, `None` note), FR-18 / FR-19
  (comparatives and their boundaries), FR-01 / FR-02 / FR-05 / FR-13 / FR-27 extended; outage cases FR-40 / FR-41 carried
  from C3.
- **Performance (S6):** see `Phase3_C4_Task_Plan.md` §10.
