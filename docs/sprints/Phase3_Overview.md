This file defines the **Phase 3 – Reporting, Notifications and Documents** scope, sprint order and shared conventions for this project.
Claude must follow these requirement specifications, together with the individual sprint files listed below, when generating the application.

| Item | Value |
|---|---|
| Phase | 3 (plan §9, Sprints 13–16, ~8 weeks) |
| Status | **Decisions accepted 2026-11-26** (P3-Q1..Q21 as proposed; user: start the sprints one by one) · sprint files written per sprint: Sprint 13 (`ReportingProjections.md`, `FinancialReports.md`) written 2026-11-26, **awaiting review** |
| Plan | `docs/implementation/Phase3_Implementation_Plan.md` |
| Physical design | `docs/implementation/Phase3_Database_Design.md` (to be written after approval) |
| Sources | `docs/requirements/BaseWorkflow.md` §2.3, §4.2, §5.6, §8, §9 · `NEXORA_Implementation_Plan.md` §1 (D5), §4, §8, §9 (WP 3.1–3.10), §14 · `Phase1_Overview.md` §4, `Phase2A_Overview.md` §4, `Phase2B_Overview.md` §4 (conventions carried over) · `Phase2A_Accounting_Services.md`, `Phase2B_Accounting_Services.md` · `.claude/skills/architecture/SKILL.md` · `CLAUDE.md` |
| Decisions applied | **D1**, **D4**, **D5** (separate PostgreSQL reporting database with denormalised projections), **D7** (no Docker locally; Docker work deferred), **D8**, **D10**, **D12** (no unit tests) · P2A-Q1..Q15, P2B-Q1..Q17 unchanged · P3-Q1..Q21 proposed (§6) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Sprint files (to write after approval)

The master plan §14 list, with `ReportingProjections.md` added (the projection / rebuild / reconciliation rules are large
enough for their own file) and report security (WP 3.4) kept in §4 of this overview because it applies to every report.

| WP | Sprint file | Service(s) |
|---|---|---|
| 3.1 (projections, ledger feed, rebuild, reconciliation, freshness) | `ReportingProjections.md` | Reporting (new), Accounting Engine (feed), Accounting Configuration (backfill) |
| 3.2 (statement layouts, TB, P&L, BS, cash flow, GL, account ledger) | `FinancialReports.md` | Reporting, App |
| 3.3 (registers, ageing, party statements, transaction summaries) | `RegistersAndSubledgerReports.md` | Reporting, App |
| 3.5 (export, print, background jobs) | `ReportExport.md` | Reporting, Document, Notification, App |
| 3.6 (Notification Service) | `Notifications.md` | Notification (new), User Administration (directory gRPC), Workflow (events), App |
| 3.10 (self-service password reset) | `PasswordSelfServiceReset.md` | Identity, Notification, App |
| 3.7 (Document Service, attachments) | `DocumentManagement.md` | Document (new), Accounting Engine (`DocumentOwner`), App |
| 3.8 (management dashboard) | `ManagementDashboard.md` | Reporting, App |
| 3.4 (report security) | this file §4.3 | every report |
| 3.9 (frontend) | each sprint file's UI section + §4.8 | App |

## 2. Sprint order and checkpoints

Every checkpoint follows the context.md §2 procedure: zip snapshot `YOA-pre-P3-Cn-*` → change → full build 0 warnings /
0 errors → frontend tsc / lint / build / rule check → complete runtime suite including outage tests → checkpoint log (in
the plan §17) → user review. Numbering restarts at C1 for Phase 3.

| Sprint | Checkpoint | Content | Sprint file | Runtime suite |
|---|---|---|---|---|
| **13** – Reporting foundation | C1 | **Reporting service** from the template (7181 / 7182, `nexora_reporting`, gateway route, setup scripts, permission + setting catalogues, service client `nexora-reporting`); reference projections: organisations, chart (accounts, groups, classifications), years / periods, parties – consumers + backfill through `AccountLookup` / `PeriodService`. **Engine:** `open_items.change_version`, `LedgerEntriesPostedV1` (chunked), `OpenItemChangedV1`, gRPC `LedgerFeed` (`GetEntries`, `GetOpenItems`, `GetParties`, `GetBalances`), permission `accounts.ledger.feed`; **Accounting Configuration:** additive `ChartAccount` / `GetChart` fields | ReportingProjections §1.1–§1.2 | `ReportingProjections.Tests.ps1` RP-01.. |
| | C2 | Ledger projections: `ledger_lines`, `period_balances`, `open_items`; idempotency and out-of-order handling; projection checkpoints; **rebuild** (shadow tables, checksum, swap); **reconciliation** job + on demand; `dataAsOf` / lag; projection status API + **Reporting data status** screen | ReportingProjections §1.3–§1.6 | RP (cont.), `ReportingRebuild.Tests.ps1` RB-01.. |
| | C3 | Statement layouts (seed IFRS / Ind AS, copy per company, edit, validate, reset); **Trial Balance, P&L, Balance Sheet, General Ledger, Account Ledger** APIs with report permissions, data scopes, check rows, comparatives | FinancialReports §1.1–§1.4, §1.6 | `FinancialReports.Tests.ps1` FR-01.. |
| **14** – Reports and viewer | C4 | **Cash Flow** (indirect, non-cash lines, check line); comparatives for all statements; layout validation ("Unclassified" line) | FinancialReports §1.5 | FR (cont.) |
| | C5 | **Registers and sub-ledger:** journal register, voucher register, AR / AP ageing (basis + buckets settings), party statement, transaction summaries | RegistersAndSubledgerReports | `Registers.Tests.ps1` RG-01.. |
| | C6 | **Frontend:** Reports menu, shared report viewer (parameters, Data as of, check banner, export menu), drill-down TB → ledger → journal, client CSV / PDF (`createPdf`, `pdf-settings.json` `exports.<report>`), Statement layouts screen; Trial balance / General ledger menu items move from Accounts to Reports (P3-Q4); help | FinancialReports §1.7, RegistersAndSubledgerReports §UI | FR, RG, rule check |
| **15** – Notifications, password reset, documents | C7 | **Notification service** (7191 / 7192, `nexora_notification`): type catalogue, templates (global + organisation override, preview), email (MailKit SMTP / Development Pickup), in-app inbox, preferences, `user_contacts` projection; User Administration gRPC `UserDirectory.ListUsersWithPermission`; approval (`ApprovalStartedV1` / `CompletedV1` / `RejectedV1`) and posting-exception notifications; **UI:** header bell, Notifications page, templates, email delivery log | Notifications | `Notifications.Tests.ps1` NT-01.. |
| | C8 | **Self-service password reset:** Identity email projection, forgot / reset endpoints, hashed single-use tokens, rate limits, session revocation, audit; `/forgot-password`, `/reset-password` pages | PasswordSelfServiceReset | `PasswordReset.Tests.ps1` PR-01.. |
| | C9 | **Document service** (7201 / 7202, `nexora_document`): `IFileStore` (FileSystem, S3 adapter), validation (size, extension + signature), `IFileScanner` (Development, ClamAV adapter), `documents` + access log; Engine gRPC `DocumentOwner.CheckAccess`, `accounts.journal.attach`, attachment counts; **attachments panel** on journal and voucher drawers | DocumentManagement | `Documents.Tests.ps1` DM-01.. |
| **16** – Export, dashboard, exit | C10 | **BACKLOG (user, 2026-11-30) – not built in Phase 3.** **Background exports:** `report_jobs`, server-side CSV / Excel (ClosedXML), threshold and PDF cap settings, generated files in Document (`StoreGeneratedFile`, expiry), "report ready" notification, export / print audit; **My exports** screen | ReportExport | `ReportExport.Tests.ps1` RX-01.. |
| | C11 | **Management dashboard:** `GET /reports/dashboard` (cash / bank position, AR / AP summary with ageing buckets, P&L trend by period), permission `reports.dashboard.view`, charts (P3-Q18) on `/dashboard` | ManagementDashboard | `Dashboard.Tests.ps1` DB-01.. |
| | C12 | `Phase3Exit.Tests.ps1` (one test per exit criterion, §5), service documentation `Phase3_Reporting_Services.md`, `Local_Development_Setup.md` (new services, ports, databases, secrets, Pickup folder, documents folder), context.md, close-out | §5 | P3-EX |

**Dependencies:** C2 needs C1's feed; C3–C6 need C2; C8 and C10 need C7 (notifications); C10 needs C9 (generated files);
C11 needs C3 and C5. **C10 is in the backlog (2026-11-30):** C11 follows C9; X7 / P3-EX-07 leave the exit suite until
C10 returns. C7–C9 may start in parallel with C4–C6 if the team splits; the checkpoint order above is the
single-stream order.

**Start (P3-Q21):** code starts after the user approves this overview, the plan and the sprint files.

## 3. Services, databases and ports

| Service | HTTP / gRPC | Database / schema | New gateway upstream paths (both Ocelot profiles; Docker profile when Docker work resumes) |
|---|---|---|---|
| Reporting (new) | 7181 / 7182 | `nexora_reporting` / `reporting` | `/api/v1/reports/{everything}` |
| Notification (new) | 7191 / 7192 | `nexora_notification` / `notification` | `/api/v1/notifications/{everything}` |
| Document (new) | 7201 / 7202 | `nexora_document` / `document` + file store | `/api/v1/documents/{everything}` |
| Identity (7111) | – | `nexora_identity` (+ email column, reset tokens) | `/api/auth/password/forgot`, `/api/auth/password/reset` (anonymous, strict rate limit) |
| Accounting Engine (7161 / 7162) | – | + `open_items.change_version` | none (new gRPC services only) |
| User Administration (7121 / 7122) | – | – | none (new gRPC method only) |

### 3.1 Service interactions (new in Phase 3)

| From → To | Kind | Contract | Use |
|---|---|---|---|
| Engine → Reporting | events | `LedgerEntriesPostedV1` (chunked GL rows), `OpenItemChangedV1` | Ledger and open-item projections |
| Accounting Configuration, User Administration, Engine → Reporting | events (existing) | `LedgerAccount*V1`, `AccountGroupChangedV1`, `FinancialYear*V1`, `FinancialPeriodStatusChangedV1`, `Organization*V1`, `Party*V1` | Reference projections |
| Reporting → Engine | gRPC (service token) | `LedgerFeed.GetEntries`, `GetOpenItems`, `GetParties`, `GetBalances` | Backfill, rebuild, reconciliation |
| Reporting → Accounting Configuration | gRPC (service token, existing) | `AccountLookup`, `PeriodService` | Backfill of the chart and periods |
| Workflow → Notification | events (existing) | `ApprovalStartedV1`, `ApprovalCompletedV1`, `ApprovalRejectedV1` | Approval notifications |
| Engine → Notification | event (existing) | `AccountingPostingFailedV1` | Posting-exception notification |
| Any → Notification | command | `NotificationRequestedV1` | Report ready, password reset, projection drift |
| Notification → User Administration | gRPC (service token) | `UserDirectory.ListUsersWithPermission` | Recipients by permission / role and unit |
| User Administration → Notification, Identity | events (existing) | `UserCreatedV1`, `UserUpdatedV1`, `UserDeactivatedV1`, `UserReactivatedV1` | Contact / email projections |
| Document → Engine | gRPC (user token) | `DocumentOwner.CheckAccess` | Attachment permission and scope |
| Reporting → Document | gRPC (service token) | `StoreGeneratedFile`, `GetDownloadLink` | Background export files |
| Document → Engine | events | `DocumentAttachedV1`, `DocumentRemovedV1` | Attachment counts on journals / vouchers |

The Phase 2A rules stay: gRPC with deadlines and retries, an unavailable dependency answers **503
`dependency_unavailable`** and changes nothing; messages are retried and never lost. Consumers without a user use the
service identity (P2B-Q17), the `ConsumerScope` holder and the ambient `SystemActor` (no `IServiceProvider` in
Wolverine-built constructors – Phase 2B lesson).

## 4. Shared conventions (apply to every Phase 3 sprint file)

`Phase1_Overview.md` §4, `Phase2A_Overview.md` §4 and `Phase2B_Overview.md` §4 apply unchanged (UUID v7, audit columns,
`xmin` row versions, `active` flag, response envelope, list conventions and exports, FluentValidation, `[HasPermission]`,
outbox + inbox, codes stored as typed, `numeric(19,4)`, accounting dates as `date`, company = financial entity,
data-scope filters, `UniqueViolations`, sensitive-data masking). Additions:

### 4.1 Reporting store rules (D5, architecture skill)
- Reporting **never** reads another service's database and **never** writes accounting data back.
- Projections change only through consumers, backfill and rebuild; report endpoints are read-only queries.
- Every consumer is idempotent (inbox + `processed_events`, natural keys such as the GL entry id) and tolerant of
  out-of-order delivery (versions on open items, upserts on reference data).
- Every report answer includes `dataAsOf` and `lagSeconds`; statements return **check rows** (TB balanced, BS balanced,
  cash-flow difference) instead of adjusting figures.
- Statement rows come from **statement layouts** and account classifications – never from hardcoded account codes or
  positions (BaseWorkflow §10.4–10.5).

### 4.2 Report conventions
- `GET /api/v1/reports/{report}` with typed query parameters: `companyId` (active organisation by default), `unitIds`,
  `periodFrom` / `periodTo` or `asOf`, `level` (group / account), `includeZero`, `comparative` (`none`, `previousPeriod`,
  `previousYear`), paging for line reports.
- Interactive answers are capped (`Reporting:InteractiveMaxRows`); above `reports.export.background-threshold-rows` the
  viewer offers a background export (`ReportExport.md`).
- Amounts are base currency, `numeric(19,4)`, rounded only for display; debit / credit columns plus a signed balance
  according to the account's normal balance.
- Drill-down links carry the same filters: statement line → accounts → account ledger → journal (Engine journal view).

### 4.3 Report security (WP 3.4)
- One permission family per report group (P3-Q9): view to run, export for CSV / Excel, print for PDF.
- Data scopes: the Phase 1 filters apply to `ledger_lines`, `period_balances`, `open_items`; the scope is captured when a
  background job is requested and stored with the job (the job never widens it).
- Every report endpoint is listed in the permission matrix test (X6); 403 answers are audited like every other service.
- Viewing is not audited; export, print, background jobs, layout changes, rebuild and reconciliation runs are audited
  (`Report` category).

### 4.4 Events (additions to plan §8)

| Event | Publisher | Consumers |
|---|---|---|
| `LedgerEntriesPostedV1` (journal header + GL rows, `ChunkIndex` / `ChunkCount`, `LedgerPosition`) | Engine | Reporting |
| `OpenItemChangedV1` (open item state + `Version`) | Engine | Reporting |
| `NotificationRequestedV1` (command) | Identity, Reporting, any service | Notification |
| `NotificationDeliveredV1`, `NotificationFailedV1` | Notification | none in Phase 3 (audit only) |
| `DocumentAttachedV1`, `DocumentRemovedV1`, `DocumentScanCompletedV1` | Document | Engine (counts); none |
| `ReportJobCompletedV1` | Reporting | none in Phase 3 |

Every state change also publishes `AuditRecordedV1` in the same transaction (categories in each sprint file).

### 4.5 Permissions

| Service | New keys |
|---|---|
| Reporting | `reports.statements.view`, `.export`, `.print` · `reports.ledger.view`, `.export`, `.print` · `reports.registers.view`, `.export`, `.print` · `reports.receivables.view`, `.export`, `.print` · `reports.payables.view`, `.export`, `.print` · `reports.dashboard.view` · `reports.layout.view`, `.configure` · `reports.job.manage` · `reports.projection.view`, `.rebuild` |
| Notification | `notification.template.view`, `.configure` · `notification.delivery.view`, `.retry` |
| Document | `documents.admin.view` · `documents.generated.store` (service token only) |
| Accounting Engine | `accounts.journal.attach` · `accounts.ledger.feed` (service token only) |
| User Administration | `admin.directory.resolve` (service token only) |

Existing `accounts.trial-balance.*` / `accounts.ledger.*` keys stay on the Engine endpoints (verification). System
Administrator receives every key automatically.

### 4.6 Settings (registered in the Configuration catalogue)

| Key | Type | Default | Scope | Sprint file |
|---|---|---|---|---|
| `reports.statement.standard` | Enum (`IFRS`, `IND_AS`) | `IFRS` | Organisation | FinancialReports |
| `reports.ageing.basis` | Enum (`DueDate`, `DocumentDate`) | `DueDate` | Organisation | RegistersAndSubledgerReports |
| `reports.ageing.buckets` | String (ascending day limits) | `30,60,90,120` | Organisation | RegistersAndSubledgerReports |
| `reports.export.background-threshold-rows` | Integer | 5000 | Global | ReportExport |
| `reports.pdf.max-rows` | Integer | 5000 | Global | ReportExport |
| `reports.export.retention-days` | Integer | 7 | Global | ReportExport |
| `reports.freshness.warn-seconds` | Integer | 120 | Global | ReportingProjections |
| `notification.poll-seconds` | Integer | 60 | Global | Notifications |
| `notification.email.enabled` | Boolean | true | Organisation | Notifications |
| `document.max-size-mb` | Integer | 10 | Organisation | DocumentManagement |
| `document.allowed-types` | String | `pdf,png,jpg,jpeg,xlsx,csv,docx` | Organisation | DocumentManagement |
| `identity.password-reset.token-minutes` | Integer | 30 | Global | PasswordSelfServiceReset |

Technical limits (`appsettings.json`): `Reporting:FeedChunkSize` (500), `Reporting:InteractiveMaxRows` (5000),
`Reporting:ReconciliationCron`, `Notification:Email:Mode` (`Smtp` / `Pickup`), `Notification:Email:PickupDirectory`,
`Documents:Storage:Provider` (`FileSystem` / `S3`), `Documents:Storage:Root`, `Documents:Scanner` (`Development` /
`ClamAV`), `Documents:MaxPerEntity` (20). Secrets (SMTP password, service-client secrets, S3 keys) only in user secrets /
`configure-secrets.ps1`.

### 4.7 Sensitive data
Phase 2B §4.7 masking applies to every report and export (party tax ids, bank account numbers). Email addresses are
masked in delivery logs; reset tokens, storage keys and SMTP credentials are never logged or returned. Emails carry
links, not financial detail beyond the template summary.

### 4.8 Frontend
New top-level **Reports** menu and changed screens (menu seed in User Administration, both `routes.json` copies, route
config, help per screen – enforced by `Check-FrontendRules.ps1`):

| Route | Screen | Sprint file |
|---|---|---|
| `/reports/trial-balance` (moved from `/accounts/trial-balance`) | Trial balance | FinancialReports |
| `/reports/profit-and-loss`, `/reports/balance-sheet`, `/reports/cash-flow` | Financial statements | FinancialReports |
| `/reports/general-ledger` (moved from `/accounts/ledger`), `/reports/account-ledger` | Ledgers | FinancialReports |
| `/reports/journal-register`, `/reports/voucher-register`, `/reports/transaction-summary` | Registers | RegistersAndSubledgerReports |
| `/reports/ageing`, `/reports/party-statement` | Receivables / payables | RegistersAndSubledgerReports |
| `/reports/layouts` | Statement layouts | FinancialReports |
| `/reports/projections` | Reporting data status | ReportingProjections |
| `/reports/my-exports` | My exports | ReportExport |
| `/dashboard` (changed) | Management dashboard | ManagementDashboard |
| `/notifications` + header bell | Notifications and preferences | Notifications |
| `/administration/notification-templates`, `/administration/email-log` | Templates, email delivery log | Notifications |
| `/forgot-password`, `/reset-password` (public) | Password reset | PasswordSelfServiceReset |
| Journal and voucher drawers (changed) | Attachments panel | DocumentManagement |

The old `/accounts/trial-balance` and `/accounts/ledger` routes redirect to the new ones. Shared report viewer, DataTable
conventions, `userLabel` names, PDF through `createPdf` (`pdf-settings.json`, `exports.<report>`), charts through the
library chosen in P3-Q18 with theme-token colours (light and dark).

### 4.9 Testing (CLAUDE.md, D12)
No unit tests. Each checkpoint adds its runtime suite (§2) with the sprint file's acceptance criteria, including outage
tests (Engine down → reports still answer with lag; Notification down → requests queued; Document down → 503 on the
attachments panel only). Suites create their own `RT-…` companies, never change real company data and leave no extra
System Administrator holders. Email tests read the Pickup directory. The exit criteria (§5) become `Phase3Exit.Tests.ps1`.

## 5. Phase 3 exit criteria → sprint file

| # | Exit criterion | Covered in | Test |
|---|---|---|---|
| X1 | Report totals reconcile with Engine balances for every account, branch and period | ReportingProjections §1.5 | P3-EX-01 |
| X2 | Reports and exports respect branch scope | §4.3, every report | P3-EX-02 |
| X3 | A rebuilt projection matches the live one; duplicate / out-of-order events change nothing | ReportingProjections §1.3–§1.4 | P3-EX-03 |
| X4 | Balance Sheet balances; P&L net = TB income − expense; cash-flow net change = Cash-category movement | FinancialReports | P3-EX-04 |
| X5 | Ageing and party statements reconcile with open items and control accounts | RegistersAndSubledgerReports | P3-EX-05 |
| X6 | Every report endpoint enforces its permission; export / print / jobs audited | §4.3 | P3-EX-06 |
| X7 | Large export runs in the background, requester-only download, "report ready" notification, expiry | ReportExport | P3-EX-07 |
| X8 | Approval request notifies eligible approvers (not the submitter); failed email retried then visible | Notifications | P3-EX-08 |
| X9 | Password reset: no enumeration, single use, expiry, policy, sessions revoked, audited | PasswordSelfServiceReset | P3-EX-09 |
| X10 | Attachments: type / size refused, download only when Clean, owner-based access, posted attachments not removable | DocumentManagement | P3-EX-10 |
| X11 | Dashboard figures equal the reports they summarise | ManagementDashboard | P3-EX-11 |

## 6. Decisions (**proposed defaults accepted 2026-11-26**)

Full wording and alternatives: plan §13.

| # | Question | Proposed default | Sprint file |
|---|---|---|---|
| P3-Q1 | Ledger lines to Reporting | `LedgerEntriesPostedV1` with GL rows (chunked) + `OpenItemChangedV1` + Engine `LedgerFeed` gRPC | ReportingProjections |
| P3-Q2 | Consistency / freshness | Eventual; `dataAsOf` + lag warning; reconciliation job | ReportingProjections |
| P3-Q3 | Rebuild | Per company, shadow tables, checksum, atomic swap | ReportingProjections |
| P3-Q4 | Engine TB / GL screens | Engine endpoints kept; menu items move to Reports (Reporting) | FinancialReports |
| P3-Q5 | Layout ownership | Reporting; seeded IFRS / Ind AS; copy per company; by classification | FinancialReports |
| P3-Q6 | Cash flow | Indirect; non-cash layout lines; flagged check line | FinancialReports |
| P3-Q7 | Comparatives | Previous period, previous year; optional branch columns | FinancialReports |
| P3-Q8 | Ageing | Due-date basis; buckets `30,60,90,120` (settings) | RegistersAndSubledgerReports |
| P3-Q9 | Report permissions | Per family × view / export / print; export / print audited | §4.3 |
| P3-Q10 | Export formats | Client CSV + PDF (PDFMake); background CSV + Excel (ClosedXML) above 5 000 rows | ReportExport |
| P3-Q11 | In-app delivery | Polling, 60 s | Notifications |
| P3-Q12 | Email transport | MailKit SMTP; Pickup directory in Development | Notifications |
| P3-Q13 | Templates / preferences | Seeded, global + organisation override; email opt-out except mandatory | Notifications |
| P3-Q14 | Approval recipients | By permission / role and unit via User Administration gRPC; submitter excluded | Notifications |
| P3-Q15 | Storage / scanning | FileSystem locally, S3 adapter; ClamAV adapter, Development scanner | DocumentManagement |
| P3-Q16 | Attachment rules | Owner check via gRPC; attach any time (`accounts.journal.attach` after posting); remove only while Draft | DocumentManagement |
| P3-Q17 | Password reset | Username or email, always 202, 30-min single-use hashed token, sessions revoked | PasswordSelfServiceReset |
| P3-Q18 | Dashboard charts | `recharts` (MIT) | ManagementDashboard |
| P3-Q19 | Ports / databases | 7181–7182 / 7191–7192 / 7201–7202; `nexora_reporting`, `nexora_notification`, `nexora_document` | §3 |
| P3-Q20 | Browser checklist | None; runtime suites only | §4.9 |
| P3-Q21 | Start | Approve plan + overview → sprint files + database design → code on go-ahead | §2 |

## 7. Change log and deviations

| Date | Change | Reason |
|---|---|---|
| 2026-11-26 | Draft written with the implementation plan; `ReportingProjections.md` added to the master plan §14 list; report security kept in §4.3 | First Phase 3 planning round |
| 2026-11-26 | P3-Q1..Q21 accepted (user: "start phase 3 sprint one by one"); sprint files are written per sprint, Sprint 13 first | User instruction |
| 2026-11-26 | Details beyond the plan outline (Sprint 13 files, for review): **no `ledger_position` on `gl_entries`** – the feed pages by GL id (UUID v7) and Reporting de-duplicates by GL id, so the append-only table is untouched; **`open_items.change_version`** (guard function extended) orders `OpenItemChangedV1`; `LedgerFeed` is paged unary calls (`GetEntries`, `GetOpenItems`, `GetParties`, `GetBalances`) instead of streams; **journal classes** Regular / Opening / Closing in `period_balances` (P&L and cash flow exclude Closing, cash flow also Opening – otherwise a closed year's P&L would show zero and the cash flow would count profit twice); chart updates re-read the account through `AccountLookup` (`LedgerAccountUpdatedV1` carries only changed field names); additive `ChartAccount.cash_flow_category` / `is_contra` and `GetChartReply.classifications`; organisations follow the Engine pattern (events + on-demand in user requests – no User Administration change); new setting **`reports.statement.standard`** (IFRS / IND_AS) chooses the standard layout; company layouts are copy-on-write | Found while designing against the code |

| 2026-11-26 | C1 implementation: open-item events published centrally by the Engine's unit of work and posting flush (`OpenItemChangeFeed`) instead of at each call site; Reporting message handlers never call gRPC – missing facts become **sync requests** on the company row, served by a hosted **sync worker** under `FOR UPDATE SKIP LOCKED` (new columns `chart/calendar/party_sync_requested_at`, `next_attempt_at`); `organizations` without `company_id`; Engine settings section `LedgerFeed` (`ChunkSize`, `MaxPageSize`); **no Dockerfile** for Reporting (Docker deferred, same as the Phase 2A / 2B services); the 503 code for "not ready" left open (C3); status endpoint for the active company only (System Administrator override later) | Implementation of C1 |

| 2026-11-26 | C2 approved with D1–D6 and Q1–Q5 (user): D1 freshness from `LedgerFeed.GetHead` (worker only, 30 s; EXPLAIN done – index path exists, no Engine index added); D2 no `period_end_date`; D3 one shadow-and-swap run for initial load and rebuild; D4 open items reconciled per item; D5 interval scheduling (30 min); D6 rebuild / reconcile need full-company scope (403 `data_scope.denied`); Q1 `dependency_unavailable` 503 with "Reporting data is still being prepared. Please try again shortly." (first C2 delivery answered run requests on a company still loading with 409 `reporting.load_in_progress`; corrected to 503 in the C2 remediation); Q2 no automatic rebuild; Q3 active company only; Q4 `Reporting:Testing:RebuildPauseSeconds` Development only; Q5 90-day history | User approval of the C2 task plan |
| 2026-11-26 | C2 implementation details beyond the plan: **D7** the company row has no optimistic row version (counters by atomic SQL); audit category **`Platform`** for the projection audits (the Audit service accepts only its existing categories – a `Report` category would change it; revisit for C6 export / print audits); the rebuild pause applies to **manual** runs only; status shows the ledger line counter only (no `count(*)` of balances / open items); a 202 helper local to the Reporting controller (no building-block change); first scheduled reconciliation one interval after the load; the Engine ledger-feed client accepts answers up to 64 MB; **swap merge rule corrected** during testing (RB-03): open items are read from the Engine under the exclusive lock and only live GL rows posted since the run started are merged – the planned "union of live rows / higher version wins" kept damaged live rows, so a rebuild could not repair them | Implementation of C2 |
| 2026-11-26 | **C2 remediation** (user: "C2 Remediation – Approved Technical Decisions", after the C2 clarification review): (1) the 5-minute `posted_at` merge rule is **removed** – the swap verifies every live GL row missing from the shadow with the new additive Engine RPC **`LedgerFeed.GetEntriesByIds`** (≤ 5 000 ids, service clients / `accounts.ledger.feed`, refuses more instead of truncating; no Engine schema change) and keeps only the Engine's canonical rows; (2) Q1 aligned – run requests before the initial load answer **503 `dependency_unavailable`** with the Q1 message (409 kept for `rebuild_running` / `reconciliation_running`); (3) `GetHead` benchmarked only – no index, no contract change (separate approval); (4) audit category **`Report`** added (Audit domain, `AuditCategories`, frontend filter) and used by the four projection audits – **deploy Audit before Reporting**; tests RB-10..RB-14, AU-14; the Development rebuild pause in the runtime runner is 20 s (was 8 s) so RB-10..RB-13 fit their set-up into it | User decision on the C2 review |
| 2026-11-26 | **C2 follow-up X13** (user approval after the root-cause analysis; C2 code changed only in this scope): (A) sync requests keep the **latest** request time – the former oldest-time rule (`??=`) let a request raised during a running re-read be cleared although the re-read had read the source before the change (silent loss); (B) a reference event rejected as outdated requests the matching re-read (chart, calendar, parties; organisation events unchanged); Development-only seam `Reporting:Testing:SyncPauseSeconds` (refused outside Development); root cause of the 126 dead-lettered chart events (2026-11-26 09:00–10:00, C1 runs): `xmin` row version on the company row (removed by C2 D7) + parallel chart consumers → optimistic-concurrency conflicts beyond the retries; all 126 replayed through the dead-letter endpoint and processed; the 35 affected companies equal the owning services; new suite RS-00..RS-08. No schema, migration, contract or checksum change | User decision X13 |
| 2026-11-26 | **X13 Plan 1 – reference-data reconciliation** (user approval of the remaining-risk plans): reconciliation also compares chart, calendar and parties with the owning services; difference kind `Reference` (Reporting migration, check constraint only); persistent reference drift requests the matching re-read automatically (a re-read, not a rebuild – Q2 unchanged); status-screen label; suite RR-00..RR-07; 402/402 | User approval (X13 plans) |
| 2026-11-26 | **X13 Plan 2 – lock order**: reference events lock the company row before reference rows (the sync worker's order), so an event and a re-read cannot deadlock; events of one company are serialised; tests RS-09, RS-10; 404/404 | User approval (X13 plans) |
| 2026-11-26 | **C3 G1 scope (S0–S5)**: report foundation, Trial Balance / General Ledger / Account Ledger APIs, statement-layout tables and APIs (no standard layouts until G2); report errors derive from `DomainException` so the platform retry policy never retries them; calendar check by year spans; Development runner caps interactive rows at 60; RP-01 expected catalogue updated (E1); RS-15 service token refused by PermissionService and REST (E5); 426/426. Closed-C2 finding reported, not changed: scheduled reconciliations run inline before manual runs are claimed | User approval (G1) |
| 2026-11-26 | **C3 G2 scope (S6–S9)**: the IFRS and Ind AS BS / PL layout trees seeded as approved (G2) by a start-up loader (`Reporting:LayoutFiles`); Profit and Loss and Balance Sheet APIs; P&L / BS answers carry a top-level `unclassified` list (the shared `meta` record stays unchanged) and the BS has no branch columns (§1.4 lists none); performance check recorded in the C3 plan §10; 430/430 | User approval (G2) |
| 2026-11-27 | **C3 follow-up** (user approval of the three G1 findings): closed-C2 run worker limited to `Reporting:ScheduledReconciliationsPerPass` scheduled reconciliations per pass (manual runs no longer wait behind a backlog); building block `BusinessFailures` includes `DataScopeDeniedException` (403 never retried, not logged as an error – all services); RS-15 proves `ApproverCheck` refuses the Reporting service token; 431/431 | User approval (C3 follow-up) |
| 2026-11-27 | **C3 closed** (G3 approved): unclassified accounts as a top-level list of the statement answers; Balance Sheet without branch columns (branch filter only); S9 hardening deferred | User approval (G3) |
| 2026-11-27 | **C4** (G1-C4: Y1–Y13 as recommended; G2-C4: CF trees as drafted): cash flow (indirect) with the `contra` selector for depreciation (Reporting only – no Accounting Configuration template change), opening cash including Opening-class cash, `None` note; comparatives on P&L / BS / CF; carried C3 outage cases FR-40 / FR-41. Test-only fixes of pre-existing races found by the complete runs: RS-08, ID-16, US-06 | User approval (C4) |
| 2026-11-27 | **C4 closed** (G3-C4 approved) | User approval (G3-C4) |
| 2026-11-27 | **C5** (G1-C5: Z1–Z14, E-C5-1..4): registers and sub-ledger reports; Engine publishes `AllocationChangedV1` and serves `GetAllocations`; ledger event / feed carry narration and voucher header (bank accounts as ledger accounts); header details stored on the ledger rows (deviation from `journal_headers`); receivable / payable reports routed per ledger (deviation from `?ledger=`); Upgrade run kind; closed C2 / C3 settings readers fall back to defaults when settings are unavailable (approved) | User approval (C5) |
| 2026-11-27 | **C5 closed** (G3-C5 approved; deviations of RegistersAndSubledgerReports.md §3 accepted) | User approval (G3-C5) |
| 2026-11-27 | **C6a** (G1-C6: W1–W12, E-C6-1..3): report viewer, TB / P&L / BS / CF / GL / AL screens, statement-layouts editor, export-log with 10 export / print keys and `reports.pdf.max-rows`, Reports menu (TB / GL moved, codes kept; one-time audited role grants at User Administration start-up), Engine TB / GL pages removed with redirects; addition A-C6-1 (`/reports/form`, `/reports/form/parties`); deviations D-C6-1..5 (Phase3_C6_Task_Plan.md §10.2) | G3-C6a approved 2026-11-28 |
| 2026-11-28 | **C6b**: Journal register, Voucher register, Transaction summary, Receivable / Payable ageing, Customer / Supplier statement screens with export / print; party statement as one screen per ledger (D-C6-7); report form additions `controlKind`, `partyCategories`, party search by ledger (A-C6-2); seven menu items and routes; RG-20; complete suite 449 / 457 with the 8 RR failures (503 at set-up after the RS-14 restart) passing 8 / 8 on rerun (Phase3_C6_Task_Plan.md §11); multi-select width fix during review (D-C6-11) | G3-C6b approved 2026-11-28 – C6 closed |
| 2026-11-28 | **C7 plan**: sprint file `Notifications.md` (draft) and `Phase3_C7_Task_Plan.md` – Notification service, `UserDirectory` gRPC, Workflow `ApprovalLevelOpenedV1` (E-C7-1), decisions N1–N14 | G1-C7 approved 2026-11-28 (all recommendations, E-C7-1..4) |
| 2026-11-28 | **C7**: Notification service (7191 / 7192, `nexora_notification`), approval / posting-exception notifications, `NotificationRequestedV1`, email SMTP / Pickup with retries, inbox, preferences, templates, email log; User Administration `UserDirectory`; Workflow `ApprovalLevelOpenedV1`; header bell and two administration screens; NT-00..NT-17; complete suite 472 / 475 (AZ-02, NT-15 test fixes, RB-15 load timing – each passing on rerun); deviations D-C7-1..8 (`Phase3_C7_Task_Plan.md` §10) | G3-C7 approved 2026-11-28 – C7 closed |
| 2026-11-28 | **C8 plan**: sprint file `PasswordSelfServiceReset.md` (draft) and `Phase3_C8_Task_Plan.md` – forgot / reset endpoints, hashed single-use tokens, email projection and backfill, decisions R1–R12, cross-service E-C8-1..4 | G1-C8 approved 2026-11-28 (all recommendations, E-C8-1..4) |
| 2026-11-28 | **C8**: self-service password reset – Identity email projection and backfill, hashed single-use tokens, `/api/auth/password/forgot` (uniform 202) and `/reset` (sessions revoked, lockout cleared, confirmation email), gateway limits, Notification `identity.password-changed` and redaction of security emails, `/forgot-password` and `/reset-password` pages; PR-00..PR-11; complete suite 487 / 487; deviations D-C8-1..4 (`Phase3_C8_Task_Plan.md` §10) | G3-C8 approved 2026-11-28 – C8 closed |
| 2026-11-28 | **C9 plan**: sprint file `DocumentManagement.md` (draft) and `Phase3_C9_Task_Plan.md` – Document service, Engine `DocumentOwner` and attachment counts, attachments panel, decisions M1–M14, cross-service E-C9-1..5 | G1-C9 approved 2026-11-28 (all recommendations, E-C9-1..5) |
| 2026-11-30 | **C9**: Document service (7201 / 7202, `nexora_document`; FileSystem store, Development / ClamAV scanner, scan and orphan workers; upload / list / download / remove), Engine `DocumentOwner` gRPC, `accounts.journal.attach` and attachment counts, Notification `document.infected`, attachments panel and Files column; DM-00..DM-12; complete suite 498 / 500 (JR-01 table list updated for `journal_attachment_counts`, R5 rate-limit window timing – both passing on rerun); a first attempt was reverted on the user's request (2026-11-29); as-built record and deviations in `DocumentManagement.md` §5 (the C9 plan is unchanged) | G3-C9 approved 2026-11-30 – C9 closed |
| 2026-11-30 | **C10 (background exports, `ReportExport.md`) moved to the backlog** – not built in Phase 3: no `report_jobs`, ClosedXML, background-threshold / retention settings, `reports.job.manage`, Document `StoreGeneratedFile` / `GetDownloadLink`, `ReportJobCompletedV1` or `/reports/my-exports`; the registered `report.ready` notification type stays unused; exit criterion X7 (P3-EX-07) is out of the exit suite until C10 returns | User instruction |
| 2026-11-30 | **C11 plan**: sprint file `ManagementDashboard.md` (draft) and `Phase3_C11_Task_Plan.md` – dashboard endpoint, `reports.dashboard.view`, date-range filter, dashboard on the Overview page, decisions K1–K16, cross-service E-C11-1..4 | G1-C11 approved 2026-11-30 (all recommendations, E-C11-1..4) |
| 2026-11-30 | **C11**: Reporting `GET /api/v1/reports/dashboard` (cash / bank, AR / AP ageing, P&L and cash-flow trends by day / week / period, recent postings; widgets hidden by permission), `reports.dashboard.view`, `Reporting:Dashboard` options, `MovementByPointAsync`; App dashboard on the Overview page (lazy; built on `recharts` 3.10.1, replaced at the G3 review), date filter kept in the URL, Needs attention; DB-00..DB-13 14 / 14; complete suite 513 / 514 (RB-13 timing, ReportingRebuild 16 / 16 on rerun); deviations D-C11-1..10 (D-C11-10: redesign on ApexCharts 4.7.0, the last MIT release); findings F-C11-1 (Posting exceptions `pageSize` 200 → 100) and F-C11-2 (RB-13 one retry after the Engine restart) fixed with the user's approval; ReportingRebuild 16 / 16 (`Phase3_C11_Task_Plan.md` §10) | G3-C11 approved 2026-11-30 – C11 closed |
| 2026-11-30 | **C11 closed** (G3-C11 approved; deviations D-C11-1..10 accepted, including the ApexCharts redesign, the Overview page showing only the dashboard to its users and the full-width layout) | User approval (G3-C11) |
| 2026-11-26 | **X13 Plan 3 – organisation re-sync** (security change): Identity client permission `admin.organization.view` for `nexora-reporting`; User Administration `OrganizationService` accepts service tokens for `GetOrganization` / `GetDescendants` only; Reporting organisation re-read (service token; also in the initial load), outdated events and path-less new units request it, reconciliation compares the subtree; migration `OrganizationSync`; tests RS-11..RS-14; 408/408. Deployment order Identity → User Administration → Reporting | User approval (X13 plans) |

### Existing code affected (changed during Phase 3, after approval and with an execution task plan)
- **Accounting Engine:** `open_items.change_version` migration, `LedgerEntriesPostedV1` / `OpenItemChangedV1` in the posting, allocation and reversal transactions, gRPC `LedgerFeed` (C2 remediation: `GetEntriesByIds`) and `DocumentOwner`, `accounts.journal.attach`, attachment counts.
- **Audit:** category `Report` in the allowed list (C2 remediation; deployed before Reporting).
- **Identity:** email column fed by user events, reset tokens, forgot / reset endpoints, service clients `nexora-reporting` (X13 Plan 3: + `admin.organization.view`), `nexora-notification`, `nexora-document`.
- **User Administration:** gRPC `UserDirectory.ListUsersWithPermission`, menu seed (Reports menu, moved items, new screens); X13 Plan 3: service-token authentication, `OrganizationService.GetOrganization` / `GetDescendants` open to service clients with `admin.organization.view` (security change).
- **Accounting Engine (C5):** `AllocationChangedV1` with the open-item change capture; `LedgerFeed.GetAllocations`; ledger event and feed header fields (bank / cash as ledger accounts).
- **Configuration:** new settings (§4.6).
- **Gateway:** routes for the three services and the anonymous password endpoints (stricter rate limit).
- **Contracts:** events (§4.4), protos (`LedgerFeed`, `DocumentOwner`, `UserDirectory`, `DocumentStore`).
- **BuildingBlocks:** shared report-query helpers only if two services need them (no speculative abstractions); `AuditCategories.Report` (C2 remediation). `BusinessFailures` includes `DataScopeDeniedException` (C3 follow-up, 2026-11-27).
- **App:** audit filter category `Report` (C2 remediation); Reports menu, report viewer, moved TB / GL routes with redirects, dashboard, notification bell, attachments panel, password pages, help.
- **tools/local-dev and tests/runtime:** databases, secrets, start / stop scripts, port list, new suites.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Do not start a checkpoint until its sprint file is approved (P3-Q21); Identity changes (C8) and service clients need an execution task plan (security change)
- Apply the shared conventions in §4, `Phase2B_Overview.md` §4, `Phase2A_Overview.md` §4 and `Phase1_Overview.md` §4 in every Phase 3 sprint file; record any deviation in §7
- Never query another service's database from Reporting; never hardcode accounts, statement positions, ageing buckets, recipients, file limits or templates in business logic (BaseWorkflow §10.4–10.5)
- No unit tests (CLAUDE.md §8); runtime suites only. Docker / Compose / CI work stays deferred
