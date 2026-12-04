# Phase 2B – Database Design

| Item | Value |
|---|---|
| Phase | 2B – Vouchers, Cash/Bank, AR/AP, Accounting Events |
| Status | Draft 2026-11-25 – **awaiting review** |
| Scope | Physical changes to `nexora_acct_config` (`acctcfg`) and `nexora_acct_engine` (`engine`): new tables, changed tables, keys, constraints, indexes, triggers, runtime-role grants, seed files, migrations per checkpoint. Workflow and Configuration: configuration / validation only, no schema change |
| Business meaning | `docs/sprints/Phase2B_Overview.md`, `ReceivablesPayables.md`, `VoucherManagement.md`, `CashAndBank.md`, `OpeningBalances.md`, `AccountingEventMapping.md`, `YearEndClosing.md`. If this document and a sprint file disagree, fix both before coding |
| Conventions | `Phase2A_Database_Design.md` §2 unchanged (naming, UUID v7, audit columns, `xmin`, `active`, `numeric(19,4)`, `date` / `timestamptz`, logical cross-database references without FKs – D4, FK `ON DELETE RESTRICT` inside a database) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Overview

| Database | New tables | Changed tables |
|---|---|---|
| `nexora_acct_config` / `acctcfg` | `accounting_event_definitions`, `accounting_event_mappings` | `ledger_accounts` (2 flags), `financial_years` (status `Closing`, close columns) |
| `nexora_acct_engine` / `engine` | `parties`, `open_items`, `allocations`, `voucher_allocations`, `bank_accounts`, `bank_reconciliations`, `bank_reconciliation_items`, `processed_accounting_events`, `posting_exceptions`, `year_close_requests`, `year_opening_balances` | `journals` (types, voucher header), `journal_lines` (party, document, generated flag) |

```
 nexora_acct_config (acctcfg)                         nexora_acct_engine (engine)
 ┌──────────────────────────────────┐  MappingResolver ┌────────────────────────────────────────────┐
 │ ledger_accounts (+flags)         │◀────────────────│ journals (+voucher header) ─ journal_lines   │
 │ accounting_event_definitions     │  AccountLookup  │   (+party, document)                         │
 │ accounting_event_mappings        │  PeriodService  │ parties ─ open_items ─ allocations           │
 │ financial_years (+Closing)       │                 │ voucher_allocations                          │
 │                                  │  YearClose*     │ bank_accounts ─ bank_reconciliations ─ items │
 │                                  │◀═══messages════▶│ processed_accounting_events, posting_exc.    │
 └──────────────────────────────────┘                 │ year_close_requests, year_opening_balances   │
                                                      └────────────────────────────────────────────┘
```

## 2. `nexora_acct_config` (schema `acctcfg`)

### 2.1 `ledger_accounts` (changed – C6, C9)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| is_opening_difference | boolean | No | false | |
| is_retained_earnings | boolean | No | false | |

Indexes (raw SQL, partial unique):
- `ux_ledger_accounts_opening_difference` (`organization_id`) WHERE `is_opening_difference`
- `ux_ledger_accounts_retained_earnings` (`organization_id`) WHERE `is_retained_earnings`

Checks: `ck_ledger_accounts_flags_exclusive`: `NOT (is_opening_difference AND is_retained_earnings)`;
`ck_ledger_accounts_flags_plain`: `(NOT is_opening_difference AND NOT is_retained_earnings) OR control_kind IS NULL`.
The account-type rule (Equity / Liability) is checked in the use case (type lives on the account row: `account_type_code IN ('EQUITY','LIABILITY')` may also be a check – chosen: check `ck_ledger_accounts_flag_types`).

### 2.2 `financial_years` (changed – C9)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| status | varchar(30) | No | `'Open'` | `ck_financial_years_status` extended: `Open` / `Closing` / `Closed` |
| closing_journal_id | uuid | Yes | | Logical (Engine) |
| close_requested_at | timestamptz | Yes | | |
| close_requested_by | varchar(100) | Yes | | |
| closed_at | timestamptz | Yes | | `ck_financial_years_closed`: `(status = 'Closed') = (closed_at IS NOT NULL)` |
| closed_by | varchar(100) | Yes | | |
| reopen_reason | varchar(500) | Yes | | |

### 2.3 `accounting_event_definitions` (new – C7)
Reference data from files (no audit columns, like `coa_templates`).

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| code | varchar(60) | No | | `ck_…_code`: `code ~ '^[A-Z][A-Z0-9_]{2,59}$'` |
| version | integer | No | 1 | |
| name | varchar(200) | No | | |
| source_module | varchar(50) | No | | |
| description | varchar(1000) | Yes | | |
| components | jsonb | No | | `[{"code":"Amount","name":"Amount","required":true}]` |
| dimensions | jsonb | No | `'[]'` | `["branch","partyCategory","paymentMethod"]` |
| account_roles | jsonb | No | `'[]'` | `["PartyControl","BankAccount"]` |
| posting_policy | varchar(20) | No | `'AutoPost'` | `ck_…_policy`: `AutoPost` / `DraftForReview` |
| active | boolean | No | true | |
| loaded_at | timestamptz | No | | |

Indexes: `ux_accounting_event_definitions_code_version` UNIQUE (`code`, `version`);
`ux_accounting_event_definitions_active_code` UNIQUE (`code`) WHERE `active`.

### 2.4 `accounting_event_mappings` (new – C7)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| event_code | varchar(60) | No | | Logical → active definition |
| component | varchar(40) | No | | |
| side | varchar(2) | No | | `ck_…_side`: `Dr` / `Cr` |
| account_source | varchar(10) | No | | `ck_…_source` (see sprint file) |
| ledger_account_id | uuid | Yes | | FK → `ledger_accounts` |
| account_role | varchar(30) | Yes | | `PartyControl` / `BankAccount` |
| branch_id | uuid | Yes | | FK → `organizations` |
| party_category | varchar(30) | Yes | | |
| payment_method | varchar(30) | Yes | | |
| specificity | smallint | No | 0 | Computed by the application: branch 4, party category 2, payment method 1 |
| active | boolean | No | true | |

Indexes:
- `ux_accounting_event_mappings_rule` UNIQUE (`organization_id`, `event_code`, `component`, `side`,
  `coalesce(branch_id, '00000000-0000-0000-0000-000000000000')`, `coalesce(lower(party_category), '')`,
  `coalesce(lower(payment_method), '')`) WHERE `active` → `mapping.duplicate` (registered with `UniqueViolations`)
- `ix_accounting_event_mappings_lookup` (`organization_id`, `event_code`, `component`, `side`) WHERE `active`
The "ambiguous" rule (equal specificity, overlapping conditions) is checked in the use case under the chart advisory
lock of the company.

### 2.5 Migrations (Accounting Configuration)
| Checkpoint | Migration | Content |
|---|---|---|
| C6 | `AccountFlags` | `ledger_accounts` flags, partial unique indexes, checks |
| C7 | `AccountingEvents` | definitions, mappings, indexes |
| C9 | `YearClose` | `financial_years` columns and extended status check |

Seed: `Events/accounting-events.json` (four definitions, `AccountingEventMapping.md` §1.1), loaded at start-up; listed in
`Events:DefinitionFiles`.

## 3. `nexora_acct_engine` (schema `engine`)

### 3.1 Entity relationships

```mermaid
erDiagram
    organizations ||--o{ parties : owns
    parties ||--o{ open_items : has
    journals ||--o{ open_items : "creates at posting"
    journal_lines ||--o| open_items : "party line"
    open_items ||--o{ allocations : "debit side"
    open_items ||--o{ allocations : "credit side"
    journals ||--o{ voucher_allocations : "proposals (draft)"
    bank_accounts ||--o{ journals : "voucher header"
    bank_accounts ||--o{ bank_reconciliations : reconciled
    bank_reconciliations ||--o{ bank_reconciliation_items : items
    gl_entries ||--o| bank_reconciliation_items : cleared
    processed_accounting_events ||--o| journals : "Auto journal"
    processed_accounting_events ||--o| posting_exceptions : exception
    year_close_requests ||--o| journals : "Closing journal"
```

### 3.2 `journals` (changed – C1, C2)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| journal_type | varchar(30) | No | `'General'` | `ck_journals_type` extended: `General`, `Reversal`, `Receipt`, `Payment`, `Contra`, `Opening`, `Closing`, `Auto` |
| voucher_mode | varchar(10) | Yes | | `Bank` / `Cash` |
| bank_account_id | uuid | Yes | | FK → `bank_accounts` |
| counter_bank_account_id | uuid | Yes | | FK → `bank_accounts` |
| party_id | uuid | Yes | | FK → `parties` |
| payee | varchar(200) | Yes | | |
| instrument_no | varchar(50) | Yes | | |
| instrument_date | date | Yes | | |

Checks: `ck_journals_voucher_bank`, `ck_journals_contra_counter` (VoucherManagement §1.1);
`ck_journals_contra_accounts`: `counter_bank_account_id IS NULL OR counter_bank_account_id <> bank_account_id`.
Indexes:
- `ux_journals_source_event_id` UNIQUE (`source_event_id`) WHERE not null (reserved in 2A, created now)
- `ux_journals_opening_per_company` UNIQUE (`organization_id`) WHERE `journal_type = 'Opening' AND status NOT IN ('Cancelled','Rejected','Reversed')`
- `ix_journals_organization_id_journal_type_journal_date` (voucher tabs)
- `ix_journals_bank_account_id`, `ix_journals_party_id`

Trigger `journals_guard` (2A) is extended so the new header columns are frozen once the journal is not a Draft.

### 3.3 `journal_lines` (changed – C1)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| party_id | uuid | Yes | | FK → `parties` |
| document_ref | varchar(50) | Yes | | |
| document_date | date | Yes | | |
| due_date | date | Yes | | `ck_journal_lines_due_date`: `due_date IS NULL OR document_date IS NULL OR due_date >= document_date` |
| is_generated | boolean | No | false | |

Index `ix_journal_lines_party_id` WHERE `party_id IS NOT NULL` (party ledger). `journal_lines_draft_only` (2A) covers the
new columns.

### 3.4 `parties` (new – C1)
+ audit, `xmin`.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| code | varchar(30) | No | | `ux_parties_code_ci` UNIQUE (`organization_id`, `lower(code)`) |
| name | varchar(200) | No | | |
| party_type | varchar(20) | No | | `ck_parties_type`: `Customer` / `Supplier` / `Both` |
| category | varchar(30) | Yes | | |
| tax_id | varchar(50) | Yes | | Sensitive |
| email | varchar(256) | Yes | | |
| phone | varchar(30) | Yes | | |
| address_line1, address_line2, city, state, postal_code, country_code | Phase 1 address columns | Yes | | Owned value object |
| credit_days | integer | No | 0 | `ck_parties_credit_days`: `0..3650` |
| receivable_account_id | uuid | Yes | | Logical; `ck_parties_accounts`: `(party_type = 'Supplier' OR receivable_account_id IS NOT NULL) AND (party_type = 'Customer' OR payable_account_id IS NOT NULL)` |
| payable_account_id | uuid | Yes | | Logical |
| active | boolean | No | true | |

Indexes: `ix_parties_organization_id_party_type`, `ix_parties_organization_id_active`.

### 3.5 `open_items` (new – C1)
Creation pair + `xmin` (updated only by allocations and reversal).

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| organization_unit_id | uuid | No | | Branch or company id (`IUnitScoped`) |
| party_id | uuid | No | | FK → `parties` |
| ledger_account_id | uuid | No | | Logical |
| journal_id | uuid | No | | FK → `journals` |
| journal_line_id | uuid | No | | FK → `journal_lines`; `ux_open_items_journal_line_id` UNIQUE |
| journal_number | varchar(50) | No | | |
| kind | varchar(20) | No | | `ck_open_items_kind`: `Invoice` / `CreditNote` / `Advance` / `Opening` |
| side | varchar(2) | No | | `ck_open_items_side`: `Dr` / `Cr` |
| document_ref | varchar(50) | Yes | | |
| document_date | date | No | | |
| due_date | date | No | | |
| original_amount | numeric(19,4) | No | | `ck_open_items_amounts`: `original_amount > 0 AND open_amount >= 0 AND open_amount <= original_amount` |
| open_amount | numeric(19,4) | No | | |
| status | varchar(20) | No | `'Open'` | `ck_open_items_status`: `Open` / `PartlyAllocated` / `Settled` / `Reversed`; `ck_open_items_status_amount`: `status <> 'Settled' OR open_amount = 0` |
| created_at, created_by | | No | | |

Indexes: `ix_open_items_party` (`organization_id`, `party_id`, `ledger_account_id`, `status`, `due_date`) – suggestions
and party screen; `ix_open_items_organization_unit_id`.
Trigger `open_items_guard`: no DELETE / TRUNCATE; UPDATE may change only `open_amount`, `status` (P0001 → 409
`record_immutable`).

### 3.6 `allocations` (new – C5)
+ audit.

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| organization_id | uuid | No | | FK → `organizations` |
| party_id | uuid | No | | FK → `parties` |
| debit_open_item_id | uuid | No | | FK → `open_items` |
| credit_open_item_id | uuid | No | | FK → `open_items`; `ck_allocations_pair`: `debit_open_item_id <> credit_open_item_id` |
| amount | numeric(19,4) | No | | `ck_allocations_amount`: `> 0` |
| source | varchar(20) | No | `'Manual'` | `Manual` / `Voucher` |
| journal_id | uuid | Yes | | FK → `journals` |
| reversed_at | timestamptz | Yes | | |
| reversed_by | varchar(100) | Yes | | |
| reverse_reason | varchar(500) | Yes | | `ck_allocations_reversal`: `(reversed_at IS NULL) = (reverse_reason IS NULL)` |

Indexes: `ix_allocations_debit_open_item_id`, `ix_allocations_credit_open_item_id`, `ix_allocations_party_id`.
Trigger `allocations_guard`: no DELETE / TRUNCATE; UPDATE only sets the reversal columns once.

### 3.7 `voucher_allocations` (new – C5)

| Column | Type | Null | Default | Notes |
|---|---|---|---|---|
| id | uuid | No | | PK |
| journal_id | uuid | No | | FK → `journals` (draft only; replaced on save) |
| open_item_id | uuid | No | | FK → `open_items` |
| amount | numeric(19,4) | No | | `> 0` |

Index `ux_voucher_allocations_journal_item` UNIQUE (`journal_id`, `open_item_id`).

### 3.8 `bank_accounts` (new – C2)
+ audit, `xmin`. Columns as in `CashAndBank.md` §1.1; `kind` check `Bank` / `Cash`; `ux_bank_accounts_ledger_account`
UNIQUE (`organization_id`, `ledger_account_id`); `ux_bank_accounts_name_ci` UNIQUE (`organization_id`, `lower(name)`).

### 3.9 `bank_reconciliations`, `bank_reconciliation_items` (new – C4)
`bank_reconciliations`: + audit, `xmin`; status check `Draft` / `Completed`; `ck_…_completed`: `(status = 'Completed') =
(completed_at IS NOT NULL)`. Indexes: `ux_bank_reconciliations_one_draft` UNIQUE (`bank_account_id`) WHERE
`status = 'Draft'`; `ix_bank_reconciliations_bank_account_id_statement_date`.

`bank_reconciliation_items`: `ck_…_kind`: `(item_kind = 'Cleared') = (gl_entry_id IS NOT NULL)`;
`ux_bank_reconciliation_items_gl_entry` UNIQUE (`gl_entry_id`) WHERE not null (a GL row is cleared once); FK to
`gl_entries` RESTRICT. Trigger: items of a Completed reconciliation cannot change (re-open first).

### 3.10 `processed_accounting_events`, `posting_exceptions` (new – C8)
Columns as in `AccountingEventMapping.md` §1.5. `processed_accounting_events`: PK `source_event_id`; outcome check
`Posted` / `Exception`; trigger: no DELETE; UPDATE only `outcome`, `journal_id`, `processed_at` (reprocess).
`posting_exceptions`: status check `Open` / `Reprocessed` / `Discarded`; `ux_posting_exceptions_open_event` UNIQUE
(`source_event_id`) WHERE `status = 'Open'`; `ix_posting_exceptions_organization_id_status_document_date` (lists and the
period-close count); no DELETE (trigger).

### 3.11 `year_close_requests`, `year_opening_balances` (new – C9)
`year_close_requests` (idempotency of the saga): PK `request_id` uuid, `organization_id`, `year_id`, `kind` (`Close` /
`Reopen`), `outcome` (`Posted` / `Failed`), `journal_id`, `processed_at`. Append-only (trigger).

`year_opening_balances`: columns as in `YearEndClosing.md` §1.3; `ck_…_one_side`: `debit >= 0 AND credit >= 0 AND
(debit = 0 OR credit = 0)`; `ux_year_opening_balances_current` UNIQUE (`organization_id`, `year_id`,
`ledger_account_id`, `organization_unit_id`) WHERE `superseded_at IS NULL`; trigger: no DELETE; UPDATE only
`superseded_at` (once).

### 3.12 Runtime role `nexora_engine_app` (grants added by the migrations)

| Table | SELECT | INSERT | UPDATE | DELETE |
|---|---|---|---|---|
| parties, bank_accounts | ✓ | ✓ | ✓ | – |
| open_items, allocations, processed_accounting_events, posting_exceptions, year_opening_balances | ✓ | ✓ | ✓ (limited by triggers) | – |
| voucher_allocations, bank_reconciliation_items | ✓ | ✓ | ✓ | ✓ (draft replace) |
| bank_reconciliations | ✓ | ✓ | ✓ | ✓ (Draft cancel; trigger refuses Completed) |
| year_close_requests | ✓ | ✓ | – | – |

TRUNCATE is never granted; the 2A grants on GL tables stay unchanged.

### 3.13 Migrations (Engine, run as owner)
| Checkpoint | Migration | Content |
|---|---|---|
| C1 | `Parties` | `parties`, `open_items`, `journal_lines` columns, `journals.party_id`, triggers, grants |
| C2 | `Vouchers` | `bank_accounts`, `journals` voucher columns (FKs to `bank_accounts`) and types, checks, `journals_guard` update, grants |
| C4 | `BankReconciliation` | `bank_reconciliations`, `bank_reconciliation_items`, triggers, grants |
| C5 | `Allocations` | `allocations`, `voucher_allocations`, triggers, grants |
| C6 | `OpeningJournal` | `ux_journals_opening_per_company` |
| C8 | `AutoPosting` | `ux_journals_source_event_id`, processed events, exceptions, triggers, grants |
| C9 | `YearClose` | `year_close_requests`, `year_opening_balances`, triggers, grants |

Order note: vouchers need bank accounts, so `bank_accounts` and its API move to C2 (screen in C3); C4 adds only the
reconciliation (Overview §2 updated accordingly).

## 4. Workflow and Configuration (no schema change)
- Workflow `appsettings.json` → `Workflow:TransactionTypes` adds `accounts.voucher.receipt`, `accounts.voucher.payment`,
  `accounts.voucher.contra`, `accounts.opening`.
- Configuration: validation of `numbering.voucher.format` requires `{TYPE}`; new settings arrive through the catalogues
  (Overview §4.6).

## 5. Data volume and performance notes
- `open_items` grows with party lines (≈ one per invoice / receipt); the party index serves suggestions and the screen.
- The verify endpoint aggregates `gl_entries` ⋈ `journal_lines` per control account – run on demand, not per request.
- Reconciliation reads uncleared GL rows of one ledger account up to a date (`ix_gl_entries_ledger`, 2A).
- The closing consumer reads `account_balances` of twelve periods for the P&L accounts (PK prefix + period index).
