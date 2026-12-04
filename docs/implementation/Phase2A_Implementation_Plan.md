# Phase 2A – Accounting Foundation: Implementation Plan

| Item | Value |
|---|---|
| Phase | 2A – Chart of Accounts, Financial Years and Periods, Journals, Approval Workflow, Posting Engine, General Ledger / Trial Balance (`NEXORA_Implementation_Plan.md` §9, Sprints 6–9, ~8 weeks) |
| Status | **Approved 2026-11-21** – all proposed defaults P2A-Q1..Q15 accepted; sprint files written (`docs/sprints/Phase2A_Overview.md`, `ChartOfAccounts.md`, `FinancialPeriods.md`, `JournalManagement.md`, `ApprovalWorkflow.md`, `PostingEngine.md`), awaiting review |
| Sources | `docs/requirements/BaseWorkflow.md` §2.2, §5.7, §6, §7, §8, §10.4–10.6 · `NEXORA_Implementation_Plan.md` §6.4, §7, §8, §9, §12, §13, §14 · `docs/sprints/Phase1_Overview.md` (shared conventions) · `CLAUDE.md` |
| Decisions applied (final) | **D3** years/periods in the Accounting Configuration Service, two-step close (SoftClosed → Closed) · **D4** the Engine validates accounts and periods by gRPC only (no local COA replica) · **D10** amounts `numeric(19,4)`, exchange rates `numeric(19,8)`, one base currency per organisation, transaction-currency columns present from the start · **D11** gapless numbering per organisation + voucher type + financial year, assigned at posting · **D12** no automated unit tests; runtime suites only · D1, D2, D5–D9 as recorded |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Goal and scope

Deliver the financial core: a configurable Chart of Accounts per company, financial years with monthly periods and a
controlled close, manual journals with configurable approval and segregation of duties, a posting engine that writes
an immutable General Ledger with gapless numbers and running balances, and operational ledger / trial balance views.

### 1.1 In scope (work packages from the master plan)

| WP | Work package | Service |
|---|---|---|
| 2.1 | Chart of Accounts: account types (seeded), group hierarchy, ledger accounts, normal balance, statement classification, cash-flow category, validation, standard COA template | Accounting Configuration |
| 2.2 | Financial years and periods: year creation with monthly periods, open / soft-close / close / re-open with permissions and audit, `PeriodService` gRPC | Accounting Configuration |
| 2.3 | Journal management: draft CRUD, multi-line entry, branch dimension, Submit / Cancel, balance and period validation | Accounting Engine |
| 2.4 | Workflow Service (MVP): approval rules, instances, approve / reject with comments, segregation of duties, "My approvals" | Workflow |
| 2.5 | Posting engine: gRPC validation (`AccountLookup`, `PeriodService`), posting transaction (number, GL entries, balances, outbox), `PostingStatus` gRPC, reversal, immutability, idempotency | Accounting Engine |
| 2.6 | General Ledger / Trial Balance (operational) from engine balances | Accounting Engine |
| 2.7 | Frontend: COA tree editor, ledger account forms, years / periods, journal entry grid, approval inbox and rules, journal view and reversal, ledger and trial balance | App |

### 1.2 Not in scope (later phases)

| Item | Phase |
|---|---|
| Typed vouchers (Receipt, Payment, Contra) and print templates, cash/bank, AR/AP open items and allocation, opening balances, accounting event catalogue and mappings, automatic posting pipeline, year-end close | 2B |
| Financial statements (P&L, Balance Sheet, Cash Flow), statement-line layout tree, registers, Reporting projections | 3 |
| Attachments (Document Service), email / in-app notifications for approvals (Notification Service) | 3 |
| Multi-currency activation (revaluation), intercompany, consolidation | 5 |

---

## 2. Entry conditions (Phase 1 status)

Phase 1 passes all ten exit criteria as automated runtime tests (154/154). Still open: the manual browser run
(`docs/phase1_chk.md`), the deferred Docker/Compose/CI work, the runtime suite after the login redesign, the
contextual-help C2 docs, and the user's final reviews. **Proposal (P2A-Q15):** write and approve the Phase 2A sprint
files now; start code once Phase 1 is signed off or the user explicitly allows parallel work.

---

## 3. Services, databases, ports

All three services are cloned from the Sample service template (`Phase0_Platform_Foundation.md` "Adding a new service")
and follow every Phase 1 convention (Clean Architecture, Wolverine outbox/inbox, EF Core migrations at start-up, permission
catalogue registration, data scopes, audit, OpenAPI, health, correlation id).

| Service | Folder | Ports (HTTP / gRPC) | Database / schema | Gateway routes |
|---|---|---|---|---|
| Accounting Configuration | `Api/src/Services/AccountingConfig` | 7151 / 7152 | `nexora_acct_config` / `acctcfg` | `/api/v1/accounts/chart/*`, `/api/v1/accounts/years/*`, `/api/v1/accounts/periods/*` |
| Accounting Engine | `Api/src/Services/AccountingEngine` | 7161 / 7162 | `nexora_acct_engine` / `engine` | `/api/v1/accounts/journals/*`, `/api/v1/accounts/ledger/*`, `/api/v1/accounts/trial-balance` |
| Workflow | `Api/src/Services/Workflow` | 7171 / 7172 | `nexora_workflow` / `workflow` | `/api/v1/workflow/*` |

Local set-up additions: the three databases in `setup-postgres.ps1` (`$NexoraDatabases`), connection strings in
`configure-secrets.ps1`, start/stop in `start-all.bat` / `stop-all.bat`, readiness and start in
`Invoke-RuntimeTests.ps1`, both ocelot profiles, `Nexora.slnx`. Docker/Compose entries stay deferred (user decision),
listed as open items.

### 3.1 Service interactions

```
                    PeriodService / AccountLookup (gRPC, batched per journal)
 Accounting Engine ───────────────────────────────────────────▶ Accounting Configuration
        ▲   │                                                        │
        │   │ PostingStatus.GetPendingForPeriod (gRPC, period close) │
        │   └◀───────────────────────────────────────────────────────┘
        │ ApprovalRequestedV1 (command)        ApprovalCompletedV1 / ApprovalRejectedV1 (events)
        └──────────────────────────────▶ Workflow ───────────────────────────────▶ Accounting Engine
 Workflow ── ApproverCheck (gRPC: does user X hold role R in organisation O?) ──▶ User Administration
 Accounting Engine ── JournalPostedV1 (first one per organisation) ──▶ User Administration (locks base currency)
 Every service ── AuditRecordedV1 ──▶ Audit;  PermissionCatalogRegisteredV1 ──▶ User Administration
```

---

## 4. Accounting Configuration Service

### 4.1 Entities and tables (outline – details in the sprint files)

| Table | Key columns | Rules |
|---|---|---|
| `account_types` | code (ASSET, LIABILITY, EQUITY, INCOME, EXPENSE), name, normal_balance (Dr/Cr), statement (BS/PL), sort | Seeded, fixed (not editable) |
| `account_groups` | id, organization_id, parent_id, code, name, account_type_code, path, depth, active, row version, audit fields | Hierarchy with materialised path (like organisation units); a group inherits its type from the root group; code unique per organisation ignoring case, stored as typed; deactivation blocked while active children/accounts exist |
| `ledger_accounts` | id, organization_id, group_id, code, name, account_type_code (from group), normal_balance (default from type, overridable only to the type's contra side with a flag), statement_classification, cash_flow_category (Operating / Investing / Financing / Cash / None), is_posting_allowed, is_control_account (+ control_kind: Cash, Bank, Receivable, Payable), currency_code (base currency in 2A), active, row version, audit fields | Postings only to active, posting-allowed accounts; groups never take postings; **no delete** once referenced (only deactivate); code unique per organisation ignoring case; immutable code after first posting |
| `coa_templates` (+ `coa_template_lines`) | template code, name, lines (group/account definitions) | A standard template (IFRS-style, seeded from a JSON file in the service, configurable per deployment); applied to a company on demand (P2A-Q1) |
| `financial_years` | id, organization_id, code (e.g. FY2026), start_date, end_date, status (Open / Closed – year-level, year-end in 2B), row version | Contiguous, non-overlapping per organisation; 12 months (P2A-Q4); the start month free |
| `financial_periods` | id, year_id, organization_id, number (1–12), name (e.g. Jan 2026), start_date, end_date, status (Future → Open → SoftClosed → Closed; Closed → Open by re-open), row version, status history | Status transitions with permissions; re-open audited with a reason; only one period per date |

Organisation = a **financial entity** (Company type) of the User Administration hierarchy; the service keeps a small
projection of organisations from `OrganizationCreatedV1 / UpdatedV1 / StatusChangedV1` (like Configuration).

### 4.2 Business rules (BaseWorkflow §2.2)

- Five fundamental types; a group's type is fixed by its root; accounts inherit it. Statement classification and
  cash-flow category are attributes, independent of the hierarchy, so Phase 3 statements are built from
  classifications, never from hard-coded positions.
- Control accounts (Cash, Bank, Receivable, Payable) are flagged now; in 2A they accept manual journals only with a
  warning (2B sub-ledgers make them restricted – P2A-Q9 note).
- Period close (D3, plan §7.5): **SoftClosed** → the Engine's period check rejects new postings → Accounting
  Configuration asks the Engine `PostingStatus.GetPendingForPeriod` → only when nothing is pending (no Submitted /
  Under approval / Approved journals dated in the period) does the period become **Closed** and
  `FinancialPeriodStatusChangedV1` is published. Re-open needs `accounts.period.reopen` and a reason.

### 4.3 gRPC (`Api/src/Contracts/Nexora.Contracts.Protos/Protos/accounts/v1/`)

| Service.method | Purpose |
|---|---|
| `AccountLookup.GetAccounts(org, ids[])` | Batched validation for one journal: exists, active, posting allowed, type, normal balance, control kind |
| `PeriodService.GetPeriodForDate(org, date)` | Period id, year id, status – called at submit and immediately before the posting commit |
| `PeriodService.GetPeriod(id)` | Status of a known period |

### 4.4 REST API (outline)

`GET/POST /api/v1/accounts/chart/groups`, `PUT /…/groups/{id}`, `POST /…/groups/{id}/deactivate|reactivate`,
`GET/POST /api/v1/accounts/chart/accounts`, `PUT /…/accounts/{id}`, `POST /…/accounts/{id}/deactivate|reactivate`,
`GET /api/v1/accounts/chart/tree`, `GET /api/v1/accounts/chart/accounts/export`, `GET /api/v1/accounts/chart/templates`,
`POST /api/v1/accounts/chart/apply-template`, `GET/POST /api/v1/accounts/years`, `GET /api/v1/accounts/years/{id}/periods`,
`POST /api/v1/accounts/periods/{id}/open|soft-close|close|reopen`.
All lists use the shared list conventions (sort / search / filter, `ExportResult`, `Export:MaxRows`).

### 4.5 Events (outbox) and audit

`LedgerAccountCreatedV1 / UpdatedV1 / StatusChangedV1`, `AccountGroupChangedV1`, `FinancialYearCreatedV1`,
`FinancialPeriodStatusChangedV1` (plan §8). Audit category `MasterData` for COA, `Configuration` for periods; every
change with previous/new values.

---

## 5. Accounting Engine Service

### 5.1 Entities and tables (outline)

| Table | Key columns | Rules |
|---|---|---|
| `journals` | id, organization_id, unit_id (branch, optional), journal_type (General in 2A; Opening/Reversal/Closing reserved), status, draft_reference (temporary), number (null until posted), journal_date, period_id, year_id, narration, currency_code, exchange_rate `numeric(19,8)` (= 1 in 2A), total_debit / total_credit `numeric(19,4)`, source_module / source_document_type / source_document_id / source_event_id (manual: `Manual`), reversal_of_journal_id, reversed_by_journal_id, approval_instance_id, created_by (owner), submitted_by/at, approved_at, posted_by/at, row version, audit fields | Data scope: `IOrganizationScoped` + `IUnitScoped` + `IOwnedRecord` (enforced by the Phase 1 filters) |
| `journal_lines` | id, journal_id, line_no, ledger_account_id, debit, credit (one of them > 0), base_debit, base_credit, description, unit_id (line-level branch, defaults to header) | ≥ 2 lines; Σ debit = Σ credit (and base amounts); amounts > 0 with max 4 decimals |
| `gl_entries` | id, journal_id, line_no, organization_id, unit_id, ledger_account_id, period_id, year_id, posting_date, base_debit, base_credit, currency fields, journal_number, created_at | **Immutable**: app role has INSERT/SELECT only; triggers block UPDATE/DELETE/TRUNCATE (pattern from Audit) |
| `account_balances` | organization_id, ledger_account_id, period_id, unit_id (nullable for org total), debit_total, credit_total, row version | Updated **in the posting transaction**; the trial balance reads it |
| `number_sequences` | organization_id, journal_type, year_id, next_value, format snapshot | Gapless (D11): row lock (`SELECT … FOR UPDATE`), incremented only inside the committing posting transaction; format from Configuration (`numbering.journal.format`, tokens `{FY}`, `{SEQ:n}`, `{BRANCH}`, …) |
| `posting_requests` | idempotency key (journal id + action), result | Repeated Post/Reverse calls return the first result (idempotency) |

### 5.2 Journal lifecycle (plan §7.3, BaseWorkflow §5.7)

```
Draft ──Submit──▶ Submitted ──(rule applies)──▶ Under approval ──approved (all levels)──▶ Approved ──Post──▶ Posted ──Reverse──▶ Reversed
  │                    └──(no rule: P2A-Q6)──────────────────────────────────────────▶ Approved
  └──Cancel──▶ Cancelled          Under approval ──reject──▶ Rejected (copy to a new Draft)
```

- Edit only in Draft (row version). Submit validates: ≥ 2 lines, balanced, all accounts valid (`AccountLookup`),
  the period of the journal date Open (`PeriodService`), the user's data scope for the organisation/branch.
- Submit sends `ApprovalRequestedV1` with type, amount (total debit in base currency), organisation, branch, initiator.
- **Post** (explicit action, `accounts.journal.post`, P2A-Q7) in one database transaction: re-check period (gRPC, just
  before commit) and accounts; re-check segregation of duties (poster/approver ≠ initiator when the rule requires it –
  second line of defence, plan §6.4); allocate the gapless number; insert `gl_entries`; upsert `account_balances`;
  set status Posted; outbox `JournalPostedV1` + audit. Any failure rolls back everything (no number consumed).
- **Reverse**: creates and posts a mirror journal (`journal_type` Reversal, debits/credits swapped, `reversal_of_journal_id`)
  dated on a chosen date in an Open period; the original becomes Reversed; both immutable.
- Postings never change or disappear; corrections only by reversal/adjustment (BaseWorkflow §2.2 rules 4–5).

### 5.3 gRPC provided

`PostingStatus.GetPendingForPeriod(org, period_id)` → counts of Submitted / Under approval / Approved journals (and,
from 2B, unprocessed accounting events).

### 5.4 REST API (outline)

`GET/POST /api/v1/accounts/journals`, `GET/PUT /…/journals/{id}`, `POST /…/journals/{id}/submit|cancel|post|reverse|copy`,
`GET /api/v1/accounts/journals/export`, `GET /api/v1/accounts/ledger?accountId=&from=&to=&unitId=` (opening balance,
lines, running balance, closing balance), `GET /api/v1/accounts/trial-balance?asOf=|periodId=&unitId=&level=` (by
account or group, Σ Dr = Σ Cr shown), with exports.

### 5.5 Events and audit

`JournalPostedV1`, `JournalReversedV1` (plan §8), plus `JournalSubmittedV1` / `JournalCancelledV1` for audit and
Workflow. Audit category `Transaction`: create, edit, submit, approve/reject (from Workflow), post, reverse, cancel.

---

## 6. Workflow Service (MVP)

### 6.1 Entities and tables (outline)

| Table | Key columns |
|---|---|
| `approval_rules` | id, organization_id, unit_id (optional), transaction_type (`accounts.journal`), amount_from / amount_to (base currency), levels (1..n with approver role id per level), require_independent_approver, priority, active, row version |
| `approval_instances` | id, transaction_type, transaction_id, organization_id, unit_id, amount, initiator_user_id, rule_id + rule snapshot, current_level, status (Pending / Approved / Rejected / Withdrawn) |
| `approval_steps` | instance_id, level, approver_role_id, decided_by, decision (Approved / Rejected), comment, decided_at |

### 6.2 Rules

- Rule selection: active rules for the transaction type and organisation; branch-specific beats organisation-wide;
  then the amount range; ties broken by priority (configurable, documented, deterministic).
- No matching rule → auto-approve (P2A-Q6, configurable per organisation through the setting
  `accounts.journal.approval-required`).
- Approver = any active user holding the level's role in the organisation (P2A-Q8), checked through a new User
  Administration gRPC `ApproverCheck.HoldsRole(user, role, organisation)`; segregation of duties: when
  `require_independent_approver`, the initiator can never approve, and one user cannot approve two levels.
- Every decision is audited (category `Transaction`) with the comment; rejection returns the journal to Rejected.
- **My approvals**: pending steps the signed-in user may decide (their roles in the active organisation).

### 6.3 Messages

`ApprovalRequestedV1` (command, Engine → Workflow), `ApprovalCompletedV1`, `ApprovalRejectedV1` (Workflow → Engine).
Idempotent consumers (inbox + processed-event table, Phase 1 pattern).

---

## 7. Permissions (catalogue registration, `{module}.{resource}.{action}`)

| Service | Keys |
|---|---|
| Accounting Configuration | `accounts.coa.view`, `accounts.coa.create`, `accounts.coa.edit`, `accounts.coa.deactivate`, `accounts.coa.export`, `accounts.coa.apply-template`, `accounts.year.view`, `accounts.year.create`, `accounts.period.open`, `accounts.period.close`, `accounts.period.reopen` |
| Accounting Engine | `accounts.journal.view`, `accounts.journal.create`, `accounts.journal.edit`, `accounts.journal.submit`, `accounts.journal.cancel`, `accounts.journal.post`, `accounts.journal.reverse`, `accounts.journal.export`, `accounts.ledger.view`, `accounts.ledger.export`, `accounts.trial-balance.view`, `accounts.trial-balance.export` |
| Workflow | `workflow.approval.view` (own inbox), `workflow.approval.decide`, `workflow.rule.view`, `workflow.rule.configure` |

Approval itself is authorised by the rule's role (not by a global permission); `workflow.approval.decide` only opens the
action. System Administrator receives everything automatically (grants-all).

---

## 8. Frontend (App)

New menu group **Accounts** (menu seed + both `routes.json` copies + route config). Every screen: shared `DataTable`,
data scopes, permissions-driven actions, row-version 409 handling, date format/time zone from settings, PDF exports
through `createPdf` (client header/layout from `pdf-settings.json`), and **help content** in
`domains/help/content/*` (enforced by the frontend rule check).

| Route | Screen | Highlights |
|---|---|---|
| `/accounts/chart` | Chart of accounts | Tree of groups and accounts (type colours), add/edit group or account in a side drawer, deactivate, apply standard template (empty COA only), export |
| `/accounts/periods` | Financial years and periods | Create year (start month), period list with status tags and actions (open, soft-close, close with pending check, re-open with reason) |
| `/accounts/journals` | Journals | List with status/period/branch filters; journal entry page: header (date → period shown, branch, narration), keyboard-friendly line grid (account search, Dr/Cr, description), running totals and difference, Save draft / Submit / Cancel / Post / Reverse / Copy; posted journal view with GL lines and the approval trail |
| `/accounts/approvals` | My approvals | Pending items with amount, initiator, level; approve / reject with comment; history |
| `/accounts/approval-rules` | Approval rules | Rules per organisation/branch, amount ranges, levels and roles, independent-approver flag |
| `/accounts/ledger` | General ledger | Account + date range (+ branch): opening, lines with running balance, closing; drill to the journal |
| `/accounts/trial-balance` | Trial balance | As of date / period, by account or group level, branch filter, totals Dr = Cr, drill to the ledger, export |

---

## 9. Cross-cutting

- **Settings** (Configuration catalogue of the new services): `numbering.journal.format` (exists),
  `accounts.journal.approval-required` (Boolean, organisation), `accounts.reversal.default-date` (Enum: original /
  today).
- **Data scopes**: journals and GL queries filtered by organisation + branch + own records (Phase 1 filters);
  trial balance / ledger of whole-organisation users only, branch-scoped users see their branches.
- **Concurrency**: `xmin` row versions on editable rows; posting serialised per (organisation, type, year) only for
  the number allocation (short lock, plan §12).
- **Base currency lock**: User Administration consumes the first `JournalPostedV1` per organisation and sets
  `currency_locked` (`OrganizationManagement.md` §1.2 note).
- **Unique keys** registered with `UniqueViolations` (409 with the handler's codes).
- **Availability** (D4): Engine → Accounting Configuration gRPC with deadlines and retries; manual actions show a clear
  503 message; at least two replicas in production.

---

## 10. Sprints and checkpoints

Each checkpoint follows the context.md §2 procedure (snapshot → change → full build 0/0 → frontend checks → complete
runtime suite with outage tests → checkpoint log → user review).

| Sprint | Checkpoint | Content | Runtime suite |
|---|---|---|---|
| **6** | C1 | Accounting Configuration service skeleton (template clone, db, gateway, catalogue, organisation projection) | AC-01.. |
| | C2 | COA: types seed, groups, accounts, rules, template apply, export, events, audit, `AccountLookup` gRPC | AC |
| | C3 | Years and periods: create, transitions, `PeriodService` gRPC, events (close step waits for C7) | AC |
| | C4 | Frontend: Accounts menu, Chart of accounts, Years and periods (+ help content) | AC, rule check |
| **7** | C5 | Accounting Engine skeleton; journals Draft CRUD, lines, validation via gRPC, data scopes, Cancel, Copy | JR-01.. |
| | C6 | Frontend: journal list and entry grid (draft, submit without workflow = auto-approve) | JR |
| **8** | C7 | Workflow service: rules, instances, decisions, SoD, `ApproverCheck` gRPC in User Administration, messages with the Engine; period close pending check (`PostingStatus`) | WF-01.., AC |
| | C8 | Posting: gapless numbering, GL entries, balances, immutability (role + triggers), idempotency, `JournalPostedV1`, currency lock, reversal | PE-01.. |
| | C9 | Frontend: My approvals, Approval rules, Post/Reverse, journal view with trail | WF, PE |
| **9** | C10 | Ledger and trial balance APIs + screens, exports (PDF via `createPdf`) | GL-01.. |
| | C11 | `Phase2AExit` suite (one test per exit criterion), docs (`Local_Development_Setup.md`, service docs, `docs/phase2a_chk.md` browser checklist), close-out | P2A-EX |

---

## 11. Exit criteria (plan §9) → evidence

| # | Criterion | Evidence (runtime test) |
|---|---|---|
| X1 | Full manual cycle Draft → Approve → Post → Reverse works | P2A-EX-01 |
| X2 | Segregation of duties enforced (initiator cannot approve when required; Engine re-check) | P2A-EX-02 |
| X3 | Unbalanced journals rejected at submit and at post | P2A-EX-03 |
| X4 | Postings into SoftClosed/Closed periods rejected; close waits for pending journals | P2A-EX-04 |
| X5 | Posted rows cannot be modified, even with direct SQL as the app role | P2A-EX-05 |
| X6 | Trial balance always balances and equals Σ GL entries | P2A-EX-06 |
| X7 | Gapless numbers per organisation + type + year, no gaps after failed postings | P2A-EX-07 |
| X8 | Duplicate post/reverse requests produce one result (idempotency) | P2A-EX-08 |
| X9 | Permissions and data scopes respected on every endpoint and screen | P2A-EX-09 |
| X10 | Every create / edit / approve / post / reverse / period change is audited | P2A-EX-10 |

---

## 12. Sprint specification files (to write and approve before code – plan §13/§14)

`docs/sprints/Phase2A_Overview.md` (scope, order, shared conventions, decisions), `ChartOfAccounts.md`,
`FinancialPeriods.md`, `JournalManagement.md`, `ApprovalWorkflow.md`, `PostingEngine.md` (incl. ledger / trial
balance). Each in the `Feature_Name.md` structure (entities, workflows, rules, table design, APIs, events,
permissions, UI, acceptance).

---

## 13. Open questions (proposed defaults – please confirm or change)

| # | Question | Proposed default |
|---|---|---|
| P2A-Q1 | How does a company get its Chart of Accounts? | Empty at first; **"Apply standard template"** (one seeded, configurable IFRS-style template) on demand, only while the company has no accounts; then edited freely |
| P2A-Q2 | COA per company or shared enterprise-wide? | **Per company** (financial entity); a "copy from another company" action can follow later |
| P2A-Q3 | Account and group code format | Letters, digits, `.`, `-`, `_`, max 30; stored as typed, unique per company ignoring case (Phase 1 code rules); immutable after the first posting |
| P2A-Q4 | Financial year shape | 12 monthly periods; any start month; no 13th adjustment period in 2A |
| P2A-Q5 | Period opening | Year creation opens the first period, the rest are Future; opening further periods is explicit (`accounts.period.open`); several periods may be Open at once |
| P2A-Q6 | No approval rule matches | **Auto-approve** on submit; organisation setting `accounts.journal.approval-required` can force a rule |
| P2A-Q7 | Posting after approval | **Explicit Post** action (`accounts.journal.post`); auto-post on approval as a later setting |
| P2A-Q8 | Who approves? | **Role-based**: any active holder of the level's role in the organisation; independent approver enforced per rule |
| P2A-Q9 | Dimensions in 2A | Branch (organisation unit) on header and lines; cost centre deferred (no master yet); manual journals to control accounts allowed with a warning until 2B |
| P2A-Q10 | Attachments on journals | Deferred to the Phase 3 Document Service |
| P2A-Q11 | Trial balance / ledger source | Engine balances and GL entries (operational); Reporting takes over in Phase 3 |
| P2A-Q12 | Base currency lock | User Administration locks the company's base currency on its first `JournalPostedV1` |
| P2A-Q13 | Immutability protection | Both: dedicated runtime role `nexora_engine_app` (INSERT/SELECT on `gl_entries`) **and** triggers blocking UPDATE/DELETE/TRUNCATE (Audit pattern) |
| P2A-Q14 | Journal period | Derived from the journal date through `PeriodService` (not chosen by the user) |
| P2A-Q15 | Start while Phase 1 items are open | Write and approve sprint files now; code after Phase 1 sign-off or explicit user approval for parallel work |

---

## 14. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Accounting Configuration unavailable blocks posting (D4) | gRPC deadlines/retries, clear 503, two replicas; outage runtime tests |
| Race between period close and posting | Two-step close + period re-check immediately before commit (D3) |
| Number contention on busy organisations | Lock only the sequence row, only inside the commit; per type and year |
| Wrong approval rule chosen | Deterministic precedence, rule snapshot on the instance, audit of the chosen rule |
| Scope creep from 2B (vouchers, AR/AP) | Journal types and source fields reserved now; behaviour only in 2B |
| Data-scope gaps in financial queries | Phase 1 query filters on every Engine entity; P2A-EX-09 |
| UI complexity of the entry grid | Keyboard-first design, running totals, early browser review at C6 |

---

## 15. Effort (estimate, plan §9)

~8 weeks (Sprints 6–9) for the reference squad; with the checkpoint procedure each checkpoint is one review unit
(11 checkpoints). Docker/Compose/CI entries for the new services remain deferred with the rest of the Docker work.

## 16. Next steps

1. Review this plan; confirm or change P2A-Q1..Q15.
2. Write `Phase2A_Overview.md` and the five sprint files from the confirmed answers; approve them.
3. Create the three databases (the `postgres` admin password is entered by the user) and start Sprint 6 / C1.
