# Phase 3 – Checkpoint C6 Execution Task Plan: Report Screens, Viewer, Export and Print

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 14, **C6** – delivered as **C6a** (viewer, export, statements, ledgers, layouts, menu) and **C6b** (registers and sub-ledger screens) |
| Status | **G1-C6 APPROVED 2026-11-27** ("C6 approved all recommendations": W1–W12, E-C6-1..3) – C6a implemented 2026-11-27 (§10), **G3-C6a APPROVED 2026-11-28**; **C6b implemented 2026-11-28 (§11), G3-C6b APPROVED 2026-11-28 – C6 closed**. Gates: **G1-C6** (this plan, the screen specs of §2 and the decisions of §7, including the cross-service items E-C6-1..3), **G3-C6a** and **G3-C6b** (review of each part) |
| Specifications | `FinancialReports.md` §1.7 and `RegistersAndSubledgerReports.md` – both get a screen section from §2 of this plan after G1-C6 |
| Depends on | C3, C4, C5 (closed): every report API; C2 status screen (`/reports/projections`) |
| Scope | Frontend screens for every C3–C5 report, a shared report viewer, drill-down, client CSV / PDF export and print with audit, the statement-layouts screen, the Reports menu (Trial Balance / General Ledger moved from Accounts – P3-Q4), help pages; the small backend pieces the screens need (§3). **Not in C6:** background exports and "My exports" (C10), dashboard (C11), notifications (C7) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-11-27, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | The App has a `reports` domain with only the C2 status screen (`/reports/projections`); the Trial Balance and General Ledger pages live in the `accounts` domain and call the **Engine** endpoints (`/accounts/trial-balance`, `/accounts/ledger`, permissions `accounts.trial-balance.view`, `accounts.ledger.view`) | New pages call the Reporting APIs; the old routes redirect (P3-Q4); a role holding only the old permission would lose the page (W6) |
| F2 | Route registry `App/src/app/routes.json` has an identical copy in User Administration (`Navigation/routes.json`); the menu is seeded by `AuthorizationReferenceDataSeeder`; `Check-FrontendRules.ps1` fails when the copies differ | Every new route is added to both copies and the seed – a User Administration change (E-C6-2) |
| F3 | Client exporters exist: `createPdf` / `pdfSettingsFor(exportKey)` (`shared/pdf/pdfDocument.ts`, settings `public/config/pdf-settings.json` `exports.<key>`), table `toPdf` and CSV writers (`shared/components/data-table/export`) | Reused; one `exports.reports.<report>` entry per report |
| F4 | No report export / print permission or audit exists yet (P3-Q9 planned them for C6); no `reports.pdf.max-rows` setting | Reporting backend additions (§3.1); RP-01 extended again (E-C6-3) |
| F5 | The status screen has no labels for the C5 run kind `Upgrade` and difference kind `Allocation` (raw codes shown) | Fixed in C6a (two labels) |
| F6 | The report APIs answer 503 (company loading, upgrade pending) with `Retry-After`, 413 above 5 000 lines, 403 for foreign branches; every answer has `meta` (freshness, reconciliation, dead letters, reference pending) | The viewer handles all of them in one place |

## 1. Scope and split

| Part | Screens and pieces |
|---|---|
| **C6a** | Shared report viewer and parameter bar; drill-down; export menu (CSV / PDF / print) with `export-log`; **Trial Balance, Profit and Loss, Balance Sheet, Cash Flow, General Ledger, Account Ledger**; **Statement layouts** (`/reports/layouts`, BS / PL / CF); Reports menu and the TB / GL move with redirects; status-screen labels (F5); help pages |
| **C6b** | **Journal register, Voucher register, Transaction summary, Receivable ageing, Payable ageing, Party statement** (customer / supplier, printable); help pages |

Each part ends with its own verification and review (G3-C6a, G3-C6b); C6b starts after G3-C6a.

## 2. Screen specifications

### 2.1 Shared report viewer (C6a)

- **Parameter bar** (per report, only what its API takes): company (active company, read-only), branches (multi-select of the
  user's units; empty = all permitted), period range or as-of date (calendar-aware pickers from the year / period list),
  level, columns (total / branch), comparative (none / previous period / previous year), include zero, report-specific
  filters. "Run" loads; parameters are kept in the URL query (shareable, back button, drill-down returns to them).
- **Status strip** from `meta`: "Data as of <time>"; amber "N postings not yet in reports (lag m:ss)" when pending / stale;
  red "Reconciliation found differences" when `reconciliationStatus = Drift` (link to `/reports/projections` for users with
  `reports.projection.view`); "Some names are not synchronised yet" when `referenceDataPending`; dead-letter notice when the
  company has dead-lettered events; "Filtered to branches …" when `branchFiltered`.
- **Errors:** 503 → "Reporting data is still being prepared" with automatic retry after `Retry-After` (max 6 tries, then a
  Retry button); 413 → "N lines – narrow the range" (background export arrives with C10); 403 → access denied panel; 400 →
  the field messages under the parameter bar.
- **Check banner:** statements with a check line show green "Balanced" / red "Does not balance by X – check line"; never hidden.
- **Unclassified warning:** when `unclassified` is not empty – "N accounts are not on any line" with a link to the layouts
  screen (layout permission) and the list.
- **Table:** Ant Design table, sticky header, right-aligned amounts in the company's format (`formatAmount`), negative in
  parentheses, totals row in bold; statement lines indented by `depth`, headings without amount; `level=account` rows
  expandable; branch columns as extra columns; comparative adds "Comparative" and "Variance" columns (variance % when the
  comparative is not 0). Not available comparative → a note with the API's reason, columns hidden.
- **Drill-down (W3):** statement / Trial Balance account → Account Ledger for the same range and branches; ledger line →
  the journal in the Accounts journal drawer (`/accounts/journals?open=<id>`; voucher types open the voucher drawer); every
  drill keeps the parameters so "Back" returns to the report.
- **Export menu (§2.4):** CSV, PDF, Print – shown only with the family's export / print permission.
- **Responsive:** parameter bar collapses into a drawer below `md`; tables scroll horizontally; print layout via PDF.

### 2.2 Statement and ledger screens (C6a)

| Route | Report | Specific elements |
|---|---|---|
| `/reports/trial-balance` | Trial Balance | as-of / period-range switch; level account / group depth 1..n; columns total / branch; opening / period / closing debit-credit columns; balanced flag |
| `/reports/profit-and-loss` | P&L | period range; level line / account; branch columns; comparative; net profit line emphasised; layout name and "company layout" tag |
| `/reports/balance-sheet` | Balance Sheet | as-of; level; comparative; check banner; current profit line marked "not yet closed" |
| `/reports/cash-flow` | Cash Flow | period range; level; branch columns; comparative; check banner; opening cash / cash movement / closing cash block with "Cash reconciles" tick; "Not in cash flow" note listing `notInCashFlow` |
| `/reports/general-ledger` | General Ledger | period range or dates; accounts filter (searchable multi-select); paged lines with running balance; per-account opening / totals / closing |
| `/reports/account-ledger` | Account Ledger | account (required), party filter, range; paged lines; journal drill |

### 2.3 Statement layouts screen (C6a, `/reports/layouts`)

Tabs BS / PL / CF. Shows the effective layout (standard name / version or "Company layout"), the line tree (indent, kind
badge, selector summary, sign, formula), and the validation result (errors red, warnings amber, the unclassified list).
With `reports.layout.configure` and company-wide scope: **Customise** (copies the standard), **Edit** (tree editor: add /
move / indent / delete lines; per line kind, label, sign; selector pickers for classifications, cash-flow categories, `contra`
(any / contra only / non-contra), groups and accounts (company copy only), exclusions; CF: section and non-cash; formula
editor with code autocomplete and live syntax check), **Validate**, **Save** (server validation errors mapped to lines; 409
on a stale version → reload prompt), **Reset to standard** (confirm). Standard layouts are read-only.

### 2.4 Export, print and audit (C6a, used by C6b)

1. Before a file is produced the viewer calls `POST /api/v1/reports/{report}/export-log { format: csv|pdf, parameters,
   rowCount }` (§3.1). 403 stops the export with the access-denied message; 200 continues.
2. **CSV:** the rows as shown (all pages fetched up to the 5 000-line cap), header with report name, company, parameters,
   generated at, data as of; UTF-8 with BOM; amounts unformatted (invariant decimal).
3. **PDF / Print:** `createPdf` with `pdfSettingsFor('reports.<report>')` (landscape for ledgers, registers and branch
   columns); title block (company, report, parameters, data as of, layout), table, check / reconciliation notes, footer with
   page numbers; above `reports.pdf.max-rows` the PDF / Print items are disabled with "Too many lines for PDF – export CSV".
4. Print = the PDF opened in a new tab for the browser's print dialog (audited as `print`).

### 2.5 Register and sub-ledger screens (C6b)

| Route | Report | Specific elements |
|---|---|---|
| `/reports/journal-register` | Journal register | date range, types, source modules, number range; status tag Posted / Reversed (reversing number as link); totals footer; journal drill |
| `/reports/voucher-register` | Voucher register | date range, voucher types, bank / cash accounts (ledger accounts of control kind Bank / Cash), mode, party; totals per account and type; receipts / payments summary |
| `/reports/transaction-summary` | Transaction summary | date range; group by + then by (account, journal type, source module, period); accounts filter; drill from an account row to the Account Ledger |
| `/reports/receivable-ageing` | Receivable ageing | as-of date, basis (company default shown), group by party / category / branch, parties / categories filter, show items; bucket columns from the answer's labels; "Unallocated" column; reconciliation panel per control account (flagged differences red); "consistent" note; settings-fallback notice; party row → statement |
| `/reports/payable-ageing` | Payable ageing | as above, payable route |
| `/reports/party-statement` | Party statement | ledger switch (customer / supplier; both offered for a Both party), party (searchable), date range; opening, transactions with running balance, closing; allocations of the range; open items with age and bucket; difference flag; printable PDF (statement layout, `exports.reports.party-statement`) |

### 2.6 Menu, routes and help

- **Reports menu** (order): Trial balance, Profit and loss, Balance sheet, Cash flow, General ledger, Account ledger,
  Journal register, Voucher register, Transaction summary, Receivable ageing, Payable ageing, Party statement, Statement
  layouts, Reporting data status. Each item's permission = the report family's view permission.
- **Moved (P3-Q4):** "Trial balance" and "General ledger" leave the Accounts menu; `/accounts/trial-balance` →
  `/reports/trial-balance`, `/accounts/ledger` → `/reports/general-ledger` (client redirects keeping the query). The Engine
  endpoints stay (verification).
- **Help:** one help page per new screen in the help registry (what the report shows, parameters, status strip, check and
  reconciliation notes, export); existing TB / GL help moved.

## 3. Backend and cross-service changes

### 3.1 Reporting (within C6)

| Change | Detail |
|---|---|
| Permissions | `reports.statements.export` / `.print`, `reports.ledger.export` / `.print`, `reports.registers.export` / `.print`, `reports.receivables.export` / `.print`, `reports.payables.export` / `.print` (P3-Q9) |
| Setting | `reports.pdf.max-rows` (Integer, default 5 000, 100–20 000, organisation overridable) |
| Endpoint | `POST /api/v1/reports/{report}/export-log { format, parameters, rowCount }` – report key from a fixed list mapped to its family; checks `<family>.export` (csv) or `<family>.print` (pdf / print) for the user (in-handler permission check through the existing permission source – W8), the branch scope of `parameters.unitIds` (403 for foreign units), `rowCount` ≤ cap; audits `reports.exported` / `reports.printed` (category `Report`, report, format, parameters, row count); answers `{ allowed, pdfMaxRows }` |
| Tests | `FinancialReports.Tests.ps1` / `Registers.Tests.ps1` additions (§6) |

### 3.2 Changes outside C6 – **each needs its own approval**

| # | Change | Why |
|---|---|---|
| **E-C6-1** | **Frontend structure:** remove the Engine-based TB / GL pages and their help from the `accounts` domain (replaced by redirects) | One TB / GL in the product (P3-Q4) |
| **E-C6-2** | **User Administration:** `Navigation/routes.json` (identical copy), menu seed (Reports menu, items moved), **role-grant migration** – roles holding `accounts.trial-balance.view` also get `reports.statements.view`, roles holding `accounts.ledger.view` get `reports.ledger.view` (one-time, audited) so nobody loses the moved pages (W6) | Menu and access continuity |
| **E-C6-3** | **Closed C1 test RP-01:** expected permission and setting catalogue extended | Catalogue changes |

## 4. Code affected

| Area | Files (new unless noted) |
|---|---|
| App `domains/reports` | `components/viewer/*` (ReportViewer, ParameterBar, StatusStrip, CheckBanner, ExportMenu, ReportTable, ComparativeColumns), `pages/*` (one per report, Layouts page), `services/*` (report and layout API clients, export-log), `hooks/*` (React Query), `models/*` (answer types), `components/layouts/*` (tree editor, selector pickers, formula editor) |
| App shared | `pdf-settings.json` (`exports.reports.*`), router (`routeConfig.tsx`, `routes.json`), help registry and content |
| App `domains/accounts` | remove TB / GL pages, hooks, help (E-C6-1); keep components used elsewhere |
| App `domains/reports/components/statusLabels.ts` | `Upgrade`, `Allocation` labels (F5) |
| Reporting | catalogue (permissions, setting), `ExportLog.cs` (request, validator, handler), controller endpoint |
| User Administration | routes.json copy, `AuthorizationReferenceDataSeeder` (menu), role-grant migration (E-C6-2) |
| Tests | FR / RG additions, RP-01 (E-C6-3), menu checks in the User Administration suite if present, `Check-FrontendRules.ps1` |

## 5. Implementation sequence

| Step | Work | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P3-C6-*`; screen sections into the two sprint files | **G1-C6** |
| S1 | Reporting: permissions, setting, `export-log`, tests | |
| S2 | Viewer core (parameter bar, status strip, errors, table, comparative, branch columns), services, models | |
| S3 | Statement and ledger pages; drill-down; export / print | |
| S4 | Layouts screen (read, customise, editor, validate, reset) | |
| S5 | Menu, routes, redirects, role-grant migration (E-C6-2), removal of the Engine TB / GL pages (E-C6-1), status labels, help | |
| S6 | Verification C6a (§6) and stop | **G3-C6a** |
| S7 | Register and sub-ledger pages, export / print, help | |
| S8 | Verification C6b (§6), complete suite, docs; stop | **G3-C6b** |

## 6. Verification (no unit tests – CLAUDE.md)

| Check | Where |
|---|---|
| Frontend typecheck, lint, production build, `Check-FrontendRules.ps1` (route copies, route ↔ permission, help coverage, forbidden patterns) | every part |
| FR-50 `export-log`: csv needs `.export`, pdf / print need `.print` (403 without), audited `reports.exported` / `reports.printed` with format / row count, foreign unit 403, row count above the cap 400, unknown report 404 | C6a |
| RG-20 `export-log` for the register / receivable / payable families | C6b |
| RP-01 catalogue (E-C6-3); User Administration: Reports menu items and permissions seeded, TB / GL moved, role-grant migration gives `reports.*.view` to roles with the old keys (UA suite addition) | C6a |
| Complete runtime suite with outage tests (build the solution first – the runner does not build) | C6a, C6b |
| UI behaviour (layouts, drill, export files, responsive) – W10 | per decision |

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation |
|---|---|---|
| W1 | Split into C6a (viewer, statements, ledgers, layouts, menu) and C6b (registers, sub-ledger) with a review after each | Yes |
| W2 | Parameters kept in the URL query (shareable links, back / drill return) | Yes |
| W3 | Drill-down targets: account → Account Ledger (same range / branches); line → Accounts journal / voucher drawer | Yes |
| W4 | 503 auto-retry following `Retry-After`, at most 6 tries, then a Retry button | Yes |
| W5 | Comparative shown as Comparative + Variance (+ %) columns; hidden with the API's reason when not available | Yes |
| W6 | One-time role-grant migration so roles with `accounts.trial-balance.view` / `accounts.ledger.view` keep the moved pages | Yes |
| W7 | Remove the Engine-based TB / GL pages (E-C6-1); keep the Engine endpoints | Yes |
| W8 | `export-log` checks the family's export / print permission inside the handler (one endpoint for every report) through the existing permission source; the 403 is audited like the attribute's | Yes |
| W9 | CSV / PDF limited to the interactive cap (5 000 lines) and PDF additionally to `reports.pdf.max-rows`; larger → C10 | Yes |
| W10 | UI verification: automated frontend checks plus the API tests; **no browser checklist** (as Phase 2A) – optional user walkthrough at G3 | Automated only |
| W11 | Statement layout editor in C6a with full editing (tree, pickers, formula) – not read-only first | Full editing |
| W12 | E-C6-1, E-C6-2, E-C6-3 | Approve |

## 8. Risks

| # | Risk | Mitigation |
|---|---|---|
| K1 | Size of C6a (viewer + 6 reports + layout editor) | Split (W1); viewer built once and reused by all reports |
| K2 | In-handler permission check in `export-log` must match the attribute's behaviour (cache, 503 when the permission source is down) | Use the same permission source; FR-50 covers allow / deny / unavailable |
| K3 | Role-grant migration touches user access | One-time, additive only, audited; listed in the G3 report |
| K4 | No automated UI tests | Strict typing of API models, rule check, API tests for every server behaviour the screens rely on; optional walkthrough |
| K5 | Large tables in the browser (5 000 rows) | Virtualised table body for ledgers / registers |

## 9. Close-out

Per part: plan §17 row, Overview §7, sprint-file screen sections as built, `context.md`; report with checks, findings and
remaining risks; stop for G3-C6a / G3-C6b. C7 onwards not started without the user's go-ahead.

## 10. C6a implementation record (2026-11-27)

### 10.1 Built

| Step | Delivered |
|---|---|
| S1 | Reporting: 10 permissions `reports.{statements,ledger,registers,receivables,payables}.{export,print}`, setting `reports.pdf.max-rows` (Integer 100–20 000, default 5 000), `POST /api/v1/reports/{report}/export-log` (`ExportLog.cs`, in-handler permission via `IPermissionGuard`, scope fail-closed, interactive cap and PDF cap, audit `reports.exported` / `reports.printed`, category Report) |
| A-C6-1 | Reporting: `GET /api/v1/reports/form?report=` and `GET /api/v1/reports/form/parties` (`ReportForm.cs`, `ReportFormReader.cs`) – see §10.2 |
| S2 | `domains/reports`: models (`reportModels`, `reportParams`, `reportFormat`, `reportOptions`, `drillDown`, `layoutModels`, `layoutTree`), services (`reportService` incl. export-log, `layoutService`), hooks (`useReportData` with the 503 retry 5 s × 6, `useReportScreen`, `useReportExport`), viewer components (`ReportShell`, `ParameterBar` with drawer below `md`, `ParamFields`, `PartyField`, `StatusStrip`, `ReportError`, `CheckBanner` / `UnclassifiedNotice`, `ExportMenu`, `StatementTable`, `ReportViewer`) |
| S3 | Pages `TrialBalancePage`, `ProfitAndLossPage`, `BalanceSheetPage`, `CashFlowPage`, `GeneralLedgerPage`, `AccountLedgerPage`; drill account → Account Ledger (same range / branches; as-of → financial year to the date), journal → `JournalViewDrawer`; CSV (preamble, invariant numbers, BOM) / PDF / Print through `export-log`; `pdf-settings.json` `exports.reports.*` (landscape for TB and ledgers; statements portrait unless branch columns) |
| S4 | `StatementLayoutsPage` (tabs BS / PL / CF): summary, validation panel, line tree; Customise / Edit / Validate / Reset; editor with add / child / up / down / indent / outdent / delete, line fields, selector pickers (classifications, categories, contra any / contra / non-contra, groups, accounts, exclusions; CF section and non-cash), formula field with code autocomplete and live check; save errors mapped to lines; 409 → reload prompt |
| S5 | Routes (7) in `app/routes.json` = User Administration copy and `routeConfig.tsx`; redirects `/accounts/ledger` (→ account-ledger with `accountId`, else general-ledger) and `/accounts/trial-balance` with parameter translation; menu seed (Reports: Trial balance 10, P&L 20, BS 30, CF 40, General ledger 50, Account ledger 60, Statement layouts 80, status 90); `MoveReportScreens` (start-up, once, audited) repoints the two Phase 2B items and grants the new view keys (E-C6-2); Engine TB / GL pages, hooks, service, models, columns and help removed (E-C6-1); status labels Upgrade / Allocation; help for the seven screens |
| S6 | FR-50 (export-log), FR-51 (form, party search), FR-52 (menu + one-time grants, User Administration restart); RP-01 catalogue (E-C6-3); AC-22 menu expectation (items moved, codes kept) |

### 10.2 Additions and deviations (for G3-C6a)

| # | Item | Why |
|---|---|---|
| A-C6-1 | New Reporting endpoints `/reports/form` and `/reports/form/parties` (view permission of the screen checked in the handler, like W8) | The Engine form endpoints check `accounts.ledger.view` / `accounts.trial-balance.view`; a user with only `reports.*` keys could not load periods, branches and accounts. Reporting already holds this reference data |
| D-C6-1 | The PDF / Print items are not disabled in advance above `reports.pdf.max-rows`; the click is refused by `export-log` (400 `report.pdf_too_large`, message "export CSV instead") | The limit is a company setting known to the server; asking before every render would add a call per report |
| D-C6-2 | Menu codes `accounts.trial-balance` / `accounts.ledger` kept (now under Reports); the move and the grants run as an audited start-up command instead of a database migration | Codes cannot be renamed; a migration cannot write audit records through the outbox |
| D-C6-3 | Ledger journal drill opens the Journals drawer for every line (vouchers are journals too) | One drawer that already shows voucher journals |
| D-C6-4 | Data hooks follow the existing `useAsyncData` pattern, not React Query (§4 named React Query) | The App has no React Query; same behaviour as every other screen |
| D-C6-6 | Verification: build 0 / 0; frontend typecheck, lint, production build, Check-FrontendRules 0 violations; **complete runtime suite with outage tests 456 / 456** (incl. FR-50..52, RP-01, AC-22). One defect found and fixed during verification: the form handler class was not discovered by Wolverine (suffix must be exactly `Handler`) | – |
| D-C6-5 | Small edits in closed code: C2 `projectionModels` kind types + `ReconciliationRunDrawer` Allocation label (F5); help links in `bankAccountsHelp`, `financialPeriodsHelp`, `openingBalancesHelp` to the new routes; test AC-22 (menu) and RP-01 (catalogue) | Direct consequences of F5 / E-C6-1..3 |

**G3-C6a approved 2026-11-28.**

## 11. C6b implementation record (2026-11-28)

### 11.1 Built

| Step | Delivered |
|---|---|
| S7 Reporting | Report form (A-C6-2): `accounts[].controlKind` (bank / cash filter of the voucher register), `partyCategories` (ageing filter); party search by ledger – receivable screens search customers and Both parties, payable screens suppliers and Both parties, other screens every type (an explicit `partyType` still wins) |
| S7 App | Models `registerModels` (C5 answers, choices), `registerOptions` (options, parameters in words, `LEDGERS` receivable / payable configuration), `reportApiPath` (receivable / payable keys → `receivables/…`, `payables/…`); hooks `usePagedReportScreen`, `allPages`, `useScreenExport`; fields `SelectField`, `MultiSelectField` (tags for source modules), `TextField`, `SwitchField`, `PartiesField` (multi, server search); `PartyField` label / placeholder / required |
| S7 pages | **Journal register** (dates, types, source modules, number range, branches; status Posted / Reversed with reversing number and date, "Reverses" column, totals of the whole range, journal drawer); **Voucher register** (types, bank / cash accounts from `controlKind`, mode, party, branches; instrument, payee, party, counter account; totals per account and type, receipts / payments); **Transaction summary** (group by + then by, accounts; account rows drill to the Account Ledger with the same dates / branches); **Receivable / Payable ageing** (as-of, basis with company default shown, group by, parties, categories, branches, open items switch; bucket columns from the answer, unallocated column, expandable items, reconciliation panel per control account with flagged differences, consistency note, settings-fallback notice; party row → statement from the start of the financial year to the ageing date); **Customer / Supplier statement** (party search, dates – default year to date –, branches; summary, opening / transactions with running balance / closing, allocations with reversed status, open items with age and bucket, difference flag, link to the other ledger's statement for a Both party) |
| S7 export | CSV / PDF / Print of every screen through `export-log` (all pages for the registers; ageing with its items and the reconciliation as notes; statement in statement layout – opening, transactions, closing, open items – portrait); `pdf-settings.json` `exports.reports.*` for the seven keys |
| S7 menu / routes / help | Seven routes in `routes.json` = User Administration copy and `routeConfig.tsx`; menu seed (Journal register 62, Voucher register 64, Transaction summary 66, Receivable ageing 70, Payable ageing 72, Customer statement 74, Supplier statement 76) with the three view keys as placeholders until Reporting registers them; help `registerReportsHelp`, `subledgerReportsHelp` |
| S8 | RG-20 (`Registers.Tests.ps1`): export-log of the three families, form additions and family permission, party search by ledger, menu items |

### 11.2 Additions and deviations (for G3-C6b)

| # | Item | Why |
|---|---|---|
| D-C6-7 | The party statement is **two screens** – `/reports/customer-statement` (`reports.receivables.view`) and `/reports/supplier-statement` (`reports.payables.view`) – instead of one `/reports/party-statement` with a ledger switch; for a party of type Both a link opens the statement on the other ledger (with that ledger's permission) | A route and a menu item carry exactly one permission (`routes.json`, menu seed); one route would hide the statement from a user with only one of the two families. Same split as the C5 API (one route per ledger) |
| A-C6-2 | Report form additions: `controlKind` per account, `partyCategories`; party search filtered by the screen's ledger | The voucher register's bank / cash filter and the ageing's category filter need them; the parties of a statement must be of that ledger |
| D-C6-8 | Small edits in C6a code (approved at G3-C6a): `PartyField` (label, placeholder, required; shared search hook), `drillDown` (`defaultDates` moved from `ledgerFields`, from / to in `accountLedgerUrl`, year-to-date, statement URL), `reportParams` list keys, `reportService.run` path map | Reuse instead of copies |
| D-C6-9 | Source-module filter is free text (tags) | The source modules are not a fixed list (any module may post) |
| D-C6-10 | Verification: build 0 / 0; frontend typecheck, lint, production build, Check-FrontendRules 0 violations (34 routes, 33 help screens); Registers suite 15 / 15 (incl. RG-20); **complete runtime suite with outage tests 449 / 457** – the 8 failures were all RR-00..RR-07: RR-00's chart template call got a 503 right after RS-14 restarted User Administration, and the other RR cases depend on that set-up; **ReportingReferenceReconcile rerun with outage tests 8 / 8**. No C6b code involved | – |
| D-C6-11 | Fix during G3-C6b review (2026-11-28): the ageing Customers / Suppliers multi-select (and every register multi-select) shook after a value was chosen – `maxTagCount="responsive"` in a box sized only by min / max width re-measured its tags in a resize loop. The boxes now have a fixed width (`w-64` party, `w-56` list filters). Typecheck, lint, Check-FrontendRules clean | – |
