# Accounting services – Technical overview (Phase 2A)

| Item | Value |
|---|---|
| Services | Accounting Configuration (`nexora-acctcfg`), Accounting Engine (`nexora-engine`), Workflow (`nexora-workflow`) |
| Specs | `docs/sprints/Phase2A_Overview.md`, `ChartOfAccounts.md`, `FinancialPeriods.md`, `JournalManagement.md`, `ApprovalWorkflow.md`, `PostingEngine.md` |
| Physical design | `docs/implementation/Phase2A_Database_Design.md` |
| Sprint logs | `Phase2A_Sprint6_Plan.md` … `Phase2A_Sprint9_Plan.md` |
| Author | admin@nexroa.com – © 2026 NEXORA |

All three services follow the Sample template (Clean Architecture: Api → Application → Domain, Infrastructure behind ports),
use Wolverine with the transactional outbox / inbox on RabbitMQ, EF Core on PostgreSQL (snake_case), Redis for caches,
JWT authentication with permission checks through User Administration, and the Phase 1 data-scope filters
(`IUnitScoped`). Every write is audited through `AuditRecordedV1`.

---

## 1. Responsibilities and ports

| Service | Owns | HTTP / gRPC (local) | Database / schema |
|---|---|---|---|
| Accounting Configuration | Chart of accounts (types, classifications, groups, accounts, templates), financial years and periods | 7151 / 7152 | `nexora_acct_config` / `acctcfg` |
| Accounting Engine | Journals (draft → posted / reversed), posting, general ledger rows, balances, numbering, general ledger and trial balance reads | 7161 / 7162 | `nexora_acct_engine` / `engine` |
| Workflow | Approval rules, approval instances and steps, approver decisions | 7171 / 7172 | `nexora_workflow` / `workflow` |

Through the gateway (port 17000) every route is under `/api/v1/accounts/…` or `/api/v1/workflow/…`
(`Gateway/ocelot.Development.json`).

```
            ┌──────────────────────┐  AccountLookup / PeriodService (gRPC)  ┌──────────────────────┐
            │ Accounting           │ ◄──────────────────────────────────── │ Accounting Engine    │
            │ Configuration        │ ────────────────────────────────────► │                      │
            └──────────────────────┘     PostingStatus (gRPC)               └──────────┬───────────┘
                                                                                       │ ApprovalRequested / Withdrawn
                         ApproverCheck (gRPC)                                          ▼ ▲ ApprovalStarted / Completed / Rejected
            ┌──────────────────────┐ ◄──────────────────────────────────── ┌──────────────────────┐
            │ User Administration  │                                       │ Workflow             │
            └──────────────────────┘                                       └──────────────────────┘
```

---

## 2. HTTP endpoints

### Accounting Configuration
| Route | Permission | Purpose |
|---|---|---|
| `GET /accounts/chart/context` | `accounts.coa.view` | Company, base currency, settings for the chart screen |
| `GET /accounts/chart/types`, `/classifications`, `/tree`, `/templates` | `accounts.coa.view` | Reference data, chart tree, templates with line counts |
| `GET/POST/PUT /accounts/chart/groups[/{id}]`, `POST …/deactivate`, `…/reactivate` | `accounts.coa.view` / `create` / `edit` / `deactivate` | Account groups |
| `GET/POST/PUT /accounts/chart/accounts[/{id}]`, `POST …/deactivate`, `…/reactivate` | as above | Ledger accounts |
| `GET /accounts/chart/accounts/export` | `accounts.coa.export` | Export (audited) |
| `POST /accounts/chart/apply-template` | `accounts.coa.apply-template` | Apply a template once to an empty chart (409 `coa.not_empty` otherwise) |
| `GET/POST /accounts/years`, `GET /accounts/years/{id}/periods` | `accounts.year.view` / `create` | Financial years and their periods |
| `GET /accounts/periods/current`, `/for-date`, `/{id}/history` | `accounts.year.view` | Period lookups and status history |
| `POST /accounts/periods/{id}/open`, `/soft-close`, `/close`, `/reopen` | `accounts.period.open` / `close` / `reopen` | Period transitions (date order; a close waits for pending journals) |

### Accounting Engine
| Route | Permission | Purpose |
|---|---|---|
| `GET /accounts/journals`, `/export` | `accounts.journal.view` / `export` | List (server-side paging, sort, filter) and export |
| `GET /accounts/journals/form/accounts`, `/form/branches`, `/form/period` | `accounts.journal.view` | Lookups for the entry drawer |
| `GET /accounts/journals/{id}`, `/{id}/gl-entries`, `/{id}/reversal-defaults` | `accounts.journal.view` | Detail, posted rows, reversal defaults |
| `POST /accounts/journals`, `PUT /{id}` | `accounts.journal.create` / `edit` | Draft create and edit |
| `POST /{id}/submit`, `/withdraw` | `accounts.journal.submit` | Submit for approval, withdraw |
| `POST /{id}/post` | `accounts.journal.post` | Post (idempotent; segregation of duties re-checked) |
| `POST /{id}/reverse` | `accounts.journal.reverse` | Reverse (idempotent; repeated request returns the stored result) |
| `POST /{id}/cancel`, `/copy` | `accounts.journal.cancel` / `create` | Cancel a draft, copy into a new draft |
| `GET /accounts/ledger`, `/export`, `/form` | `accounts.ledger.view` / `export` | General ledger: opening, running balance, closing |
| `GET /accounts/trial-balance`, `/export`, `/verify`, `/form` | `accounts.trial-balance.view` / `export` | Trial balance (as of / period, group level), verify balances against GL rows |

### Workflow
| Route | Permission | Purpose |
|---|---|---|
| `GET/POST/PUT /workflow/rules[/{id}]`, `POST …/deactivate`, `…/reactivate` | `workflow.rule.view` / `configure` | Approval rules (amount ranges, up to `Workflow:MaxLevels` levels) |
| `GET /workflow/roles`, `/workflow/instances` | `workflow.rule.view` | Roles for rule levels, instance list |
| `GET /workflow/approvals/mine`, `/history`, `/{id}`, `/by-transaction/{type}/{id}` | `workflow.approval.view` | My approvals, history, trail of one transaction |
| `POST /workflow/approvals/{id}/approve`, `/reject` | `workflow.approval.decide` | Decisions (the initiator can never decide) |

Errors use the standard envelope; business errors carry codes such as `journal.unbalanced`, `period.not_open`,
`period.pending_journals`, `period.earlier_not_closed`, `data_scope.denied`, `workflow.initiator_cannot_decide`,
`journal.not_initiator`, `record_immutable` (409) and `dependency_unavailable` (503).

---

## 3. gRPC contracts (`Api/src/Contracts/Nexora.Contracts.Protos/Protos`)

| Service (proto) | Host | Callers | Methods |
|---|---|---|---|
| `AccountLookup` (`accounts/v1/account_lookup.proto`) | Accounting Configuration | Engine | `GetAccounts`, `GetChart` |
| `PeriodService` (`accounts/v1/period_service.proto`) | Accounting Configuration | Engine | `GetPeriodForDate`, `GetPeriod`, `ListPeriods` |
| `PostingStatus` (`accounts/v1/posting_status.proto`) | Engine | Accounting Configuration | `GetPendingForPeriod` (close check), `GetAccountActivity` (code lock, deactivation check) |
| `ApproverCheck` (`workflow/v1/approver_check.proto`) | User Administration | Workflow | `HoldsRole`, `GetUserRoles`, `GetRoleHolders`, `ListRoles`, `GetUserNames` |

Calls forward the caller's token (no service identity exists). A dependency that does not answer within
`CallTimeoutSeconds` gives 503 `dependency_unavailable`.

---

## 4. Integration events (`Nexora.Contracts`)

| Event | Publisher | Consumers |
|---|---|---|
| `AccountGroupChangedV1`, `LedgerAccountCreatedV1`, `LedgerAccountUpdatedV1`, `LedgerAccountStatusChangedV1` | Accounting Configuration | (reporting, later phases) |
| `FinancialYearCreatedV1`, `FinancialPeriodStatusChangedV1` | Accounting Configuration | (reporting, later phases) |
| `JournalSubmittedV1`, `JournalCancelledV1` | Engine | – |
| `ApprovalRequestedV1`, `ApprovalWithdrawnV1` | Engine | Workflow |
| `ApprovalStartedV1`, `ApprovalCompletedV1`, `ApprovalRejectedV1` | Workflow | Engine (journal status) |
| `JournalPostedV1`, `JournalReversedV1` | Engine | User Administration (base-currency lock) |
| `OrganizationCreatedV1` / `UpdatedV1` / `StatusChangedV1` | User Administration | all three (organisation projection) |

Message handlers run without a user token: they use `IDataScope.IgnoreDataScope(...)`. The Engine therefore reads the
setting `accounts.journal.approval-required` at submit and sends it in `ApprovalRequestedV1`
(`ApprovalRequiredWithoutRule`), together with `UnitPath`. Wolverine discovers handler classes only when their name ends
in `Handler`.

---

## 5. Posting and integrity

- **Transaction:** `IPostingStore.BeginAsync` opens one explicit transaction: `SELECT … FOR UPDATE` on the journal, then
  on the `number_sequences` row; GL rows and balance upserts; outbox (`IUnitOfWork.SaveChangesAsync`); commit.
- **Gapless numbers** per company, journal type and year (`numbering.journal.format`, `numbering.reversal.format`); a
  failed posting rolls the number back with everything else.
- **Idempotency:** the result is stored in `posting_requests`; a repeated post or reverse returns it.
- **Segregation of duties:** the initiator cannot approve or post; the Engine re-checks at posting. Denials are audited
  (`accounts.journal.post-denied`).
- **Immutability:** the runtime login `nexora_engine_app` has insert-only grants on GL rows and posting results;
  append-only triggers refuse updates and deletes for every role, owner included (409 `record_immutable`).
- **Balances:** `account_balances` per account, period and branch, kept at posting; mapped read-only in EF
  (`ExcludeFromMigrations`, `IUnitScoped`). `GET /trial-balance/verify` recomputes them from GL rows.
- **Periods:** only Open periods accept submit and post; a period closes in date order and only without pending
  journals (`PostingStatus.GetPendingForPeriod`).

---

## 6. Configuration

| Section | Service | Keys |
|---|---|---|
| `AccountingConfig` | Accounting Configuration | `OrganizationServiceAddress`, `EngineAddress`, `CallTimeoutSeconds` |
| `Chart` | Accounting Configuration | `TemplateFiles` (default `Templates/standard-ifrs.json`; files upserted at start-up by code + version) |
| `AccountingEngine` | Engine | `OrganizationServiceAddress`, `AccountingConfigAddress`, `CallTimeoutSeconds` |
| `Journals` | Engine | `MaxLines` (500) |
| `WorkflowServices` | Workflow | `UserAdminAddress`, `CallTimeoutSeconds` |
| `Workflow` | Workflow | `TransactionTypes` (`accounts.journal` → `Journal`), `MaxLevels` (5) |
| `Settings`, `Authorization`, `Cache`, `Export`, `Messaging`, `Database` | all | as in Phase 1 |

Settings served by the Configuration service: `accounts.coa.max-depth`, `accounts.journal.approval-required`,
`accounts.reversal.default-date`, `numbering.journal.format`, `numbering.reversal.format`, `numbering.voucher.format`.
Connection strings and secrets are written by `tools/local-dev/configure-secrets.ps1` (user secrets); local pools are
capped at `NexoraDbMaxPoolSize` (8).

---

## 7. Frontend (`App/src/domains/accounts`)

Menu group **Accounts**: Chart of accounts `/accounts/chart`, Years and periods `/accounts/periods`, Journals
`/accounts/journals` (list with a wide entry drawer), My approvals `/accounts/approvals`, Approval rules
`/accounts/approval-rules`, General ledger `/accounts/ledger`, Trial balance `/accounts/trial-balance`. Each screen has
help content in `domains/help/content/` and CSV / PDF export where the API offers one.

---

## 8. Operations

- **Start / stop:** `tools/local-dev/start-all.bat` / `stop-all.bat` include the three services; setup in
  `Local_Development_Setup.md`.
- **Databases:** created by `tools/local-dev/setup-postgres.ps1` (also the role `nexora_engine_app`); migrations run at
  start-up (`Database:ApplyMigrationsOnStartup`). Engine migrations run as the owner, the service as `nexora_engine_app`.
- **Test data:** `tools/local-dev/clean-test-data.ps1` (dry run by default, `-Apply` backs up first) removes journals,
  GL rows, balances, numbering and approval data; triggers are off only inside its transaction.
- **Runtime suites:** `AccountingConfig` (AC), `Journals` (JR), `Workflow` (WF), `Posting` (PE), `Ledger` (GL) and
  `Phase2AExit` (P2A-EX-01..10, one per exit criterion) in `tests/runtime/Invoke-RuntimeTests.ps1`.
- **Known limits:** the chart is read through gRPC on every trial balance (no cache yet); the year-end close into
  retained earnings and the reporting projections come with Phase 2B / Phase 3; Docker images for these services are
  deferred.
