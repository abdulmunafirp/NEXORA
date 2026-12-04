# Phase 3 – Database Design

| Item | Value |
|---|---|
| Phase | 3 – Reporting, Notifications, Documents |
| Status | **Sprint 13 part written 2026-11-26; C1 and C2 sections updated to the implementation (C2 2026-11-26).** Sections for Sprints 14–16 (registers / ageing indexes, report jobs, Notification, Document, Identity reset tokens) are added with their sprint files; **§6 `nexora_notification` added with C7 (2026-11-28)** |
| Scope | New database `nexora_reporting` (schema `reporting`); changes to `nexora_acct_engine` (`engine.open_items`); Accounting Configuration: gRPC contract only, no schema change |
| Business meaning | `docs/sprints/Phase3_Overview.md`, `ReportingProjections.md`, `FinancialReports.md`. If this document and a sprint file disagree, fix both before coding |
| Conventions | `Phase2A_Database_Design.md` §2 unchanged (snake_case, `pk_` / `ux_` / `ix_` / `fk_` / `ck_` names, UUID v7, audit columns, `xmin`, `numeric(19,4)`, `date` / `timestamptz`, logical cross-database references without FKs, FK `ON DELETE RESTRICT` inside a database) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Overview

| Database | New tables | Changed tables |
|---|---|---|
| `nexora_reporting` / `reporting` (new) | `reporting_companies`, `organizations`, `statement_classifications`, `account_groups`, `accounts`, `financial_years`, `financial_periods`, `parties`, `ledger_lines`, `period_balances`, `open_items`, `rebuild_runs`, `ledger_lines_shadow`, `open_items_shadow`, `reconciliation_runs`, `reconciliation_differences`, `statement_layouts`, `statement_layout_lines` (+ the BuildingBlocks processed-event table and the Wolverine schema) | – |
| `nexora_acct_engine` / `engine` | – | `open_items` (+ `change_version`, guard function) |

```
 nexora_acct_engine (engine)                       nexora_reporting (reporting)
 ┌─────────────────────────────┐ LedgerEntriesPostedV1 ┌──────────────────────────────────────────────┐
 │ gl_entries (unchanged)      │══════════════════════▶│ ledger_lines ──▶ period_balances              │
 │ open_items (+change_version)│ OpenItemChangedV1     │ open_items                                    │
 │ account_balances            │══════════════════════▶│ reporting_companies, organizations            │
 │                             │◀── LedgerFeed gRPC ───│ accounts, account_groups, classifications     │
 └─────────────────────────────┘                       │ financial_years / periods, parties            │
 nexora_acct_config ── chart / calendar events ═══════▶│ rebuild_runs (+ shadows), reconciliation_*    │
                    ◀── AccountLookup / PeriodService ─│ statement_layouts ── statement_layout_lines   │
                                                       └──────────────────────────────────────────────┘
```

## 2. `nexora_reporting` (schema `reporting`)

Column lists: `ReportingProjections.md` §1.1–§1.5 and `FinancialReports.md` §1.1. This section adds keys, constraints
and indexes.

### 2.1 Reference projections (C1)

| Table | Keys and constraints | Indexes |
|---|---|---|
| `reporting_companies` | `pk_reporting_companies` (`organization_id`); `ck_reporting_companies_status` IN (NotLoaded, Loading, Live, Rebuilding, Faulted); `ck_…_reconciliation_status` IN (NotRun, Matched, Drift); sync columns `chart_sync_requested_at`, `calendar_sync_requested_at`, `party_sync_requested_at`, `next_attempt_at` (C1 implementation) | – |
| `organizations` | `pk_organizations` (`id`); no `company_id` column (C1: the company of a branch follows from `path` when reports need it) | `ix_organizations_path` (`varchar_pattern_ops`) |
| `statement_classifications` | `pk_statement_classifications` (`code`); `ck_…_statement` IN (BS, PL) | – |
| `account_groups` | `pk_account_groups` (`id`) | `ix_account_groups_organization_id` |
| `accounts` | `pk_accounts` (`id`); FK `statement_classification_code` → `statement_classifications`; `ck_accounts_cash_flow_category` IN (Operating, Investing, Financing, Cash, None) | `ix_accounts_organization_id`, `ix_accounts_organization_id_statement_classification_code` |
| `financial_years` | `pk_financial_years` (`id`) | `ix_financial_years_organization_id_start_date` |
| `financial_periods` | `pk_financial_periods` (`id`); FK `year_id` → `financial_years` | `ix_financial_periods_organization_id_end_date`, `ix_financial_periods_year_id_number` |
| `parties` | `pk_parties` (`id`) | `ix_parties_organization_id` |

Group / account / year rows of a company are not FK-bound to `reporting_companies` (events may arrive before the
company row; the load creates it).

### 2.2 Ledger projections (C2)

**`ledger_lines`** – `pk_ledger_lines` (`gl_entry_id`); `ck_ledger_lines_one_side` (exactly one of debit / credit
`> 0`, the other `0` – mirrors the Engine); `ck_ledger_lines_journal_class` IN (Regular, Opening, Closing).
Indexes:
- `ix_ledger_lines_ledger` (`organization_id`, `ledger_account_id`, `posting_date`, `journal_number`, `line_no`) – ledgers
  and running balance
- `ix_ledger_lines_organization_id_period_id` – partial-period as-of, period checks
- `ix_ledger_lines_organization_id_organization_unit_id` – data scope
- `ix_ledger_lines_journal_id` – registers (C5)
- `ix_ledger_lines_organization_id_party_id` (partial, `party_id IS NOT NULL`) – party statements (C5)

**`period_balances`** – `pk_period_balances` (`organization_id`, `ledger_account_id`, `period_id`,
`organization_unit_id`, `journal_class`); `ck_period_balances_totals` (both `>= 0`), `ck_period_balances_journal_class`.
Index `ix_period_balances_organization_id_period_id`. **No `period_end_date` (C2 D2):** handlers never call gRPC, and the
period may be unknown when its first line arrives; date-based queries join `financial_periods`.

Consumer write – **one statement** in a transaction holding the company's **shared** advisory lock
(`pg_advisory_xact_lock_shared(hashtextextended('reporting-ledger:' || company, 0))`), as built (`LedgerProjectionWriter`):
```sql
WITH input AS (SELECT * FROM unnest(@gl, @unit, @account, …) AS t(gl_entry_id, organization_unit_id, …)),
ins AS (INSERT INTO reporting.ledger_lines (organization_id, …) SELECT @org, … FROM input
        ON CONFLICT (gl_entry_id) DO NOTHING
        RETURNING organization_unit_id, ledger_account_id, period_id, year_id, journal_class, debit, credit, posted_at),
bal AS (INSERT INTO reporting.period_balances AS b (…) SELECT @org, …, sum(debit), sum(credit) FROM ins
        GROUP BY ledger_account_id, period_id, organization_unit_id, journal_class, year_id
        ORDER BY ledger_account_id, period_id, organization_unit_id, journal_class          -- deadlock-safe lock order
        ON CONFLICT (organization_id, ledger_account_id, period_id, organization_unit_id, journal_class)
        DO UPDATE SET debit_total = b.debit_total + EXCLUDED.debit_total, credit_total = b.credit_total + EXCLUDED.credit_total
        RETURNING 1),
cnt AS (UPDATE reporting.reporting_companies c SET ledger_line_count = c.ledger_line_count + (SELECT count(*) FROM ins),
        last_posted_at = GREATEST(c.last_posted_at, (SELECT max(posted_at) FROM ins)), last_event_at = GREATEST(c.last_event_at, @occurred)
        WHERE c.organization_id = @org RETURNING 1)
SELECT (SELECT count(*) FROM ins)::int;
```
The processed-event mark and any sync request are saved by the outbox unit of work in the same transaction (the unit of
work commits it). Plain ADO.NET commands are used: EF may wrap `SqlQuery` text in a sub-query, and PostgreSQL allows
data-modifying CTEs only at the top level.

**`open_items`** – `pk_open_items` (`id`); `ck_open_items_side` IN (Dr, Cr); `ck_open_items_amounts`
(`open_amount` between 0 and `original_amount`). Indexes `ix_open_items_organization_id_party_id_status`,
`ix_open_items_organization_id_ledger_account_id`, `ix_open_items_organization_id_due_date` (ageing, C5). Upsert
`ON CONFLICT (id) DO UPDATE … WHERE open_items.version < EXCLUDED.version`.

### 2.3 Rebuild and reconciliation (C2)

| Table | Keys | Notes |
|---|---|---|
| `rebuild_runs` | `pk_rebuild_runs` (`id`); `ux_rebuild_runs_running` UNIQUE (`organization_id`) WHERE `status = 'Running'`; `ck_rebuild_runs_status`, `ck_rebuild_runs_kind` (InitialLoad, Manual) | One running run per company; `claimed_at`; `ix_rebuild_runs_organization_id_requested_at` |
| `ledger_lines_shadow` | `pk_ledger_lines_shadow` (`run_id`, `gl_entry_id`) | `LIKE ledger_lines`, no FKs; `UNLOGGED` (refilled from the Engine if lost) |
| `open_items_shadow` | `pk_open_items_shadow` (`run_id`, `id`) | `LIKE open_items`; `UNLOGGED` |
| `reconciliation_runs` | `pk_reconciliation_runs` (`id`); `ux_reconciliation_runs_running` UNIQUE (`organization_id`) WHERE `status = 'Running'`; `ck_…_status`, `ck_…_trigger` | `claimed_at`; `ix_reconciliation_runs_organization_id_started_at` |
| `reconciliation_differences` | `pk_reconciliation_differences` (`run_id`, `seq`); FK `run_id` → `reconciliation_runs` ON DELETE CASCADE; `ck_…_kind` (Balance, EntryCount, OpenItem) | Deleted with their run after the retention |

Swap (one transaction under the company's **exclusive** advisory lock – same key as the consumers' shared lock, so no
consumer transaction is open during it): **Engine-verified merge** – select every live line of the company whose
`gl_entry_id` is not in the shadow (no time filter), look the ids up with `LedgerFeed.GetEntriesByIds` (≤ 5 000 per call)
and insert only the Engine's canonical rows into the shadow, discarding the rest (C2 remediation 2026-11-26; replaced the
"posted since the run started, 5-minute margin" rule) → read the Engine's open items into the shadow (current Engine state ≥ every applied event) → checksums → delete
the company's live `ledger_lines`, `open_items`, `period_balances` → insert from the shadow → rebuild `period_balances`
with one `INSERT … SELECT … GROUP BY` → reset the counters → delete the shadow rows → run outcome and audit; the outbox
unit of work commits. (C2 correction found by RB-03: an earlier "union of all live rows / higher version wins" merge kept
damaged live rows, so a rebuild could not repair them.)

`reporting_companies` (C2): `ledger_line_count`, `last_posted_at`, `engine_line_count`, `engine_last_posted_at`,
`engine_checked_at`, `pending_since`; the optimistic `xmin` row version is no longer mapped (D7). The migration also
sets C1 companies back to `NotLoaded` so their ledgers are loaded once.

### 2.4 Statement layouts (C3)

| Table | Keys and constraints | Indexes |
|---|---|---|
| `statement_layouts` | `pk_statement_layouts` (`id`); `ux_statement_layouts_company_kind` UNIQUE (`organization_id`, `statement_kind`) WHERE `organization_id IS NOT NULL AND active`; `ux_statement_layouts_standard` UNIQUE (`standard_code`, `statement_kind`, `version`) WHERE `organization_id IS NULL`; `ck_…_kind` IN (BS, PL, CF); `ck_…_standard` IN (IFRS, IND_AS) | – |
| `statement_layout_lines` | `pk_statement_layout_lines` (`id`); FK `layout_id` → `statement_layouts` ON DELETE CASCADE; FK `parent_line_id` → `statement_layout_lines`; `ux_statement_layout_lines_layout_id_code` UNIQUE; `ck_…_line_kind` IN (Heading, Accounts, Total, CurrentProfit, NetProfit, CashMovement, Check); `ck_…_sign` IN (AsIs, Reverse); `ck_…_cash_flow_section` IN (Operating, Investing, Financing) | `ix_statement_layout_lines_layout_id_parent_line_id_sort_order` |

`UniqueViolations`: `ux_statement_layouts_company_kind` → 409 `layout.already_customised`,
`ux_statement_layout_lines_layout_id_code` → 409 `layout.line_code_exists`, `ux_rebuild_runs_running` → 409
`reporting.rebuild_running`, `ux_reconciliation_runs_running` → 409 `reporting.reconciliation_running` (registered in C2).

### 2.5 Seed and reference data
- `statement_classifications`: the eleven classifications of `ChartOfAccounts.md` §1.2 (migration seed; same codes as
  Accounting Configuration).
- Standard layouts from `Layouts/ifrs.json`, `Layouts/ind-as.json` (start-up loader, idempotent by code + version).

### 2.6 Migrations (Reporting, run at start-up under the advisory lock)

| Checkpoint | Migration | Content |
|---|---|---|
| C1 | `InitialCreate` | Reference projections, `reporting_companies`, processed-event table, classification seed |
| C2 | `LedgerProjections` | `ledger_lines`, `period_balances`, `open_items`, rebuild and reconciliation tables, shadow tables (raw SQL, `UNLOGGED`), `reporting_companies` columns, C1 companies → `NotLoaded`. The scaffolded drop of `xmin` (system column, D7) was removed by hand |
| C3 | `StatementLayouts` | Layout tables |

Reporting uses the ordinary `nexora` owner role (it is a rebuildable read store, not a system of record); no
separate runtime role.

## 3. `nexora_acct_engine` (schema `engine`) – change

### 3.1 `open_items` (changed – C1)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| change_version | integer | No | 1 | Incremented by every allocation, release and reversal; `ck_open_items_change_version` (`>= 1`) |

Migration `ReportingFeed` (owner): add the column (existing rows get 1); replace `engine.guard_open_items()` so the
allowed-change list is `open_amount`, `status`, `change_version`, `xmin` and `change_version` may only grow:

```sql
CREATE OR REPLACE FUNCTION engine.guard_open_items() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE keep text[] := ARRAY['open_amount','status','change_version','xmin'];
BEGIN
  IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'open items cannot be deleted'; END IF;
  IF (to_jsonb(NEW) - keep) <> (to_jsonb(OLD) - keep) THEN
    RAISE EXCEPTION 'open item % may change only its open amount and status', OLD.id;
  END IF;
  IF NEW.change_version <= OLD.change_version THEN
    RAISE EXCEPTION 'open item % change_version must increase', OLD.id;
  END IF;
  RETURN NEW;
END $$;
```

`gl_entries`, `account_balances` and their triggers / grants are **unchanged** (the feed only reads; P3 deviation from
the plan's `ledger_position`). The runtime role keeps its grants (SELECT / INSERT / UPDATE on `open_items` already).

### 3.2 Feed queries (`LedgerFeed`, read-only, runtime role)
- `GetEntries`: `gl_entries` ⋈ `journals` ⋈ `journal_lines` (party, document ref) `WHERE organization_id = @org AND id >
  @after ORDER BY id LIMIT @limit` – uses the primary key; add `ix_gl_entries_organization_id_id` if the plan shows a
  sequential scan (decided in C1 with `EXPLAIN`).
- `GetOpenItems`: `open_items WHERE organization_id = @org AND id > @after ORDER BY id LIMIT @limit`.
- `GetBalances`: `account_balances WHERE organization_id = @org [AND period_id = ANY(@periods)]`.
- `GetHead` (C2, D1): `count(*), max(created_at) FROM gl_entries WHERE organization_id = @org` (`created_at` = the
  posting time). EXPLAIN 2026-11-26 on the local database (3 257 GL rows, 1 208 for the largest company): sequential scan
  chosen by the planner because the table is small (~1 ms); with sequential scans disabled it uses
  `ix_gl_entries_organization_id_period_id` (bitmap index scan), so the index-backed path exists. **No Engine index added.**
  If counts become slow on large data, the option is a covering index `(organization_id) INCLUDE (created_at)` for
  index-only scans – an Engine migration that needs the user's decision first. Only the freshness worker and the
  reconciliation call it (every 30 s per live company, and per run).

## 4. Accounting Configuration – contract only (C1)
`account_lookup.proto` additive fields: `ChartAccount.cash_flow_category = 13`, `ChartAccount.is_contra = 14`;
`GetChartReply.classifications = 3` (`code`, `name`, `account_type_code`, `statement`, `sort_order`). No schema change.

## 5. Volume and performance notes
- `ledger_lines` grows like `gl_entries` (one row per GL row); statements read `period_balances` (accounts × periods ×
  branches × 3 classes), ledgers use `ix_ledger_lines_ledger` range scans – the same access paths the Engine uses.
- Load / rebuild page size 5 000 rows; a 1 million-row company loads in ~200 calls.
- Shadow tables are `UNLOGGED` and emptied after every run.

## 6. `nexora_notification` (schema `notification`) – Phase 3 C7

Owner role `nexora`; migration `InitialCreate` (C7) applied at start-up; the catalogue seeder refreshes types and
**global** templates from `Catalog/notification-types.json` after the migrations (company overrides are never touched).
Business meaning: `docs/sprints/Notifications.md`.

| Table | Key / columns | Indexes and checks |
|---|---|---|
| `notification_types` | `code` (PK, ≤ 80), `category`, `title`, `channels text[]`, `mandatory`, `placeholders text[]`, `default_link`, `sample_model jsonb`, `sort_order` | – |
| `notification_templates` | `id` (UUID v7), `type_code` → `notification_types` (RESTRICT), `channel` (`InApp` / `Email`), `locale` (`en`), `organization_id` (null = global), `subject`, `title`, `body_text`, `body_html`, `updated_at` / `updated_by`, `xmin` | `ux_notification_templates_owner` (type, channel, locale, organization) **NULLS NOT DISTINCT**; `ck_notification_templates_channel` |
| `notifications` | `id`, `recipient_user_id`, `organization_id` (null = company-less), `type_code`, `title`, `body`, `link`, `source_key`, `count`, `created_at`, `last_occurred_at`, `read_at`, `archived_at` | `ux_notifications_source_recipient` (idempotency); `ix_notifications_inbox` (recipient, organization, archived, created desc) |
| `email_messages` | `id` (also the `.eml` name / `Message-Id`), `notification_id`, `organization_id`, `recipient_user_id`, `type_code`, `source_key`, `to_address`, `to_masked`, `subject`, `body_text`, `body_html`, `status`, `suppress_reason`, `attempts`, `next_attempt_at`, `last_error`, `sent_at`, `created_at` | `ux_email_messages_source_recipient`; `ix_email_messages_due` (`next_attempt_at`, filter `status = 'Queued'`); `ix_email_messages_log` (organization, created desc); `ck_email_messages_status` |
| `user_preferences` | PK (`user_id`, `category`), `email_enabled` | – |
| C8 additions (migration `RedactSecurityEmails`) | `notification_types.redact_after_send`, `email_messages.body_redacted` | Bodies of security emails replaced by `[redacted]` once sent, failed or suppressed |
| `user_contacts` | `user_id` (PK), `username`, `display_name`, `email`, `active`, `organization_ids uuid[]`, `source_occurred_at` | – |
| `contact_sync_state` | `id` = 1, `requested_at`, `completed_at` | `ck_contact_sync_state_singleton` |
| platform | `processed_integration_events`; Wolverine envelope / dead-letter tables in schema `wolverine` | – |

No cross-database foreign keys: user, organisation and source ids are logical references. Email addresses are stored
in full only in `email_messages.to_address` and `user_contacts.email`; every list answers `to_masked`.

## 7. `nexora_identity` (schema `identity`) – change, Phase 3 C8

Migration `PasswordReset` (Identity). Business meaning: `docs/sprints/PasswordSelfServiceReset.md`.

| Change | Columns | Indexes |
|---|---|---|
| `identity_users.email` | `varchar(320)` null, lower-cased, from `UserCreatedV1` / `UserUpdatedV1`; back-filled once from `UserDirectory.ListContacts` | `ix_identity_users_email` (not unique – User Administration owns uniqueness; two matches count as none) |
| `password_reset_tokens` (new) | `id` (UUID v7), `user_id` → `identity_users` (CASCADE), `token_hash` `char(64)` (SHA-256 hex of the 256-bit link value – the value itself is never stored), `created_at`, `expires_at`, `used_at`, `invalidated_at` | `ux_password_reset_tokens_hash`; `ix_password_reset_tokens_user` (`user_id`, `created_at`, hourly cap). Rows deleted `TokenRetentionDays` (7) after expiry by the Identity cleanup |

## 8. `nexora_document` (schema `document`) and Engine attachment counts – Phase 3 C9

Migration `InitialCreate` (Document). Files are stored outside the database (`Documents:Storage:Root`, keys
`yyyy/MM/{id:N}` built from ids only). Business meaning: `docs/sprints/DocumentManagement.md`.

| Table | Columns | Indexes and checks |
|---|---|---|
| `documents` | `id` (UUID v7), `organization_id`, `unit_id`, `owner_type`, `owner_id`, `file_name` (sanitised), `extension`, `content_type`, `size_bytes`, `sha256`, `storage_key` (never returned), `scan_status`, `scan_attempts`, `scanned_at`, `uploaded_by`, `uploaded_at`, `removed_by`, `removed_at`, `removal_reason` | `ix_documents_owner` (`owner_type`, `owner_id`, `removed_at`); `ix_documents_pending` (`uploaded_at`, filter Pending); `ck_documents_scan_status` |
| `document_access_log` | `id`, `document_id` → `documents` (RESTRICT), `user_id`, `action` (`Download`), `at` | `ix_document_access_log_document` |
| platform | `processed_integration_events`; Wolverine tables in schema `wolverine` | – |

**Engine (`nexora_acct_engine`), migration `AttachmentCount`:** `engine.journal_attachment_counts` (`journal_id` PK,
`count`, `updated_at`) kept from `DocumentAttachedV1` / `DocumentRemovedV1`; `SELECT, INSERT, UPDATE` granted to
`nexora_engine_app`. A table of its own so an upload never changes the journal row.

## 9. Sections to add with the next sprint files
Sprint 16: `report_jobs`.

## CLAUDE **Important**
- Migrations and seed data per service, against that service's own database only; applied automatically at start-up
- Never weaken the Engine's append-only guarantees; the open-item guard must stay at least as strict as before
