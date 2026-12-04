# Phase 3 – Reporting, Notifications, Documents: Implementation Plan

| Item | Value |
|---|---|
| Phase | 3 – Reporting projections, financial statements, registers and sub-ledger reports, report security, export and print, Notification Service, Document Service, management dashboard, self-service password reset (`NEXORA_Implementation_Plan.md` §9, Sprints 13–16, ~8 weeks) |
| Status | **Decisions accepted 2026-11-26** (all proposed defaults P3-Q1..Q21; user: start the Phase 3 sprints one by one) · sprint plan `docs/sprints/Phase3_Overview.md` · Sprint 13 sprint files (`ReportingProjections.md`, `FinancialReports.md`) and `Phase3_Database_Design.md` (Sprint 13 part) written 2026-11-26, **awaiting review**; C1 execution task plan presented |
| Sources | `docs/requirements/BaseWorkflow.md` §2.3, §4.2, §4.5, §5.6, §8, §9 (Phase 3), §10.3–10.6 · `NEXORA_Implementation_Plan.md` §1 (D5), §4, §8, §9 (WP 3.1–3.10), §12, §14 · `.claude/skills/architecture/SKILL.md` (separate read-optimised reporting store, PDFMake) · `Phase2A_Accounting_Services.md`, `Phase2B_Accounting_Services.md` (what exists) · `docs/sprints/ChartOfAccounts.md` §1.2 (statement classifications, cash-flow categories) · `CLAUDE.md` |
| Decisions applied (final) | **D1** forms login + JWT (password reset stays inside Identity) · **D4** gRPC only between services · **D5** Reporting = **separate PostgreSQL database with denormalised projections** · **D7** local development without Docker (Docker deferred) · **D8** Ant Design + Tailwind · **D10** `numeric(19,4)` · **D12** no automated unit tests; runtime suites only · Phase 1 / 2A / 2B conventions unchanged · P2B-Q17 service identity reused |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Goal and scope

Give the business the reports it runs the company on – trial balance, profit and loss, balance sheet, cash flow, ledgers,
registers, receivable / payable ageing and party statements – from a **separate read-optimised store** that never
queries another service's database, respects every permission and data scope, reconciles with the Accounting Engine,
and can be rebuilt from scratch. Add the two infrastructure services the platform still lacks – **Notification** (email
and in-app) and **Document** (attachments) – and use them for approval notifications, report-ready notices,
journal / voucher attachments and self-service password reset. Finish with a management dashboard.

### 1.1 In scope (work packages from the master plan)

| WP | Work package | Service |
|---|---|---|
| 3.1 | Reporting projections: ledger lines, balances by company / branch / account / period, party balances, open items, reference data; rebuild (replay); reconciliation with the Engine | **Reporting (new)** + Engine (ledger feed) |
| 3.2 | Financial statements: Trial Balance, Profit and Loss, Balance Sheet (configurable statement layouts, never hardcoded positions), Cash Flow (indirect, by cash-flow category), General Ledger, Account Ledger | Reporting |
| 3.3 | Registers and sub-ledger reports: journal register, voucher register, AR / AP ageing, party statements, transaction summaries | Reporting |
| 3.4 | Report security: permission per report family, data scopes (company / branch) on every report and export | Reporting (+ BuildingBlocks filters) |
| 3.5 | Export and print: CSV / Excel / PDF, `*.export` / `*.print` permissions, background generation of large reports with a notification when ready | Reporting + Document + Notification + App |
| 3.6 | Notification Service: email (SMTP from configuration), in-app inbox, templates, preferences; approval notifications | **Notification (new)** |
| 3.7 | Document Service: attachments for journals and vouchers, storage provider, virus-scan hook, size and type validation | **Document (new)** + Engine (owner access check) |
| 3.8 | Management dashboard: cash / bank position, receivables / payables summary, period P&L trend | Reporting + App |
| 3.9 | Frontend: Reports menu, report viewer with filters, drill-down (TB → ledger → journal), export, dashboard, notification bell, attachments panel | App |
| 3.10 | Self-service password reset by email: forgot-password on the login page, single-use short-lived token, reset honours the policy and revokes sessions, audited | Identity + Notification + App |

### 1.2 Not in scope (later phases)

| Item | Phase |
|---|---|
| Operational reports (inventory, sales, purchase, payroll, manufacturing) and their projections | 4–5 |
| Consolidated (multi-company) statements, intercompany eliminations, multi-currency revaluation | 5 |
| Columnar reporting store (ClickHouse, D5 option b) | revisit on volume |
| Report designer for end users (free-form layouts), scheduled / e-mailed recurring reports | later |
| SMS / push / WhatsApp channels, real-time push (WebSocket / SignalR) | later |
| Document versioning, OCR, e-signature, retention policies beyond expiry of generated files | later |
| Bank statement file import | later |
| Docker / Compose / CI entries and images for the three new services, MinIO and ClamAV containers (deferred with the rest of the Docker work) | – |

---

## 2. Entry conditions (Phase 2B status)

Phase 2B passes all ten exit criteria as automated runtime tests (complete suite with outage tests **337/337**,
2026-11-25); the next_step.md round NS5-C1 closed at **353/353** (2026-11-26). All accounting data was removed at the
user's request on 2026-11-25 – Phase 3 suites create their own `RT-…` companies, so this does not block testing.
Still open and **not** a precondition: the Phase 1 browser run (`docs/phase1_chk.md`), Docker work (deferred), the
user's final reviews of Phase 2A / 2B. **Proposal (P3-Q21):** approve this plan and the sprint plan, then write the sprint
specification files and the database design, then start code on the user's go-ahead (as in 2A / 2B).

---

## 3. Services, databases, ports

Three **new** services, each cloned from the Sample template (Clean Architecture, outbox / inbox, retry + DLQ,
migrations and seed at start-up, health, OpenAPI, OpenTelemetry, Dockerfile – Docker checks deferred):

| Service | HTTP / gRPC | Database / schema | Gateway upstream paths |
|---|---|---|---|
| **Reporting** | 7181 / 7182 | `nexora_reporting` / `reporting` | `/api/v1/reports/{everything}` |
| **Notification** | 7191 / 7192 | `nexora_notification` / `notification` | `/api/v1/notifications/{everything}` |
| **Document** | 7201 / 7202 | `nexora_document` / `document` + file storage | `/api/v1/documents/{everything}` |

`tools/local-dev/setup-postgres.ps1` creates the three databases (idempotent); `configure-secrets.ps1` gains the SMTP
password and the Reporting / Notification / Document service-client secrets; `start-all.bat` / `stop-all.bat` and the
runtime kit learn the new ports. Ports, connection strings, storage paths and SMTP endpoints come from configuration –
none hardcoded.

### 3.1 Service interactions (new arrows in bold)

```
 Accounting Engine ── **LedgerEntriesPostedV1, OpenItemChangedV1** (outbox) ──────────────▶ Reporting
 Accounting Config ── LedgerAccount*/AccountGroupChanged/FinancialYear*/Period* (existing) ─▶ Reporting
 User Administration ─ Organization*/User* (existing) ───────────────────────────────────▶ Reporting, Notification, Identity
 Engine ── Party* (existing) ─────────────────────────────────────────────────────────────▶ Reporting
 Reporting ── **LedgerFeed.Stream / GetBalances** (gRPC, service token) ──────────────────▶ Accounting Engine   (backfill, rebuild, reconciliation)
 Reporting ── **AccountLookup / PeriodService** (gRPC, existing, service token) ──────────▶ Accounting Config  (backfill)
 Workflow ── ApprovalStartedV1 / CompletedV1 / RejectedV1 (existing) ─────────────────────▶ **Notification**
 Engine ── AccountingPostingFailedV1 (existing) ──────────────────────────────────────────▶ **Notification**
 Identity, Reporting, any ── **NotificationRequestedV1** (command) ──────────────────────▶ Notification
 Notification ── **UserDirectory.ListUsersWithPermission** (gRPC) ───────────────────────▶ User Administration
 App ── upload / download ──▶ **Document** ── **DocumentOwner.CheckAccess** (gRPC, user token) ──▶ Engine (journals, vouchers)
 Reporting ── **StoreGeneratedFile** (gRPC, service token) ──────────────────────────────▶ Document   (background exports)
```

Phase 2A rules stay: gRPC with deadlines and retries; an unavailable dependency answers **503
`dependency_unavailable`** and changes nothing; messages are retried and never lost.

---

## 4. Reporting Service

### 4.1 Projections (outline – details in `ReportingProjections.md` and `Phase3_Database_Design.md`)

| Table | Key columns | Fed by |
|---|---|---|
| `organizations` | unit id, parent, type, code, name, company id, base currency, active | `Organization*V1` (same projection pattern as Accounting) |
| `accounts`, `account_groups`, `statement_classifications` | ids, code, name, type, normal balance, classification, cash-flow category, control kind, flags, group path | `LedgerAccount*V1`, `AccountGroupChangedV1`; backfill `AccountLookup` |
| `financial_years`, `financial_periods` | ids, dates, status | `FinancialYear*V1`, `FinancialPeriodStatusChangedV1`; backfill `PeriodService` |
| `parties` | id, company, type, code, name, category | `Party*V1` |
| `ledger_lines` | GL entry id (PK), company, unit, account, period, year, journal id / number / type / date, line description, party, document ref, debit, credit, source module / document, posted at, posted by name | **`LedgerEntriesPostedV1`** |
| `period_balances` | company, unit, account, period → debit total, credit total | derived from `ledger_lines` in the same transaction |
| `open_items` | open-item id, party, account, unit, document ref / date, due date, side, original, open amount, status, kind | **`OpenItemChangedV1`** |
| `projection_checkpoints` | projection, company, last event position, last event at, status (Live / Rebuilding / Faulted), row checksum | consumers, rebuild |
| `processed_events` | event id (PK) | idempotency (with the Wolverine inbox) |

Projections are **append / upsert only through consumers**; report queries are read-only. Data-scope filters (`IUnitScoped`,
Phase 1) apply to `ledger_lines`, `period_balances`, `open_items`; parties and the chart are company-level.

### 4.2 Ledger feed from the Engine (P3-Q1)

- New event **`LedgerEntriesPostedV1`** (Engine outbox, same transaction as posting): journal header + its GL rows; large
  journals are split into chunks (`Reporting:FeedChunkSize`, default 500 rows) with `ChunkIndex` / `ChunkCount`; each
  chunk is idempotent by GL entry id. Reversals and closing / auto / opening journals use the same event (they are GL rows).
- New event **`OpenItemChangedV1`** (create, allocation, allocation reversal, journal reversal) with the open item's new state
  and a per-item `Version` – Reporting keeps the highest version (out-of-order safe).
- New gRPC **`LedgerFeed`** on the Engine (service token, permission `accounts.ledger.feed`):
  `GetEntries` / `GetOpenItems` (paged by id) and `GetParties` for backfill and rebuild, `GetBalances` for
  reconciliation. *(2026-11-26: no `ledger_position` column – GL ids are UUID v7, the feed pages by id and Reporting
  de-duplicates by GL id, so `gl_entries` stays untouched; open items get a `change_version` – §17 / Overview §7.)*
- `JournalPostedV1` / `JournalReversedV1` stay unchanged for their existing consumers.

### 4.3 Rebuild, reconciliation, freshness (P3-Q2, P3-Q3)

- **Rebuild** per company (`POST /api/v1/reports/projections/rebuild`, permission `reports.projection.rebuild`, audited):
  stream into shadow tables, compare checksums, then swap in one transaction; live reports keep serving the old data
  meanwhile; events arriving during the rebuild are applied after the swap from the recorded position.
- **Reconciliation** (scheduled `Reporting:ReconciliationCron` + on demand): Reporting `period_balances` vs Engine
  `GetBalances` per company / period / account / branch, and open items vs Engine; differences listed on the projection
  status screen, logged, and raise a notification to holders of `reports.projection.rebuild`.
- **Freshness:** every report answer carries `dataAsOf` (last applied event time) and `lagSeconds`; the viewer shows
  "Data as of …" and a warning above `reports.freshness.warn-seconds` (default 120).

### 4.4 Financial statements (P3-Q5..Q7)

- **Statement layouts** (`statement_layouts`, `statement_layout_lines`) owned by Reporting: per statement kind (BS, PL, CF)
  an ordered tree of lines – heading, account line (selects accounts by **statement classification**, optionally
  narrowed by account group or cash-flow category), subtotal / total (formula over line codes), sign convention. Seeded
  standard layouts **IFRS** and **Ind AS** (matching the Phase 2A chart standards); a company gets a copy of its chart
  standard's layout and may edit it (`reports.layout.configure`, audited). Validation: every posting account of the
  statement's type lands on exactly one line – unassigned accounts are shown on an "Unclassified" line and flagged.
- **Trial Balance:** as-of date or period range, group level / account level, opening – movement – closing, branch
  filter, zero-balance toggle; check row Σ debit = Σ credit.
- **Profit and Loss:** period range, comparatives (previous period, same period last year – P3-Q7), branch columns option.
- **Balance Sheet:** as-of date with comparative; current-year profit (not yet closed) shown under equity from the P&L
  so the statement balances before year-end close; check row Assets = Liabilities + Equity.
- **Cash Flow (indirect, P3-Q6):** net profit → adjustments from layout lines marked non-cash (e.g. depreciation
  classification) → changes in Operating balance-sheet accounts → Investing → Financing; net change compared with the
  movement of `Cash`-category accounts; any difference shown on a flagged check line (never silently plugged).
- **General Ledger / Account Ledger:** opening, lines with running balance, closing; filters account, period, branch,
  party; drill-down to the journal (Engine journal view, existing screen).

### 4.5 Registers and sub-ledger reports

Journal register (all journal types, status Posted / Reversed, numbers, totals), voucher register (Receipt / Payment /
Contra with bank, instrument, party), **AR / AP ageing** (buckets and basis from settings – P3-Q8; by party, category,
branch; totals reconcile with the control accounts), **party statement** (opening, transactions, allocations, closing,
open items; printable), **transaction summaries** (by account / journal type / source module / period).

### 4.6 Report execution and export (P3-Q9, P3-Q10)

- All reports are `GET /api/v1/reports/{report}` with typed parameters, server-side paging for line reports, a row cap
  for interactive requests (`Reporting:InteractiveMaxRows`, 5 000).
- **On-screen export:** CSV and PDF client-side through the existing `createPdf` (PDFMake – architecture skill) with the
  client header from `pdf-settings.json`; the export call is audited server-side (`POST /reports/{report}/export-log`).
- **Background export** above `reports.export.background-threshold-rows` (default 5 000) or on request: `report_jobs`
  (Queued → Running → Completed / Failed / Expired), server-side **CSV and Excel (ClosedXML, MIT)**; the file is stored in
  the Document Service as a generated file owned by the requester, expires after `reports.export.retention-days` (7);
  `NotificationRequestedV1` "Report ready" with the link. PDF above `reports.pdf.max-rows` (5 000) is not offered – the
  viewer offers Excel / CSV instead.

### 4.7 REST API (outline)

`GET /api/v1/reports/catalogue` (reports the user may run), `GET /reports/trial-balance|profit-and-loss|balance-sheet|cash-flow|general-ledger|account-ledger|journal-register|voucher-register|ageing|party-statement|transaction-summary`,
`POST /reports/{report}/export-log`, `POST /reports/jobs`, `GET /reports/jobs[/{id}]`, `POST /reports/jobs/{id}/cancel`,
`GET/POST/PUT /reports/layouts[/{id}]`, `POST /reports/layouts/{id}/validate|reset`, `GET /reports/dashboard`,
`GET /reports/projections/status`, `POST /reports/projections/rebuild`, `POST /reports/projections/reconcile`.

### 4.8 Events and audit

Consumes §4.1 events. Publishes `NotificationRequestedV1`, `AuditRecordedV1` (`Report` category for export / print /
background job / layout change / rebuild; viewing a report is **not** audited – P3-Q9).

---

## 5. Accounting Engine changes

| Change | Detail |
|---|---|
| `open_items.change_version` | Incremented on every open-item change, the ordering key for `OpenItemChangedV1` (guard function extended); `gl_entries` unchanged |
| Events | `LedgerEntriesPostedV1` (chunked), `OpenItemChangedV1` in the posting / allocation / reversal transactions |
| gRPC `LedgerFeed` | `GetEntries`, `GetOpenItems`, `GetParties`, `GetBalances` – service token, `accounts.ledger.feed`, company in the request |
| gRPC `DocumentOwner` | `CheckAccess(entityType = journal, entityId, action = view / attach / remove)` with the **user's** token → allowed, company, unit, owner status (Draft / Posted …) |
| Journal / voucher DTOs | `attachmentCount` (from a Document event projection `DocumentAttachedV1` / `DocumentRemovedV1`) |
| Existing TB / GL endpoints | stay (verification, reconciliation source); their menu items move to the Reports menu backed by Reporting (P3-Q4) |

---

## 6. Notification Service

### 6.1 Entities (outline – `Notifications.md`)

| Table | Key columns | Rules |
|---|---|---|
| `notification_types` | code (`approval.requested`, `approval.completed`, `approval.rejected`, `report.ready`, `posting.exception`, `projection.drift`, `identity.password-reset`, …), category, channels allowed, mandatory flag | Seeded catalogue (JSON, like the event catalogue); security types are mandatory |
| `notification_templates` | type code, channel (Email / InApp), locale, subject, body (plain + HTML), organisation id (null = global) | `{{placeholder}}` substitution from the request's model; HTML encoded; organisation override wins over global |
| `notifications` | id, recipient user, organisation, type, title, body, link, created, read at, archived | In-app inbox; recipient sees only own rows |
| `email_messages` | id, notification id, to (masked in lists), subject, status (Queued / Sent / Failed / Suppressed), attempts, last error, sent at | Outbox-driven sender; retries with backoff, then Failed (visible to admins) |
| `user_preferences` | user, type category, email on / off | In-app always on; mandatory types ignore opt-out |
| `user_contacts` | user id, email, display name, active | Projection from `UserCreated/Updated/Deactivated/ReactivatedV1` |

### 6.2 Behaviour

- **`NotificationRequestedV1`** (command): type, recipients (user ids **or** a permission + organisation / unit for role
  resolution), model, link, correlation id. Idempotent by request id.
- **Approval notifications:** consumes `ApprovalStartedV1` (and a new step-opened field if needed) → recipients =
  users holding the approver permission / role for the organisation and unit, resolved by **`UserDirectory.ListUsersWithPermission`**
  (User Administration gRPC, new), **excluding the submitter** (segregation of duties); `ApprovalCompletedV1` /
  `ApprovalRejectedV1` → the submitter.
- **Email transport (P3-Q12):** MailKit SMTP (host, port, TLS, sender from settings; password in user secrets);
  Development mode **Pickup** writes `.eml` files to `Notification:Email:PickupDirectory` so no SMTP server is needed
  locally. Emails never contain tokens other than the password-reset link, never contain financial figures beyond the
  template's summary.
- **In-app (P3-Q11):** header bell with unread count; polling `GET /api/v1/notifications/unread-count` every
  `notification.poll-seconds` (60); list, mark read, mark all read, archive.

### 6.3 REST API (outline)

`GET /api/v1/notifications`, `GET /…/unread-count`, `POST /…/{id}/read`, `POST /…/read-all`, `POST /…/{id}/archive`,
`GET/PUT /…/preferences`, `GET /…/templates`, `PUT /…/templates/{id}`, `POST /…/templates/{id}/preview`,
`GET /…/emails` (admin delivery log, masked), `POST /…/emails/{id}/retry`.

---

## 7. Document Service

### 7.1 Entities (outline – `DocumentManagement.md`)

| Table | Key columns | Rules |
|---|---|---|
| `documents` | id, organisation, unit, owner service, owner entity type, owner entity id, file name, content type, size, SHA-256, storage key, scan status (Pending / Clean / Infected / ScanFailed), kind (Attachment / Generated), expires at, uploaded by, removed by / at / reason | Immutable content; storage key never exposed; removal is a soft flag + storage delete job |
| `document_access_log` | document id, user, action (Download / Preview), at | Downloads audited |

### 7.2 Rules (P3-Q15, P3-Q16)

- **Storage provider** abstraction `IFileStore`: `FileSystem` (local development, `Documents:Storage:Root`, default
  `%LOCALAPPDATA%\Nexora\documents`) and `S3` (S3-compatible / MinIO for Docker and production – adapter built, verified
  when Docker work resumes).
- **Validation:** max size `document.max-size-mb` (10), allowed types `document.allowed-types`
  (`pdf,png,jpg,jpeg,xlsx,csv,docx`) checked by extension **and** file signature; file names sanitised; max attachments
  per entity `Documents:MaxPerEntity` (20).
- **Scan hook** `IFileScanner`: `ClamAV` (clamd TCP) and `Development` (marks Clean, logs a warning; refused outside
  Development). Downloads only for `Clean` files; `Infected` files are deleted from storage and the owner notified.
- **Access:** every upload / list / download / remove asks the owning service through **`DocumentOwner.CheckAccess`**
  with the caller's token, so the owner's permissions and data scope decide. Journals / vouchers: attach while Draft /
  Submitted with the owner's edit permission, after posting with `accounts.journal.attach` (supporting papers arrive late);
  remove only while the owner is Draft; posted owners' attachments are append-only. Generated files (report exports) are
  visible only to the requester.
- Publishes `DocumentAttachedV1`, `DocumentRemovedV1`, audit (`Document` category).

### 7.3 REST / gRPC (outline)

REST: `POST /api/v1/documents` (multipart, owner reference), `GET /api/v1/documents?ownerType=&ownerId=`,
`GET /…/{id}`, `GET /…/{id}/content`, `DELETE /…/{id}` (reason). gRPC (service token): `StoreGeneratedFile`,
`GetDownloadLink` (short-lived signed link for notifications).

---

## 8. Identity – self-service password reset (WP 3.10, P3-Q17)

- `POST /api/auth/password/forgot { usernameOrEmail }` → always **202** with the same body and similar timing
  (anti-enumeration); strict rate limit per IP and per account at the gateway and in Identity.
- Token: 32 random bytes, stored as SHA-256 hash, single use, lifetime `identity.password-reset.token-minutes` (30); a new
  request invalidates older tokens; inactive / locked users get no email.
- Identity keeps the user's **email** from `UserCreatedV1` / `UserUpdatedV1` (new column; it has none today) and sends
  `NotificationRequestedV1` (`identity.password-reset`, mandatory) with the link
  `{App:BaseUrl}/reset-password?token=…` (base URL from configuration).
- `POST /api/auth/password/reset { token, newPassword }` → policy and history checks, clears the lockout and the
  forced-change flag, **revokes every session and refresh token**, audits `identity.password.reset-self` (Security);
  confirmation email.
- Login page: "Forgot password?" link and two new public routes (`/forgot-password`, `/reset-password`).

---

## 9. Permissions (catalogue registration, P3-Q9)

| Service | New keys |
|---|---|
| Reporting | `reports.statements.view` / `.export` / `.print` (TB, P&L, BS, CF) · `reports.ledger.view` / `.export` / `.print` (GL, account ledger) · `reports.registers.view` / `.export` / `.print` (journal / voucher registers, transaction summary) · `reports.receivables.view` / `.export` / `.print` · `reports.payables.view` / `.export` / `.print` (ageing, party statements) · `reports.dashboard.view` · `reports.layout.view` / `.configure` · `reports.job.manage` (other users' jobs) · `reports.projection.view` / `.rebuild` |
| Notification | `notification.template.view` / `.configure` · `notification.delivery.view` / `.retry` (own inbox and preferences need no key) |
| Document | attachments have no keys of their own – access follows the owner (`DocumentOwner.CheckAccess`); `documents.admin.view` (storage / scan status screen); `documents.generated.store` (service-token only, report exports) |
| Accounting Engine | `accounts.journal.attach` (attach after posting) · `accounts.ledger.feed` (service-token only) |
| User Administration | `admin.directory.resolve` (service-token only, for `ListUsersWithPermission`) |

System Administrator receives every key automatically. Service clients (P2B-Q17): `nexora-reporting`
(`accounts.ledger.feed`, `accounts.coa.view`, `accounts.year.view`, `documents.generated.store`), `nexora-notification`
(`admin.directory.resolve`).

---

## 10. Frontend (App)

New top-level **Reports** menu (menu seed, both `routes.json` copies, route config, help per screen):

| Route | Screen | Highlights |
|---|---|---|
| `/reports/trial-balance` | Trial balance (moves from Accounts, P3-Q4) | Filters, group / account level, drill-down to ledger |
| `/reports/profit-and-loss`, `/reports/balance-sheet`, `/reports/cash-flow` | Statements | Layout-driven rows, comparatives, check rows, expand line → accounts → ledger |
| `/reports/general-ledger`, `/reports/account-ledger` | Ledgers (GL moves from Accounts) | Running balance, drill-down to the journal |
| `/reports/journal-register`, `/reports/voucher-register`, `/reports/transaction-summary` | Registers | DataTable conventions |
| `/reports/ageing`, `/reports/party-statement` | Receivables / payables | AR / AP switch, buckets, print statement |
| `/reports/my-exports` | My exports | Background jobs, download, expiry |
| `/reports/layouts` | Statement layouts | Tree editor, validate, reset to standard |
| `/reports/projections` | Reporting data status | Lag, checkpoints, reconciliation result, rebuild |
| `/dashboard` (changed) | Management dashboard | Cash / bank position, AR / AP summary, P&L trend (charts, P3-Q18) |
| `/notifications` | Notifications | Inbox, preferences; header bell |
| `/administration/notification-templates`, `/administration/email-log` | Templates, delivery log | Preview, retry |
| `/forgot-password`, `/reset-password` | Public auth pages | Same layout as login |
| Journal / voucher drawers (changed) | Attachments panel | Upload (drag-and-drop), list, download, remove while draft |

Shared report viewer component: parameter bar, "Data as of", check-row banner, export menu (CSV / PDF / Excel in
background), drill-down navigation that keeps filters, print through `createPdf` with a per-report layout in
`pdf-settings.json` (`exports.<report>`).

---

## 11. Cross-cutting

- **Settings** (Configuration catalogue): `reports.ageing.basis` (DueDate / DocumentDate, DueDate),
  `reports.ageing.buckets` (`30,60,90,120`), `reports.export.background-threshold-rows` (5000), `reports.pdf.max-rows`
  (5000), `reports.export.retention-days` (7), `reports.freshness.warn-seconds` (120), `notification.poll-seconds` (60),
  `notification.email.enabled` (true), `document.max-size-mb` (10), `document.allowed-types`,
  `identity.password-reset.token-minutes` (30). Technical limits stay in `appsettings.json`.
- **Data scopes:** every report query and background job runs with the requester's scope captured at request time;
  a branch user's export contains only their branches; dashboard figures likewise.
- **Sensitive data:** party tax ids and bank account numbers stay masked in reports and exports (Phase 2B §4.7);
  email addresses masked in delivery logs; reset tokens never logged; file storage keys never exposed.
- **Integrity:** Reporting is read-only for accounting – it never writes back; statements show check rows instead of
  forcing balances; reconciliation and rebuild checksums prove the projection.
- **Availability:** Engine outage → reports keep serving the projection (with lag shown); Reporting outage never affects
  posting; Notification outage → requests wait in the queue; Document outage → attachments panel shows 503, journals still
  work.
- **Performance:** projection indexes per report access path; interactive row caps; background jobs for large exports;
  chart reads for statements come from the local projection (no gRPC per report – fixes the Phase 2A "chart read on
  every trial balance" limit).

---

## 12. Sprints and checkpoints

Each checkpoint follows the context.md §2 procedure (snapshot `YOA-pre-P3-Cn-*` → change → full build 0/0 → frontend
checks → complete runtime suite with outage tests → checkpoint log → user review). Numbering restarts at C1. Detailed
order, sprint files and suites: `docs/sprints/Phase3_Overview.md` §2.

| Sprint | Checkpoint | Content |
|---|---|---|
| **13** | C1 | Reporting service skeleton; reference projections (organisations, chart, years / periods, parties) with backfill; Engine `open_items.change_version`, `LedgerFeed` gRPC, `LedgerEntriesPostedV1`, `OpenItemChangedV1`; service clients |
| | C2 | Ledger projections (lines, period balances, open items), idempotency, rebuild (shadow + swap), reconciliation job, freshness, projection status API + screen |
| | C3 | Statement layouts (seed IFRS / Ind AS, copy per company, editor API), Trial Balance, P&L, Balance Sheet, GL, Account Ledger APIs with permissions and data scopes |
| **14** | C4 | Cash Flow (indirect), comparatives, layout validation; check rows |
| | C5 | Registers and sub-ledger reports: journal / voucher registers, ageing, party statements, transaction summaries |
| | C6 | Frontend: Reports menu, report viewer, drill-down, client CSV / PDF, layouts screen; TB / GL menu items switched to Reporting |
| **15** | C7 | Notification Service: catalogue, templates, email (SMTP / Pickup), in-app inbox, preferences, `ListUsersWithPermission`, approval / posting-exception notifications; bell, inbox, templates, delivery log UI |
| | C8 | Self-service password reset (Identity email projection, tokens, endpoints, login UI) |
| | C9 | Document Service: storage, validation, scan hook, `DocumentOwner` on the Engine, attachments panel on journals / vouchers |
| **16** | C10 | Background exports: report jobs, CSV / Excel server-side, generated files in Document, "report ready" notification, My exports |
| | C11 | Management dashboard (API + charts) |
| | C12 | `Phase3Exit` suite, docs (`Phase3_Reporting_Services.md`, `Local_Development_Setup.md`), close-out |

---

## 13. Decisions (**proposed defaults accepted 2026-11-26** – user: "start phase 3 sprint one by one")

| # | Question | Proposed default | Alternative |
|---|---|---|---|
| P3-Q1 | How does Reporting get ledger lines? `JournalPostedV1` carries no lines | **New `LedgerEntriesPostedV1` with the GL rows (chunked) + `OpenItemChangedV1`**, plus Engine gRPC `LedgerFeed` for backfill / rebuild / reconciliation | Thin event + Reporting fetches each journal by gRPC (simpler contract, but Reporting depends on the Engine for every posting) |
| P3-Q2 | Consistency and freshness | Eventual; every answer carries `dataAsOf` / `lagSeconds`; warning above 120 s; scheduled + on-demand reconciliation | Read-through to the Engine when lag is high (breaks D5 separation) |
| P3-Q3 | Rebuild | Per company into shadow tables, checksum compare, atomic swap; live reports continue; permission + audit | Full truncate-and-replay with downtime |
| P3-Q4 | Existing Engine trial balance / general ledger | **Keep the Engine endpoints** (verification, reconciliation); the menu items move to **Reports** backed by Reporting once C3 reconciliation passes | Keep both screens side by side |
| P3-Q5 | Statement layout ownership | **Reporting owns layouts**, seeded IFRS / Ind AS, copied per company, editable; lines select by classification (optional group / cash-flow category) | Layouts in Accounting Configuration (configuration next to the chart; Reporting would project them) |
| P3-Q6 | Cash flow | **Indirect method**; non-cash adjustments selected by layout lines; difference to the actual cash movement shown on a flagged check line | Direct method (needs counter-account analysis of every cash line – later) |
| P3-Q7 | Comparatives | Previous period and same period last year; optional branch columns | None in Phase 3 |
| P3-Q8 | Ageing | Basis **due date** (setting, document date optional); buckets setting `30,60,90,120` | Fixed buckets |
| P3-Q9 | Report permissions | **Per report family** (statements, ledger, registers, receivables, payables) × view / export / print; viewing not audited, export / print / jobs audited | One key per report (≈ 33 keys) |
| P3-Q10 | Export formats | On screen: CSV + PDF client-side (PDFMake, binding); background: CSV + Excel server-side (ClosedXML, MIT) above 5 000 rows; no PDF above 5 000 rows | Server-side PDF (adds a PDF library beside PDFMake) |
| P3-Q11 | In-app delivery | **Polling** (60 s) | SignalR / WebSocket through Ocelot (real-time, more moving parts) |
| P3-Q12 | Email transport | MailKit SMTP; **Pickup directory in Development** (no SMTP server locally) | A local SMTP sink tool (smtp4dev / Papercut) |
| P3-Q13 | Templates and preferences | Seeded per type and channel, global with organisation override, editable with preview; users may switch off email per category except mandatory (security) types | Fixed templates in code |
| P3-Q14 | Approval recipients | Approvers resolved by permission / role and unit through User Administration gRPC, **submitter excluded** | Workflow resolves and sends user ids |
| P3-Q15 | File storage and scanning | `FileSystem` in local development, `S3` (MinIO) adapter for Docker / production; `IFileScanner` with ClamAV, Development scanner marks Clean (refused outside Development); downloads only when Clean | Database `bytea` storage; no scanning until production |
| P3-Q16 | Attachment rules | Access via owner's `DocumentOwner.CheckAccess`; attach any time (after posting needs `accounts.journal.attach`); remove only while Draft; 10 MB, `pdf,png,jpg,jpeg,xlsx,csv,docx`, signature check, 20 per entity | Attachments only on drafts |
| P3-Q17 | Password reset | Username **or** email, always 202, 30-minute single-use hashed token, sessions revoked, Identity stores the email from user events | Email only; administrator-initiated only |
| P3-Q18 | Dashboard charts | **`recharts`** (MIT) for line / bar / donut, colours from the theme tokens | Plain SVG components (no dependency) |
| P3-Q19 | New services, ports, databases | Reporting 7181 / 7182 `nexora_reporting`; Notification 7191 / 7192 `nexora_notification`; Document 7201 / 7202 `nexora_document` | – |
| P3-Q20 | Browser checklist | **None** (Phase 2 practice); runtime suites + exit suite only | A `docs/phase3_chk.md` at the end |
| P3-Q21 | Start | Approve this plan and the sprint plan → write the sprint files and `Phase3_Database_Design.md` → code on the user's go-ahead | Start C1 straight after this plan |

---

## 14. Exit criteria (plan §9 + Phase 3 work packages) → evidence

| # | Criterion | Evidence |
|---|---|---|
| X1 | Report totals reconcile with Engine balances for every account, branch and period (automated reconciliation) | P3-EX-01 |
| X2 | Reports and exports respect branch scope – a branch user sees only their branches | P3-EX-02 |
| X3 | A rebuilt projection matches the live projection (checksums equal); duplicate or out-of-order events do not change totals | P3-EX-03 |
| X4 | Balance Sheet balances (incl. current-year profit); P&L net = TB income − expense; cash-flow net change = movement of Cash-category accounts | P3-EX-04 |
| X5 | AR / AP ageing and party statements reconcile with open items and control-account balances | P3-EX-05 |
| X6 | Every report endpoint enforces its permission; export / print / background jobs are audited | P3-EX-06 |
| X7 | A large export runs in the background, only the requester can download it, a "report ready" notification arrives, the file expires | P3-EX-07 |
| X8 | An approval request notifies eligible approvers (in-app + email) but not the submitter; failed email is retried and then visible as Failed | P3-EX-08 |
| X9 | Password reset: no enumeration, single use, expiry, policy enforced, sessions revoked, audited | P3-EX-09 |
| X10 | Attachments: wrong type / size refused, downloads only after a Clean scan, access follows the owner's permission and scope, posted journals' attachments cannot be removed | P3-EX-10 |
| X11 | Dashboard figures equal the reports they summarise | P3-EX-11 |

---

## 15. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Reporting drifts from the ledger | GL rows in the event, idempotent by GL id, scheduled reconciliation, rebuild with checksums (X1, X3) |
| Very large journals (opening: 2 000 lines) exceed message size | Chunked `LedgerEntriesPostedV1` |
| Statements depend on configuration mistakes | Layout validation, "Unclassified" line, check rows shown – never plugged |
| Stale data confuses users | `dataAsOf` on every report, lag warning, projection status screen |
| Notification spam / leakage | Recipients resolved by permission and unit, submitter excluded, preferences, no sensitive data in email |
| Malicious uploads | Signature + extension check, size cap, scan before download, storage keys hidden, owner-based access |
| Account enumeration through password reset | Uniform 202 and timing, rate limits, no email for inactive / locked users |
| Three new services stretch the team | Service template, shared BuildingBlocks, Notification / Document kept minimal (no versioning, no real-time push) |

---

## 16. Effort (estimate)

~8 weeks (Sprints 13–16) for the reference squad; 12 checkpoints. Docker / Compose / CI entries, MinIO and ClamAV
containers stay deferred.

## 17. Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| C1 | 2026-11-26 | **Done – complete runtime suite with outage tests 364/364** (Release + Debug non-incremental 0 / 0; frontend typecheck / lint / build / rule check clean, 349 files). First run 358/364: one **code defect** fixed – `LedgerFeedReader` used PascalCase column aliases, but the context's snake_case naming convention also applies to `SqlQuery` result types (`GetEntries` / `GetOpenItems` / `GetBalances` answered `Unknown`); three **test defects** fixed – RP-01 expected BS / PL counts swapped (5 / 6), RP-02 / RP-03 `-f` precedence in the count helpers, RP-06 Windows PowerShell 5.1 `ConvertTo-Json` cannot serialise a generic `List`. RP suite alone 10/10, then the complete rerun 364/364. Earlier: user ran `setup-postgres.ps1` + `configure-secrets.ps1` for `nexora_reporting` and `ReportingServiceClientSecret`. Snapshot `YOA-pre-P3-C1-20261126-081003.zip`. **Contracts:** `LedgerEntriesPostedV1` (+ `LedgerEntryLine`, `ReversalOfJournalType`), `OpenItemChangedV1`; `ledger_feed.proto` (`GetEntries`, `GetOpenItems`, `GetParties`, `GetBalances`); `account_lookup.proto` additive `cash_flow_category`, `is_contra`, `classifications`. **Accounting Configuration:** `GetChart` fills them. **Engine:** migration `ReportingFeed` (`open_items.change_version`, guard: version must grow); `OpenItem.ChangeVersion` bumped by `Allocate` / `Release` / `MarkReversed`; `OpenItemChangeFeed` + `EngineUnitOfWork` (replaces `IUnitOfWork`) publish open-item events at every commit and flush; `PostingRoutine` publishes `LedgerEntriesPostedV1` chunks (`LedgerFeed:ChunkSize` 500) for every journal type; `LedgerFeedGrpcService` (service clients only, `accounts.ledger.feed`, data scope off) with `LedgerFeedReader` (raw SQL, id paging); service-token scheme on the Engine host. **Identity:** client `nexora-reporting`. **Reporting (new):** Domain (company sync state, reference rows newest-wins, `JournalClasses`), Application (catalogues, ports, idempotent reference consumers, `CompanySynchronizer`, company guard, status query), Infrastructure (`ReportingDbContext`, migration `InitialCreate` with the eleven classifications, `ReportingStore`, gRPC sources, `CompanySyncWorker`), Api (`GET /api/v1/reports/projections/status`). **Wiring:** solution, gateway route + OpenAPI, `common.ps1`, `configure-secrets.ps1`, `start-all.bat` / `stop-all.bat`, runner (starts Reporting), kit `ReportingUrl`. **Tests:** `ReportingProjections.Tests.ps1` RP-00..RP-09; JR-02 → 38 Engine keys; **pre-existing defect fixed:** `GrpcProbe` did not compile (`CachedSettingsProvider` constructor changed in Phase 2B; the runner built it silently and ran a stale binary). Release + Debug 0 / 0. |
| C2 | 2026-11-26 | **Done – complete runtime suite with outage tests 379/379** (364 + RP-10..RP-14 + RB-00..RB-09; no regression); Release + Debug non-incremental 0 / 0; frontend typecheck / lint / build / rule check clean (358 files, 22 routes, 21 help screens). Plan: `Phase3_C2_Task_Plan.md` (approved with D1–D6, Q1–Q5). Snapshot `YOA-pre-P3-C2-20261126-102912.zip`. **Engine:** `LedgerFeed.GetHead` (additive; EXPLAIN: index path `ix_gl_entries_organization_id_period_id` exists, sequential scan only on the small local table – no Engine index added). **Reporting:** migration `LedgerProjections` (`ledger_lines`, `period_balances`, `open_items`, `rebuild_runs`, `reconciliation_runs` / `_differences`, `UNLOGGED` shadow tables, company columns, C1 companies → `NotLoaded`); consumers `LedgerEntriesPostedHandler` / `OpenItemChangedHandler` (one CTE statement under the shared company lock; only inserted rows reach balances and counters; newest open-item version wins); `RebuildRunner` (shadow-and-swap for initial load and manual rebuild, exclusive lock, checksums, audit), `ReconciliationRunner` (balances, head count, every open item, grace re-check, no automatic rebuild), `ProjectionRunWorker` (claims, scheduling, start-up recovery, 90-day retention), `FreshnessWorker`; API status / rebuild / reconcile / run history / run differences; Development-only `Reporting:Testing:RebuildPauseSeconds` refused elsewhere. **App:** Reports menu (seed), `/reports/projections` Reporting data status (cards, history tabs, differences drawer, Reconcile now / Rebuild, 5 s refresh while running), help. **Defects found by the tests and fixed:** (1) *code* – the outbox unit of work commits the open transaction, so the explicit commit afterwards threw: every swap reported failure and companies stayed `Loading`; the consumers had the same latent fault (masked by Wolverine retries) – commit now only if still open (Engine pattern); (2) *code / design* – the planned swap merge ("union of live rows, higher open-item version wins") kept damaged live rows, so a rebuild could not repair an inflated open-item version (RB-03); open items are now read from the Engine under the exclusive lock and only live GL rows posted since the run started are merged; (3) *tests* – RB postings in February (a Future period), RB-09 port 8080 held by Windows, psql boolean `f`, cascades (RB-05 empty run id, RB-07 / RB-08). One rerun of the RB suites used a stale binary after a compile error (unused variable) – the runner command now stops on a failed build. |
| C2 remediation | 2026-11-26 | **Done – complete runtime suite with outage tests 385/385** (379 + RB-10..RB-14 + AU-14; no regression); Release + Debug non-incremental 0 / 0; frontend typecheck / lint / build / rule check clean (358 files, 22 routes, 21 help screens). Pre-remediation snapshot `YOA-pre-P3-C2R-20261126-132137.zip` (pre-C2 snapshot kept). (1) 5-minute `posted_at` merge removed – Engine-verified merge with additive `LedgerFeed.GetEntriesByIds` (≤ 5 000 ids, service clients, no Engine schema change); (2) Q1: not-ready run requests 503 `dependency_unavailable` (409 kept for running runs); (3) `GetHead` benchmark only (`Phase3_C2_GetHead_Benchmark.md`: current query 3.7 s / full seq scan for a 4M-row company at 10M rows; recommended index `(organization_id, created_at)` + pending-only head, or a counter on `account_balances` – **user decision: neither for now**, current `GetHead` kept until production-scale benchmarking shows a need); (4) audit category `Report` (Audit domain, `AuditCategories`, frontend filter, four projection audits; deploy Audit first). Defects found: **test only** – RB-11 expected psql `f` for a `boolean || text` concatenation (gives `false`); RB-12 Windows PowerShell 5.1 did not unroll the RabbitMQ bindings array (404) and Wolverine binds with the exchange name as routing key. No code defect. Runner rebuild pause 20 s (was 8). **C2 formally approved and closed by the user 2026-11-26 (385/385). C3 not authorised yet.** |
| C2 follow-up X13 | 2026-11-26 | **Done – complete runtime suite with outage tests 394/394** (385 + RS-00..RS-08; no regression); Release + Debug non-incremental 0 / 0; frontend typecheck / lint / build / rule check clean (358 files). Snapshot `YOA-pre-P3-C2F-20261126-162045.zip`. Root cause of the 126 chart dead letters: C1 `xmin` row version on `reporting_companies` + parallel chart consumers (removed by C2 D7). Fix A: sync requests keep the latest request time (a request during a running re-read was silently lost). Fix B: an event rejected as outdated requests the matching re-read (organisation events unchanged). Development-only `Reporting:Testing:SyncPauseSeconds`. Replay: all 126 replayed through the dead-letter endpoint (history `replay_count` 1, none dead-lettered again, none waiting in the inbox); the 35 affected companies equal Accounting Configuration / Engine in groups, accounts, years, periods and parties; Reporting dead letters 0. Test defects found and fixed: `-f` precedence in a digest helper; System.Net.Http not loaded in Windows PowerShell 5.1; RS-08 waited for `Handled` inbox rows that Wolverine purges after handling. No code defect. No schema, migration, contract, checksum, C3 or RP-01 change. **Awaiting the user's review; C3 not started (G1 not approved).** |
| X13 Plan 1 – reference reconciliation | 2026-11-26 | **Done – complete runtime suite with outage tests 402/402** (394 + RR-00..RR-07); Release + Debug non-incremental 0 / 0; frontend typecheck / lint / build / rule check clean. Snapshot `YOA-pre-P3-X13R4-20261126-174821.zip`. Reconciliation compares groups, accounts, years (code, dates), periods and parties with `GetChart` / `ListPeriods` / `GetParties` (year status not compared – no source call); persistent differences of kind `Reference` (migration `ReferenceReconciliation`, check constraint widened) request the matching re-read automatically (approved; not a rebuild); screen label "Reference data" and help text. Test defect fixed: RR-01 matched the rendered log message, which quotes string values – now matches the structured fields. No code defect. |
| X13 Plan 2 – lock order | 2026-11-26 | **Done – complete runtime suite with outage tests 404/404** (402 + RS-09, RS-10); Release + Debug non-incremental 0 / 0; frontend checks clean (no frontend change). Snapshot `YOA-pre-P3-X13R2-20261126-184744.zip`. Reference events lock the company row first (`IReportingStore.LockCompanyForEventAsync`, `ICompanyLockScope` – commits only if the outbox did not), the sync worker's order; no schema / permission / contract change. Test defects fixed: RS-10 sent 40 changes through the gateway and hit its per-user rate limit (429; one read was limited, so its rename went out empty → 400) – the load now goes to Accounting Configuration directly; the parallel helper prints failed answers. No code defect. |
| X13 Plan 3 – organisation re-sync | 2026-11-26 | **Done – complete runtime suite with outage tests 408/408** (404 + RS-11..RS-14); Release + Debug non-incremental 0 / 0; frontend checks clean. Snapshot `YOA-pre-P3-X13R1-20261126-195214.zip`. Identity: `nexora-reporting` + `admin.organization.view`; User Administration: service-token authentication, `GetOrganization` / `GetDescendants` open to service clients holding the permission, `IsUserAssigned` user-only (security change); Reporting: migration `OrganizationSync` (`organization_sync_requested_at`), organisation re-read with the service token (also in the initial load), outdated organisation events and new units without a path request it, organisation handlers lock the company first, reconciliation compares the subtree. **Code defect found by RS-11 and fixed:** the unit → company lookup used the stored path, which is missing when a parent is not projected – now walks the parent ids; the load reads the subtree so paths are set. Deployment order: Identity → User Administration → Reporting. **All three X13 plans done; awaiting the user's review. C3 not started (G1 / G2 not approved).** |
| C3 – G1 scope (S0–S5) | 2026-11-26 | **Done – complete runtime suite with outage tests 426/426** (408 + FR-00..FR-32 (17 cases) + RS-15; RP-01 updated (E1); no regression); Release + Debug non-incremental 0 / 0; frontend typecheck / lint / build / rule check clean (358 files, no frontend change). Snapshot `YOA-pre-P3-C3-20261126-214022.zip`. G1 approved by the user (plan rev. 3: X1–X12 as recommended, X3 option A, X13 closed, E1, E5, security sign-off S-1, risk acceptance A-1). **Reporting:** permissions `reports.statements.view`, `reports.ledger.view`, `reports.layout.view`, `reports.layout.configure`; setting `reports.statement.standard` (IFRS / IND_AS); `Reporting:InteractiveMaxRows` (5 000; runner 60); report foundation (one `REPEATABLE READ READ ONLY` snapshot per report, fail-closed scope with `{scope:alias}` predicate, `ReportGate`, meta with freshness / reconciliation / dead letters / reference pending); APIs Trial Balance (as of / period range, account or group level, total or branch columns), General Ledger, Account Ledger (party filter, running balance, paging, 413 `report.too_large`, 503 `dependency_unavailable` + `Retry-After`); statement layouts (migration `StatementLayouts`: tables only, composite parent key; effective / get / validate / customise / edit / reset, audited category Report). **No standard layouts seeded (G2 open).** Defects found: **code** – (1) the calendar check used periods only, so a date in a year whose period rows were missing was refused (now checks year spans); (2) the not-ready / too-large errors were retried by the platform retry policy, so a lazy company answered 400 after the retry (both now derive from `DomainException`). **Closed-C2 finding, not changed (separate approval):** the run worker executes every due scheduled reconciliation inline before claiming manual runs, so a manual rebuild can wait behind a backlog of old test companies. Test defects fixed: FR-04 determinism, FR-10 assertion, FR-22 account choice, FR-23 company-B check, FR-30 range (cap 60), PowerShell 5.1 `if` in arguments and `+=` on a scalar. **G2 (IFRS / Ind AS layout trees) awaiting approval.** |
| C3 – G2 scope (S6–S9) | 2026-11-26 | **Done – complete runtime suite with outage tests 430/430** (426 + FR-01, FR-03, FR-12, FR-13; FR-02, FR-05, FR-22, FR-27, FR-30 extended to the statements; no regression; FR suite 21/21 at the first run); Release + Debug non-incremental 0 / 0; no frontend change. G2 approved by the user ("Approve as drafted"). **Reporting:** seed files `Layouts/ifrs.json`, `Layouts/ind-as.json` (the four trees of FinancialReports.md §1.1.6, copied with the API), `LayoutSeedLoader` / `LayoutSeeder` (`Reporting:LayoutFiles`; skip existing standard + kind + version, validate first, tolerate a concurrent insert, failures logged); `StatementEvaluator` (first picking line wins, `UNCLASSIFIED` incl. unsynchronised accounts, `CurrentProfit`, formulas evaluated once); `GET /api/v1/reports/profit-and-loss` (Regular + Opening, range may span years, `level=line|account`, `columns=total|branch`, `netProfit`) and `/balance-sheet` (`currentProfit`, `check`, `checkPassed`); `comparative` refused 400 `report.parameter_unsupported` (C4). FR-12 closes and re-opens FY2026: P&L equals the Engine (Closing journals and their reversals excluded) at each stage, BS check 0 and `CurrentProfit` 40 / 0 / 40; FR-13 IFRS and Ind AS. **S9:** synthetic 100 000-line company in a rolled-back transaction – every report query below 200 ms (C3 plan §10); linear sequential reads noted for later hardening, no index added. No code defect, no test defect. No closed-C2, other-service, building-block or contract change. **Awaiting the G3 review.** |
| C3 follow-up (G1 findings) | 2026-11-27 | **Done – complete runtime suite with outage tests 431/431** (430 + RB-15; RS-15 and FR-30 extended; no regression); Release + Debug non-incremental 0 / 0; no frontend change. User approval ("Approve all three"). Snapshot `YOA-pre-P3-C3F-20261127-080820.zip`. (1) **Closed C2, Reporting run worker:** new setting `Reporting:ScheduledReconciliationsPerPass` (default 1, validated 1–100); each pass starts at most that many scheduled reconciliations, the longest-unreconciled first, so manual rebuilds / reconciliations are claimed at the next pass instead of after the whole backlog (RB-15: claimed after ≤ 2 scheduled runs; the overdue companies reconciled afterwards). (2) **Building block:** `DataScopeDeniedException` added to `BusinessFailures` – a 403 `data_scope.denied` is answered at once (no ~1.6 s retry cooldowns), not logged as an error, and a consumer hitting it is dead-lettered at once (FR-30: 403 in < 1.2 s, no exception logged); all services rebuilt, no API or contract change. (3) **Tests only:** GrpcProbe `approvers` mode; RS-15 proves User Administration `ApproverCheck` refuses the Reporting service token (ListRoles / GetUserRoles) while a company user token is answered – no security defect. Test defects fixed during the run: RS-15 used a wrong token variable, then the administrator token (no organisation claim) as the control – now the suite's company user. RS-02 timed out once (90 s wait for a re-read while Reporting was restarted with the 10 s sync pause) and passed on the rerun and in the complete suite – timing under load, not related to the changes. **Awaiting the G3 review.** |
| C3 – G3 | 2026-11-27 | **C3 APPROVED AND CLOSED by the user ("C3 - G3 approved"), 431/431.** Accepted as built: the P&L / BS `unclassified` list at the top level of the answer (not in `meta`); the Balance Sheet filters by branch (`unitIds`, branch scope) but has no `columns=branch` (spec §1.4); the S9 hardening options (C3 plan §10) are deferred until volumes need them. No further C3 changes unless requested. C4 / C6 not started – each needs the user's go-ahead. |
| C4 | 2026-11-27 | **Done – awaiting G3-C4.** Plan `Phase3_C4_Task_Plan.md`: G1-C4 (Y1–Y13 as recommended) and G2-C4 (CF trees as drafted) approved by the user. Snapshot `YOA-pre-P3-C4-20261127-103046.zip`. **Reporting:** migration `CashFlowLayouts` (`statement_layout_lines.contra_filter`, check of `cash_flow_section`); `CF` layout kind with the `contra` selector and CF validation; `GET /api/v1/reports/cash-flow` (indirect; Regular-class movements; opening cash incl. Opening-class cash; `None` note; check never plugged; branch columns); comparatives `previousPeriod` / `previousYear` on P&L, BS and CF (`comparativeAmount`, `variance`, `available = false` when outside the calendar; refused with branch columns and on the Trial Balance); IFRS / Ind AS CF standards seeded (19 lines each). **Tests:** FinancialReports 29/29 with outage tests (FR-14..FR-19 new; FR-40 / FR-41 carried from C3; FR-01, 02, 05, 13, 27 extended). **Complete suite with outage tests:** run 1 435/439, run 2 437/439 – every failure outside C4 and each passed on its own: RB-10 / RB-11 (set-up slower than the 20 s rebuild pause under load; passed on rerun), RS-08 (test race – the replay is scheduled, history checked too early; now waits), ID-16 (test defect – the gateway's fixed window is not aligned to the first request, so 12 logins could straddle two windows; now 21), US-06 / US-08 (test race – the login's `last_login_at` projection changes the row version after it was read; now waits). Release + Debug non-incremental 0 / 0; no frontend change. S6 performance: cash flow ≈ 50 ms at 100 000 lines (plan §10). No other service, building block, contract or closed-checkpoint code changed. |
| C4 – G3 | 2026-11-27 | **C4 APPROVED AND CLOSED by the user ("C4 - G3 approved")**, accepted with complete runs 435/439 and 437/439 (all failures outside C4, each passing on rerun; test-only fixes RS-08, ID-16, US-06). No further C4 changes unless requested. C6 not started – needs the user's go-ahead. |
| C5 | 2026-11-27 | **Done – awaiting G3-C5.** G1-C5 approved (Z1–Z14, E-C5-1..4). Registers and sub-ledger reports (journal / voucher register, AR / AP ageing at any date, party statements, transaction summary), allocation history (Engine `AllocationChangedV1`, `GetAllocations`), journal header details in the ledger feed, Upgrade runs for companies loaded before C5. Complete suite with outage tests 452/453 (FH-02 Phase 1 window-boundary flake; run 1 447/453 with timing failures and the settings defect). Approved fix of closed C2 / C3 settings readers (default when Configuration and cache cannot answer). Code defect fixed: empty `accountIds` filter. S7: every C5 query < 250 ms at 100 000 lines. Details: `Phase3_C5_Task_Plan.md` §11, `RegistersAndSubledgerReports.md` §3. |
| C5 – G3 | 2026-11-27 | **C5 APPROVED AND CLOSED by the user ("C5 - G3 approved")**, 452/453 complete run plus FH-02 resolved (test-only, ForwardedHeaders 4/4 in three runs). Accepted deviations: header details on the ledger rows (no `journal_headers`), one route per ledger, bank / cash as ledger accounts, no journal class in the transaction summary. No further C5 changes unless requested. C6 not started – needs the user's go-ahead. |
| C6 / C7 | 2026-11-28 | C6 closed (G3-C6a, G3-C6b approved). **C7 done – G3-C7 approved 2026-11-28, C7 closed.** G1-C7 approved (N1–N14, E-C7-1..4). Notification service (7191 / 7192, `nexora_notification`), User Administration `UserDirectory`, Workflow `ApprovalLevelOpenedV1`, header bell and two administration screens; Notifications 18/18; complete suite with outage tests 472/475 (AZ-02 / NT-15 test fixes, RB-15 load timing – each passing on rerun). Details and deviations D-C7-1..8: `Phase3_C7_Task_Plan.md` §10. |
| C8 | 2026-11-28 | **Done – G3-C8 approved 2026-11-28, C8 closed.** G1-C8 approved (R1–R12, E-C8-1..4). Self-service password reset (Identity email projection / backfill, hashed single-use tokens, forgot / reset endpoints, gateway limits), Notification `identity.password-changed` and security-email redaction, App pages; PasswordReset 12/12; **complete suite with outage tests 487/487**. Details and deviations D-C8-1..4: `Phase3_C8_Task_Plan.md` §10. |
| C9 | 2026-11-30 | **Done – G3-C9 approved 2026-11-30, C9 closed** (deviations in `DocumentManagement.md` §5 accepted). G1-C9 approved (M1–M14, E-C9-1..5); first attempt reverted on the user's request 2026-11-29, re-implemented. Document service (7201 / 7202, `nexora_document`), Engine `DocumentOwner` gRPC + `accounts.journal.attach` + `journal_attachment_counts`, Notification `document.infected`, App attachments panel and Files column; Documents 13/13 (scan-worker outbox defect fixed); **complete suite with outage tests 498/500** – JR-01 expected table list updated (new table), R5 rate-limit window timing; Journals 12/12 and Regression 13/13 on rerun. Builds Release / Debug 0/0, frontend checks clean. As-built record and deviations: `docs/sprints/DocumentManagement.md` §5 (`Phase3_C9_Task_Plan.md` kept unchanged at the user's request). |
| C10 | 2026-11-30 | **Moved to the backlog by the user** – background exports are not built in Phase 3; X7 / P3-EX-07 leave the exit suite until C10 returns (`Phase3_Overview.md` §7). |
| C11 | 2026-11-30 | **G1-C11 approved 2026-11-30 (all recommendations). Implemented 2026-11-30. G3-C11 approved 2026-11-30 – C11 closed:** `docs/sprints/ManagementDashboard.md` §6, `Phase3_C11_Task_Plan.md` §10 (K1–K16, E-C11-1..4; deviations D-C11-1..9; findings F-C11-1 / F-C11-2); Dashboard 14 / 14; complete suite 513 / 514 (RB-13 timing, passing on rerun). |

## 18. Next steps

1. ~~Confirm or change P3-Q1..Q21.~~ Accepted 2026-11-26.
2. Sprint files are written **sprint by sprint** (user: "one by one"): Sprint 13 done (`ReportingProjections.md`,
   `FinancialReports.md`, `Phase3_Database_Design.md` §1–§5); Sprint 14 `RegistersAndSubledgerReports.md`; Sprint 15
   `Notifications.md`, `PasswordSelfServiceReset.md`, `DocumentManagement.md`; Sprint 16 `ReportExport.md`,
   `ManagementDashboard.md`.
3. C1 on the user's go-ahead for its execution task plan; C1 → C2 → C3 one by one with review between.

---

© 2026 NEXORA. All rights reserved.
