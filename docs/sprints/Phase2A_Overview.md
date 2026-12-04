This file defines the **Phase 2A – Accounting Foundation** scope, sprint order and shared conventions for this project.
Claude must follow these requirement specifications, together with the individual sprint files listed below, when generating the application.

| Item | Value |
|---|---|
| Phase | 2A (plan §9, Sprints 6–9, ~8 weeks) |
| Status | **Decisions accepted 2026-11-21** (all proposed defaults P2A-Q1..Q15 accepted) · sprint files written 2026-11-21, **awaiting review** |
| Plan | `docs/implementation/Phase2A_Implementation_Plan.md` |
| Sources | `docs/requirements/BaseWorkflow.md` §2.2, §5.7, §6, §7, §8, §10.4–10.6 · `docs/implementation/NEXORA_Implementation_Plan.md` §6.4, §7, §8, §9, §12–§14 · `Phase1_Overview.md` §4 (shared conventions) · `CLAUDE.md` |
| Decisions applied | **D3** years/periods in Accounting Configuration, two-step close · **D4** the Engine validates accounts and periods by gRPC only (no local COA replica) · **D10** amounts `numeric(19,4)`, rates `numeric(19,8)`, one base currency per company · **D11** gapless numbers per organisation + journal type + financial year, assigned at posting · **D12** no automated unit tests · D1, D2, D5–D9 as recorded |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Sprint files

| WP | Sprint file | Service(s) |
|---|---|---|
| 2.1, 2.7 (COA screens) | `ChartOfAccounts.md` | Accounting Configuration, App |
| 2.2, 2.7 (period screens) | `FinancialPeriods.md` | Accounting Configuration, Accounting Engine (`PostingStatus`), App |
| 2.3, 2.7 (journal screens) | `JournalManagement.md` | Accounting Engine, App |
| 2.4, 2.7 (approval screens) | `ApprovalWorkflow.md` | Workflow, User Administration (`ApproverCheck`), Accounting Engine, App |
| 2.5, 2.6, 2.7 (ledger / TB screens) | `PostingEngine.md` | Accounting Engine, User Administration (currency lock), App |

## 2. Sprint order and checkpoints

Every checkpoint follows the context.md §2 procedure: zip snapshot → change → full build 0 warnings / 0 errors →
frontend tsc / lint / build / rule check → complete runtime suite including outage tests → checkpoint log → user review.

| Sprint | Checkpoint | Content | Sprint file | Runtime suite |
|---|---|---|---|---|
| **6** | C1 | Accounting Configuration skeleton: template clone, database, gateway routes, permission and setting catalogue, organisation projection | ChartOfAccounts §1.1 | `AccountingConfig.Tests.ps1` AC-01.. |
| | C2 | Account types and classifications (seed), groups, ledger accounts, template apply, export, events, audit, `AccountLookup` gRPC | ChartOfAccounts | AC |
| | C3 | Financial years and periods, transitions, `PeriodService` gRPC, events (Closed step finished in C7) | FinancialPeriods | AC |
| | C4 | Frontend: Accounts menu, Chart of accounts, Years and periods, help content | ChartOfAccounts §1.7, FinancialPeriods §1.5 | AC, rule check |
| **7** | C5 | Accounting Engine skeleton; journal drafts, lines, validation through gRPC, data scopes, Cancel, Copy | JournalManagement | `Journals.Tests.ps1` JR-01.. |
| | C6 | Frontend: journal list and entry page (submit → auto-approved while no Workflow exists) | JournalManagement §1.6 | JR |
| **8** | C7 | Workflow service: rules, instances, decisions, segregation of duties, `ApproverCheck` gRPC, messages with the Engine; `PostingStatus` and the Closed step of period close | ApprovalWorkflow, FinancialPeriods §1.3 | `Workflow.Tests.ps1` WF-01.., AC |
| | C8 | Posting: gapless numbering, GL entries, balances, immutability (runtime role + triggers), idempotency, `JournalPostedV1`, base-currency lock, reversal | PostingEngine §1.1–§1.4 | `Posting.Tests.ps1` PE-01.. |
| | C9 | Frontend: My approvals, Approval rules, Post / Reverse, posted journal view with approval trail | ApprovalWorkflow §1.5, PostingEngine §1.6 | WF, PE |
| **9** | C10 | General ledger and trial balance APIs and screens, exports (PDF through `createPdf`) | PostingEngine §1.5, §1.6 | `Ledger.Tests.ps1` GL-01.. |
| | C11 | `Phase2AExit.Tests.ps1` (one test per exit criterion), docs (`Local_Development_Setup.md`, service docs, `docs/phase2a_chk.md` browser checklist), close-out | §5 | P2A-EX |

**Start (P2A-Q15):** code starts after Phase 1 sign-off or the user's explicit approval for parallel work.

## 3. Services, databases and ports

| Service | Folder | Database / schema | Local HTTP / gRPC | Container | Gateway upstream paths |
|---|---|---|---|---|---|
| Accounting Configuration | `Api/src/Services/AccountingConfig` | `nexora_acct_config` / `acctcfg` | 7151 / 7152 | 8080 / 8081 | `/api/v1/accounts/chart/{everything}`, `/api/v1/accounts/years/{everything}`, `/api/v1/accounts/periods/{everything}` |
| Accounting Engine | `Api/src/Services/AccountingEngine` | `nexora_acct_engine` / `engine` | 7161 / 7162 | 8080 / 8081 | `/api/v1/accounts/journals/{everything}`, `/api/v1/accounts/ledger/{everything}`, `/api/v1/accounts/trial-balance/{everything}` |
| Workflow | `Api/src/Services/Workflow` | `nexora_workflow` / `workflow` | 7171 / 7172 | 8080 / 8081 | `/api/v1/workflow/{everything}` |

Each service is created from the Sample template (Phase 0 doc §3 "Adding a new service"):
- `MapNexoraDeadLetterEndpoints()`, `RunJasperFxCommands`, migrations at start-up, permission and setting catalogue registration, health, OpenAPI, correlation id.
- Local set-up: database in `tools/local-dev/common.ps1` (`$NexoraDatabases`), connection strings in `configure-secrets.ps1` (the Engine also gets `ConnectionStrings:DatabaseOwner` and its runtime role, PostingEngine §1.3), start/stop in `start-all.bat` / `stop-all.bat`, readiness in `Invoke-RuntimeTests.ps1`, both Ocelot profiles, `Nexora.slnx`.
- **Deferred (user decision):** Dockerfile, Compose service and CI image entries – listed as open items, not built.

### 3.1 Service interactions

| From → To | Kind | Contract | Use |
|---|---|---|---|
| Engine → Accounting Configuration | gRPC | `AccountLookup.GetAccounts`, `AccountLookup.GetChart` | Validate accounts per journal (batched); names and groups for ledger / TB |
| Engine → Accounting Configuration | gRPC | `PeriodService.GetPeriodForDate`, `GetPeriod` | Period of the journal date at submit and immediately before the posting commit |
| Accounting Configuration → Engine | gRPC | `PostingStatus.GetPendingForPeriod`, `GetAccountActivity` | Period close; code change / deactivation of accounts |
| Engine → Workflow | message (command) | `ApprovalRequestedV1`, `ApprovalWithdrawnV1` | Start / withdraw an approval |
| Workflow → Engine | events | `ApprovalStartedV1`, `ApprovalCompletedV1`, `ApprovalRejectedV1` | Journal → Under approval / Approved / Rejected |
| Workflow → User Administration | gRPC | `ApproverCheck.HoldsRole`, `ApproverCheck.GetRoleHolders` | Who may decide a step |
| Engine → User Administration | event | `JournalPostedV1` | Lock the company's base currency |
| User Administration → Accounting Configuration, Engine, Workflow | events | `OrganizationCreatedV1 / UpdatedV1 / StatusChangedV1` | Organisation projection |
| Every service → Audit / User Administration / Configuration | events | `AuditRecordedV1`, `PermissionCatalogRegisteredV1`, `SettingCatalogRegisteredV1` | Phase 1 contracts |

All gRPC calls carry the caller's JWT / service identity and correlation id, use deadlines (`Grpc:DeadlineSeconds`, default 5) and
retries for transient failures (Polly, existing building block). An unavailable dependency returns **503
`dependency_unavailable`** with a clear message to the user (D4); nothing is posted or changed half-way.

## 4. Shared conventions (apply to every Phase 2A sprint file)

Phase 1 conventions (`Phase1_Overview.md` §4) apply unchanged. In particular: UUID v7 keys, implied audit columns,
`xmin` row versions (stale → 409 `concurrency_conflict`), the boolean `active` column (`HasDefaultValue(true).HasSentinel(true)`),
the response envelope, `PagedResult`, list conventions (sort / search / filter, `ExportResult`, `Export:MaxRows`),
FluentValidation, `[HasPermission]` on every endpoint, outbox + inbox, `processed_integration_events`.

Additions for Phase 2A:

### 4.1 Codes
- Account, group, template and financial-year codes: letters (A–Z, a–z), digits, `.`, `-`, `_`; max 30; stored as typed (only
  trimmed); unique per organisation ignoring letter case through an expression index `ux_<table>_code_ci` on
  (`organization_id`, `lower(code)`) created in the migration; looked up with `Code.ToLower() == code.ToLowerInvariant()`.
- Every unique index is registered with `UniqueViolations` so a race returns 409 with the handler's own error code.

### 4.2 Money, dates and currency (D10)
- Amounts `numeric(19,4)`, never floating point; API values are JSON numbers with at most 4 decimals (more → 400 `amount_precision`).
- Exchange rates `numeric(19,8)`. In 2A every journal is in the company's base currency, rate 1; transaction-currency columns exist from the start (Phase 5 activates them).
- Accounting dates are `date` (no time zone); timestamps `timestamptz` in UTC; the UI formats both with the
  `general.date-format` / `general.time-zone` settings.

### 4.3 Organisation scope
- Every accounting table carries `organization_id` = the **company** (financial entity, `is_financial_entity`). Requests use the
  active organisation of the session; a non-financial active organisation gets 400 `organization_not_financial_entity`.
- Accounting Configuration, Engine and Workflow keep a small projection `organizations` (id, parent_id, code, name,
  is_financial_entity, base_currency_code, active) from the organisation events, same pattern as Configuration.
- Engine entities implement `IOrganizationScoped`, `IUnitScoped` (branch) and, for journals, `IOwnedRecord` → the Phase 1 data-scope filters apply.

### 4.4 Events (additions to plan §8)

| Event | Publisher | Consumers |
|---|---|---|
| `LedgerAccountCreatedV1`, `LedgerAccountUpdatedV1`, `LedgerAccountStatusChangedV1`, `AccountGroupChangedV1` | Accounting Configuration | Engine (chart cache eviction); Reporting (Phase 3) |
| `FinancialYearCreatedV1`, `FinancialPeriodStatusChangedV1` | Accounting Configuration | Engine (period cache eviction) |
| `JournalSubmittedV1`, `JournalCancelledV1`, `JournalPostedV1`, `JournalReversedV1` | Engine | User Administration (first `JournalPostedV1` → currency lock); Accounting Configuration (none in 2A); Reporting (Phase 3) |
| `ApprovalRequestedV1`, `ApprovalWithdrawnV1` (commands) | Engine | Workflow |
| `ApprovalStartedV1`, `ApprovalCompletedV1`, `ApprovalRejectedV1` | Workflow | Engine |

Every state change also publishes `AuditRecordedV1` in the same transaction (categories in each sprint file).

### 4.5 Permissions (module `accounts`, `workflow`)

| Service | Keys |
|---|---|
| Accounting Configuration | `accounts.coa.view`, `accounts.coa.create`, `accounts.coa.edit`, `accounts.coa.deactivate`, `accounts.coa.export`, `accounts.coa.apply-template`, `accounts.year.view`, `accounts.year.create`, `accounts.period.open`, `accounts.period.close`, `accounts.period.reopen` |
| Accounting Engine | `accounts.journal.view`, `accounts.journal.create`, `accounts.journal.edit`, `accounts.journal.submit`, `accounts.journal.cancel`, `accounts.journal.post`, `accounts.journal.reverse`, `accounts.journal.export`, `accounts.ledger.view`, `accounts.ledger.export`, `accounts.trial-balance.view`, `accounts.trial-balance.export` |
| Workflow | `workflow.approval.view`, `workflow.approval.decide`, `workflow.rule.view`, `workflow.rule.configure` |

System Administrator receives every key automatically (grants-all). Approving a step is authorised by the rule's
role, not by a global permission (ApprovalWorkflow §1.3).

### 4.6 Settings (registered in the Configuration catalogue)

| Key | Type | Default | Scope | Owner / sprint file |
|---|---|---|---|---|
| `numbering.journal.format` | NumberingFormat | `JV-{FY}-{SEQ:6}` | Organisation | exists (Phase 1); used by PostingEngine §1.2 |
| `numbering.reversal.format` | NumberingFormat | `RV-{FY}-{SEQ:6}` | Organisation | new, registered by the Engine; PostingEngine §1.4 |
| `accounts.coa.max-depth` | Integer (2–10) | 6 | Organisation | ChartOfAccounts §1.3 |
| `accounts.coa.default-standard` | Enum (`IFRS` / `IND_AS`) | IFRS | Global | ChartOfAccounts §1.5 (pre-selects the standard of a new chart; next_step.md 2026-11-24) |
| `accounts.journal.approval-required` | Boolean | false | Organisation | ApprovalWorkflow §1.2 |
| `accounts.reversal.default-date` | Enum (`original`, `today`) | `original` | Organisation | PostingEngine §1.4 |

Technical limits (not business settings) live in `appsettings.json`: `Journals:MaxLines` (500), `Grpc:DeadlineSeconds` (5),
`Chart:CacheSeconds` (300).

### 4.7 Frontend
- New menu group **Accounts** (menu seed in User Administration, both `routes.json` copies, route config), screens per sprint file.
- Every screen: shared `DataTable`, permission-driven actions, row-version 409 handling, date/time from settings, PDF exports
  through `createPdf` (`pdf-settings.json`, `exports.<key>` overrides), help content in `domains/help/content/*`
  (enforced by `Check-FrontendRules.ps1`).
- Amounts are shown with thousands separators and the currency's minor units; entered as plain numbers.

### 4.8 Testing (CLAUDE.md, D12)
No unit tests. Each checkpoint extends the runtime suite in `tests/runtime/` with the sprint file's acceptance criteria,
including outage tests (Accounting Configuration stopped → Engine returns 503, nothing changes). The exit criteria (§5)
become the `Phase2AExit` suite.

## 5. Phase 2A exit criteria → sprint file

| # | Exit criterion (plan §9) | Covered in | Test |
|---|---|---|---|
| X1 | Full manual cycle Draft → Approve → Post → Reverse works | JournalManagement §1.2, ApprovalWorkflow §1.3, PostingEngine §1.2, §1.4 | P2A-EX-01 |
| X2 | Segregation of duties enforced (initiator cannot approve when required; Engine re-check at posting) | ApprovalWorkflow §1.3, PostingEngine §1.2 | P2A-EX-02 |
| X3 | Unbalanced journals rejected at submit and at post | JournalManagement §1.3, PostingEngine §1.2 | P2A-EX-03 |
| X4 | Postings into SoftClosed / Closed periods rejected; close waits for pending journals | FinancialPeriods §1.3, PostingEngine §1.2 | P2A-EX-04 |
| X5 | Posted rows cannot be modified, even with direct SQL as the app role | PostingEngine §1.3 | P2A-EX-05 |
| X6 | Trial balance always balances and equals Σ GL entries | PostingEngine §1.5 | P2A-EX-06 |
| X7 | Gapless numbers per organisation + type + year, no gaps after failed postings | PostingEngine §1.2 | P2A-EX-07 |
| X8 | Duplicate post / reverse requests produce one result | PostingEngine §1.2, §1.4 | P2A-EX-08 |
| X9 | Permissions and data scopes respected on every endpoint and screen | every sprint file | P2A-EX-09 |
| X10 | Every create / edit / approve / post / reverse / period change is audited | every sprint file | P2A-EX-10 |

## 6. Decisions (formerly open questions; **all proposed defaults accepted 2026-11-21**)

| # | Question | Decision | Sprint file |
|---|---|---|---|
| P2A-Q1 | How does a company get its Chart of Accounts? | Empty at first; **Apply standard template** (one seeded, configurable IFRS-style template) only while the company has no groups or accounts; then edited freely | ChartOfAccounts §1.5 |
| P2A-Q2 | COA per company or shared? | **Per company** (financial entity); copy-from-company later | ChartOfAccounts §1.3 |
| P2A-Q3 | Account and group code format | Letters, digits, `.`, `-`, `_`, max 30; stored as typed, unique per company ignoring case; account code immutable after the first posting | §4.1, ChartOfAccounts §1.4 |
| P2A-Q4 | Financial year shape | 12 monthly periods, any start month, no 13th period in 2A | FinancialPeriods §1.1 |
| P2A-Q5 | Period opening | Year creation opens period 1, the rest are Future; further periods opened explicitly; several may be Open | FinancialPeriods §1.2 |
| P2A-Q6 | No approval rule matches | **Auto-approve**; `accounts.journal.approval-required` forces a matching rule | ApprovalWorkflow §1.2 |
| P2A-Q7 | Posting after approval | **Explicit Post** (`accounts.journal.post`) | PostingEngine §1.2 |
| P2A-Q8 | Who approves? | **Role-based**: any active holder of the level's role in the company; independent approver per rule | ApprovalWorkflow §1.3 |
| P2A-Q9 | Dimensions | Branch on header and lines; cost centre deferred; control accounts accept manual journals with a warning until 2B | JournalManagement §1.3 |
| P2A-Q10 | Attachments | Deferred to the Phase 3 Document Service | – |
| P2A-Q11 | Trial balance / ledger source | Engine balances and GL entries (operational); Reporting from Phase 3 | PostingEngine §1.5 |
| P2A-Q12 | Base currency lock | User Administration locks it on the company's first `JournalPostedV1` | PostingEngine §1.2 |
| P2A-Q13 | Immutability | Runtime role `nexora_engine_app` (no UPDATE / DELETE / TRUNCATE on GL) **and** triggers | PostingEngine §1.3 |
| P2A-Q14 | Journal period | Derived from the journal date through `PeriodService` | JournalManagement §1.3 |
| P2A-Q15 | Start while Phase 1 items are open | Sprint files now; code after Phase 1 sign-off or explicit approval for parallel work | §2 |

## 7. Change log and deviations

| Date | Change | Reason |
|---|---|---|
| 2026-11-21 | Phase 2A plan written; P2A-Q1..Q15 accepted as proposed; sprint files written | User approval |
| 2026-11-21 | Details added beyond the plan outline (recorded here for review): `ApprovalStartedV1` (moves the journal to Under approval); `numbering.reversal.format` (reversals have their own gapless sequence, so their numbers must differ from General journals); GL rows without a branch carry the company id as unit (data-scope filters unchanged); `gl_entries` without `modified_*` columns (immutable); `ApprovalWithdrawnV1` and the Withdraw action (plan listed the `Withdrawn` instance status); Cancel also from Approved (otherwise approved-but-unposted journals would block a period close forever); `PostingStatus.GetAccountActivity` (code change / deactivation checks); `AccountLookup.GetChart` (names and groups for ledger / TB without a local replica, D4); `ApproverCheck.GetRoleHolders` (approver names in the inbox); `statement_classifications` seed table; settings `accounts.coa.max-depth`; periods close in date order | Needed for consistent rules; no new architecture |
| 2026-11-23 | C11: **no browser checklist for Phase 2A** – `docs/phase2a_chk.md` is not written (the implementation plan listed it); Phase 2A closes on the automated checks. Exit suite `Phase2AExit.Tests.ps1` (P2A-EX-00..10); in X4 the earlier period (January) counts as closed only around the close attempt, because periods close in date order and later tests still post into January. Service document `docs/implementation/Phase2A_Accounting_Services.md` | User decision ("No need browser checking"); implementation of C11 |
| 2026-11-22 | C10: `account_balances` mapped as a read-only EF entity (`ExcludeFromMigrations`, `IUnitScoped`) so the data-scope filters apply; migration `LedgerReadModel` is empty (model snapshot only). The trial balance reads the chart through `AccountLookup.GetChart` on every request – the `Chart:CacheSeconds` cache is not implemented yet | Implementation of C10 |
| 2026-11-22 | C9: submitter names in My approvals come from `ApproverCheck.GetUserNames` (batched); `GET /journals/{id}/reversal-defaults` added for the reverse dialog (date per `accounts.reversal.default-date`, narration); post / reverse in the journal drawer, posted view with GL rows, reversal links and the approval trail | Implementation of C9 and its two gaps |
| 2026-11-22 | C8: a repeated reverse returns the stored result (idempotency, X8) – "reversing it again → 409" is read as reversing the reversal; posting SoD denials audited as `accounts.journal.post-denied` (Security); `account_balances` and `number_sequences` are plain SQL tables (written only by the posting SQL); local connection strings cap the pool size (`NexoraDbMaxPoolSize`, PostgreSQL 100 connections shared by every service) | Implementation of C8 |
| 2026-11-22 | C7: the setting `accounts.journal.approval-required` is registered and read by the **Engine** at submit and sent in `ApprovalRequestedV1` (`ApprovalRequiredWithoutRule`); the request also carries `UnitPath` (branch ancestry) – message handlers have no user token, so the Workflow cannot read settings or fill its projection at message time, and the Workflow stays free of journal settings. `approval_instances.organization_id` has no FK (an auto-approved request may concern a company the Workflow projection has not seen); `organization_unit_id` is always filled (company id at company level). `ApproverCheck` uses the caller's token (no service identity). `ForbiddenAccessException` gains an optional error code (403 `workflow.initiator_cannot_decide`, `workflow.already_decided`, `workflow.not_approver`, `journal.not_initiator`). `JournalDto` gains `submittedByUserId`, `approvalInstanceId`. The approver's name on a step comes from `ApproverCheck.GetRoleHolders` (it also proves the role) | Implementation of C7 |
| 2026-11-22 | C6: the journal entry page is a **wide drawer** over the list (full screen on phones) instead of the separate routes `/accounts/journals/new` and `/:id` of JournalManagement.md §1.6 – the route registry lists navigation targets only (same pattern as Users / Roles); the form reads its lookups from Engine endpoints `GET /journals/form/accounts`, `/form/branches`, `/form/period?date=` under `accounts.journal.view` (a clerk usually lacks `accounts.coa.view`, `accounts.year.view`, `admin.organization.view`); `ChartAccount` (account_lookup.proto) gains `is_posting_allowed` (9) and `control_kind` (10), additive. Test AZ-15 (Phase 1) waits for recovery instead of asserting once – Sample's gRPC channel stays in its reconnect backoff for a few seconds after User Administration restarts | Implementation of C6 |
| 2026-11-22 | C5: company-level journals and lines carry the **company id** as `organization_unit_id` (never null) so the Phase 1 data-scope filters apply unchanged (JournalManagement.md §1.4 said nullable); line branches are checked against the caller's scope in the use case; `GET /journals/{id}` shows lines without account names when Accounting Configuration is down (`accountNamesAvailable` false) instead of failing; submit approves at once through `ImmediateApprovalGateway` until C7; the Engine keeps its own copy of the organisation projection code (same as Accounting Configuration – candidate for a shared building block later) | Implementation of C5 |
| 2026-11-22 | End of Sprint 6 test run (176/176). Fixes: User Administration's menu seed adds menu permissions owned by other services as inactive placeholders under their owner (FK `menu_items.permission_key`; also fixes a latent fresh-database defect of the Audit / Settings items); chart rules read settings through `IChartSettings` resolved per request (Wolverine cannot build factory-registered gRPC clients); re-open reason validation returns `period.reason_required` | Runtime suite findings |
| 2026-11-22 | C3: `GET /api/v1/accounts/periods/for-date` added for the journal form; `UniqueViolations` maps exclusion violations (23P01) as planned in the design doc; until C7 a close answers 409 `period.close_unavailable` once the order rules have passed. Calendar changes are serialised per company with an advisory lock | Implementation of C3 |
| 2026-11-22 | C2: account activity checks (code locked after the first posting, no deactivation with a balance or pending journals) use a placeholder answering "no activity" until the Engine's `PostingStatus.GetAccountActivity` exists (C7) – correct while nothing can be posted. Code uniqueness across groups and accounts is serialised per company with a PostgreSQL advisory lock (in addition to the two `ux_*_code_ci` indexes). Template JSON lines use `parent` / `type` / `classification` / `cashFlow` / `control` / `contra` / `postingAllowed` | Implementation of C2 |
| 2026-11-22 | C1: organisation projection filled **on demand** with the caller's token instead of a start-up back-fill (no service-to-service identity exists; adding one would be an unapproved security change). New building blocks: `AddNexoraSettingCatalog` (services other than Configuration publish `SettingCatalogRegisteredV1`) and `DependencyUnavailableException` (503 `dependency_unavailable`, D4). New endpoint `GET /api/v1/accounts/chart/context`. The Docker gateway profile gets the accounts routes when Docker work resumes (deferred, like its missing settings route) | Implementation of C1 |
| 2026-11-21 | Database design `docs/implementation/Phase2A_Database_Design.md`. Deviations: the `UniqueViolations` building block also maps exclusion violations (23P01, overlapping financial years); trigger exceptions (P0001) map to 409 `record_immutable`. Sprint files aligned: `journal_lines` FK RESTRICT, `ux_journals_reversal_of`, `approval_steps.independent`, `organizations.path` in the projection | Physical design review |

### Existing code affected (changed during Phase 2A, after approval and with an execution task plan)
- **User Administration:** new gRPC `ApproverCheck` (ApprovalWorkflow §1.4); consumer of `JournalPostedV1` setting `currency_locked` (PostingEngine §1.2); menu seed for the Accounts group.
- **Contracts:** protos under `Protos/accounts/v1/` and `Protos/workflow/v1/`; integration events listed in §4.4.
- **Configuration:** catalogue entries from the new services (no code change; registration by event).
- **`tools/local-dev`, `tests/runtime`, Ocelot profiles, `Nexora.slnx`:** entries for the three services (§3).
- **App:** Accounts menu, routes, screens, help content, PDF export keys.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Do not start a checkpoint until its sprint file is approved (P2A-Q15)
- Apply the shared conventions in §4 and `Phase1_Overview.md` §4 in every Phase 2A sprint file; record any deviation in §7
- Never hardcode accounts, account positions, approval levels or number formats in business logic (BaseWorkflow §10.4–10.5)
