This file defines **Chart of Accounts** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 2.1 Chart of Accounts (frontend part of 2.7) |
| Service | Accounting Configuration (`nexora_acct_config`, schema `acctcfg`, 7151/7152) |
| Status | Decisions accepted 2026-11-21 (P2A-Q1, Q2, Q3, Q9) · **awaiting review** |
| Depends on | `Phase2A_Overview.md`, `Phase1_Overview.md` §4, `OrganizationManagement.md` (financial entities), `AuditTrail.md` |
| Decisions | D4: the Engine validates accounts only through `AccountLookup` gRPC · D10: one base currency per company |
| Requirements | `BaseWorkflow.md` §2.2 "Chart of Accounts" and "Accounting Design Principles", §10.4, §10.5; plan WP 2.1 |

---

## 1. Chart of Accounts

### 1.1 Service skeleton and organisation projection (C1)
The Accounting Configuration Service is cloned from the Sample template and owns the Chart of Accounts and the financial calendar (`FinancialPeriods.md`).

#### Key Entities
- **Organization (projection)**: read-only copy of the User Administration units needed to validate the company and its base currency.

#### Workflow / Process
1. Create the service from the Sample template (Phase 2A overview §3), database `nexora_acct_config`, schema `acctcfg`.
2. Register the permission catalogue (§1.6) and the setting `accounts.coa.max-depth` at start-up.
3. Consume `OrganizationCreatedV1 / UpdatedV1 / StatusChangedV1` into `organizations` (idempotent, inbox).
4. **On-demand fill** (changed 2026-11-22, C1): a request that needs an organisation the projection does not know (created before the service existed, or its event still on the way) reads it once through `OrganizationService.GetOrganization` with the **caller's token** and stores it (`INSERT … ON CONFLICT DO NOTHING`). A start-up back-fill is not possible: User Administration's gRPC needs a user token and NEXORA has no service-to-service identity.
5. `GET /api/v1/accounts/chart/context` (`accounts.coa.view`): the active organisation's code, name, financial-entity flag, base currency, active flag and `canHoldAccounts`; used by the screens for the empty / not-a-company state.

#### Business Rules
- Chart and calendar exist only for **financial entities** (`is_financial_entity`); any other active organisation → 400 `organization_not_financial_entity`.
- An inactive company is read-only (400 `organization_inactive` on changes).

#### Table Design

TableName :organizations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Organisation unit id (from User Administration, primary key) | uuid | Yes | | |
| parent_id | Parent unit | uuid | No | | |
| code | Unit code (as typed) | varchar(50) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| is_financial_entity | Owns books | boolean | Yes | false | |
| base_currency_code | ISO 4217 base currency | char(3) | No | | |
| path | Materialised path from User Administration (branch ancestry for Workflow rules and data scopes) | varchar(1000) | Yes | | |
| active | Unit active | boolean | Yes | true | |
| last_event_at | Occurred-at of the last applied event (ignore older events) | timestamptz | Yes | | |

Not auditable (projection). Same table in the Engine and Workflow databases.

### 1.2 Account types and statement classifications (seeded)
The five fundamental types are fixed; financial-statement classification is a separate attribute so Phase 3 statements are built from classifications, never from positions in the hierarchy (BaseWorkflow §2.2).

#### Key Entities
- **AccountType**: ASSET, LIABILITY, EQUITY, INCOME, EXPENSE with normal balance and statement.
- **StatementClassification**: the line family an account reports under, valid for one account type.

#### Workflow / Process
- Seeded by migration in every environment; read-only through `GET /api/v1/accounts/chart/types` and `/classifications`.

#### Business Rules

| Type | Code | Normal balance | Statement | Seeded classifications |
|---|---|---|---|---|
| Asset | `ASSET` | Debit | BS | `CURRENT_ASSET`, `NON_CURRENT_ASSET` |
| Liability | `LIABILITY` | Credit | BS | `CURRENT_LIABILITY`, `NON_CURRENT_LIABILITY` |
| Equity | `EQUITY` | Credit | BS | `EQUITY` |
| Income | `INCOME` | Credit | PL | `REVENUE`, `OTHER_INCOME` |
| Expense | `EXPENSE` | Debit | PL | `COST_OF_SALES`, `OPERATING_EXPENSE`, `FINANCE_COST`, `TAX_EXPENSE` |

- Types and classifications are not editable in 2A; new classifications are added by migration (Phase 3 may make them configurable with the statement layout).

#### Table Design

TableName :account_types

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| code | Primary key (`ASSET` …) | varchar(20) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| normal_balance | `Debit` / `Credit` | varchar(10) | Yes | | |
| statement | `BS` (balance sheet) / `PL` (profit and loss) | varchar(2) | Yes | | |
| sort_order | Display order | integer | Yes | | |

TableName :statement_classifications

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| code | Primary key | varchar(50) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| account_type_code | Type it belongs to | varchar(20) | Yes | | account_types |
| sort_order | Display order | integer | Yes | | |

Seeded reference data; not auditable.

### 1.3 Account groups (hierarchy)
Groups organise ledger accounts into a tree per company (P2A-Q2). Groups never take postings.

#### Key Entities
- **AccountGroup**: node of the chart tree with code, name, parent and the account type of its root.

#### Workflow / Process
1. Create root group: choose account type → code, name → saved active → `AccountGroupChangedV1` (`Created`) + audit.
2. Create child group: choose parent → inherits the parent's type → path/depth computed.
3. Edit: code, name, sort order → `AccountGroupChangedV1` (`Updated`) + audit with previous/new values.
4. Deactivate / reactivate → `AccountGroupChangedV1` (`StatusChanged`) + audit.

#### Business Rules
- A root group chooses its type; every descendant group and account inherits it (cannot differ).
- Several root groups per type are allowed (e.g. "Current assets" and "Non-current assets" both roots of ASSET) – the tree view shows the five types as fixed top nodes.
- Depth (root = 1) ≤ setting `accounts.coa.max-depth` (default 6) → otherwise 400 `coa.max_depth_exceeded`.
- Code unique per company ignoring case among groups **and** accounts (one code identifies one node) → 409 `coa.code_exists`.
- Group code may change while no account below it has postings (the code is only a label; accounts keep their ids).
- Deactivation blocked while the group has active child groups or active accounts → 409 `coa.group_has_active_children`.
- Re-parenting groups is not supported in 2A (like organisation units).
- No physical delete.

#### Table Design

TableName :account_groups

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| parent_id | Parent group (null = root) | uuid | No | | account_groups |
| account_type_code | Type (root chooses, descendants inherit) | varchar(20) | Yes | | account_types |
| code | Group code (as typed) | varchar(30) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| sort_order | Order among siblings | integer | Yes | 0 | |
| path | Materialised path `/rootId/.../id/` | varchar(1000) | Yes | | |
| depth | Level (root = 1) | integer | Yes | 1 | |
| active | Whether the group is active | boolean | Yes | true | |

Indexes: `ux_account_groups_code_ci` unique (`organization_id`, `lower(code)`), (`organization_id`, `parent_id`), (`path` varchar_pattern_ops).

### 1.4 Ledger accounts
Ledger accounts are the leaves that receive postings.

#### Key Entities
- **LedgerAccount**: code, name, group, normal balance, statement classification, cash-flow category, flags.

#### Workflow / Process
1. Create: choose group → type inherited → normal balance defaults from type → classification (must belong to the type) → cash-flow category → flags → saved active → `LedgerAccountCreatedV1` + audit.
2. Edit: name, group (same type only), classification, cash-flow category, posting allowed, control kind, contra flag; code only while it has no postings → `LedgerAccountUpdatedV1` + audit.
3. Deactivate / reactivate → `LedgerAccountStatusChangedV1` + audit.
4. Code change and deactivation call the Engine `PostingStatus.GetAccountActivity(org, accountId)` (has postings, balance, pending journals). Engine unavailable → 503 `dependency_unavailable`; the other edits do not need the Engine.

#### Business Rules
- `normal_balance` = the type's normal balance, unless `is_contra` is true, then the opposite side (e.g. accumulated depreciation under ASSET with a credit balance). No other overrides.
- `statement_classification_code` must belong to the account's type → 400 `coa.classification_type_mismatch`.
- `cash_flow_category`: `Operating`, `Investing`, `Financing`, `Cash` (cash and cash equivalents – excluded from the flow itself), `None`. Default by type: ASSET/LIABILITY `Operating`, EQUITY `Financing`, INCOME/EXPENSE `Operating`.
- `control_kind` (`Cash`, `Bank`, `Receivable`, `Payable`) marks a control account. In 2A manual journals may use it but the journal shows a warning (P2A-Q9); from 2B sub-ledger rules restrict it. `Cash` / `Bank` accounts must use cash-flow category `Cash`.
- Postings only to active accounts with `is_posting_allowed` (checked by the Engine through `AccountLookup`).
- Code immutable once the account has postings → 409 `coa.code_locked`.
- Deactivation blocked while the account has a non-zero balance or pending (Submitted / Under approval / Approved) journals → 409 `coa.account_in_use`.
- Moving to another group is allowed only within the same type (history keeps the account id; Phase 3 statements use classifications).
- `currency_code` = the company's base currency in 2A (set automatically; multi-currency accounts from Phase 5).
- No physical delete.

#### Table Design

TableName :ledger_accounts

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| group_id | Parent group | uuid | Yes | | account_groups |
| account_type_code | Type (copied from the group, kept in sync) | varchar(20) | Yes | | account_types |
| code | Account code (as typed) | varchar(30) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| description | Usage notes | varchar(1000) | No | | |
| normal_balance | `Debit` / `Credit` | varchar(10) | Yes | from type | |
| is_contra | Normal balance is the opposite of the type's | boolean | Yes | false | |
| statement_classification_code | Statement line family | varchar(50) | Yes | | statement_classifications |
| cash_flow_category | `Operating` / `Investing` / `Financing` / `Cash` / `None` | varchar(20) | Yes | by type | |
| is_posting_allowed | May receive postings | boolean | Yes | true | |
| control_kind | `Cash` / `Bank` / `Receivable` / `Payable` (null = not a control account) | varchar(20) | No | | |
| currency_code | Account currency (base currency in 2A) | char(3) | Yes | | |
| sort_order | Order within the group | integer | Yes | 0 | |
| active | Whether the account is active | boolean | Yes | true | |

Indexes: `ux_ledger_accounts_code_ci` unique (`organization_id`, `lower(code)`), (`organization_id`, `group_id`), (`organization_id`, `active`). The cross-table code check (groups vs accounts) runs in the handler inside the transaction.

### 1.5 Standard template (P2A-Q1)
A company starts with an empty chart. An administrator may apply the standard template once, then edit freely.

#### Key Entities
- **CoaTemplate / CoaTemplateLine**: a named, versioned list of groups and accounts loaded from JSON.

#### Workflow / Process
1. At start-up the service loads every file listed in `Chart:TemplateFiles` (default `Templates/standard-ifrs.json` shipped with the service) and upserts by `code` + `version` (idempotent). Deployments may add files – no code change.
2. `GET /api/v1/accounts/chart/templates` lists active templates with line counts.
3. `POST /api/v1/accounts/chart/apply-template { templateCode }` (`accounts.coa.apply-template`) creates all groups and accounts in one transaction; one `AccountGroupChangedV1` / `LedgerAccountCreatedV1` per node and one summary audit record (`accounts.coa.template-applied`, template code, version, counts).

#### Business Rules
- Allowed only while the company has **no groups and no accounts** → otherwise 409 `coa.not_empty`.
- Template lines are validated with the same rules as manual entry (type, depth, classification, codes); an invalid file is logged and skipped at start-up, never partially applied.
- The standard template outline (IFRS-style; codes and names are data in the JSON, not code):

| Type | Groups | Accounts (examples) |
|---|---|---|
| ASSET | 1100 Current assets › 1110 Cash and cash equivalents, 1120 Trade receivables, 1130 Inventories, 1140 Prepayments; 1500 Non-current assets › 1510 Property, plant and equipment | 1111 Cash on hand (Cash), 1112 Bank (Bank), 1121 Trade receivables (Receivable), 1131 Inventory, 1141 Prepaid expenses, 1511 Equipment, 1519 Accumulated depreciation (contra) |
| LIABILITY | 2100 Current liabilities; 2500 Non-current liabilities | 2111 Trade payables (Payable), 2121 Accrued expenses, 2131 Tax payable, 2141 Customer advances, 2511 Long-term borrowings |
| EQUITY | 3000 Equity | 3100 Share capital, 3200 Retained earnings |
| INCOME | 4000 Revenue; 4900 Other income | 4100 Sales revenue, 4200 Service revenue, 4910 Other income |
| EXPENSE | 5000 Cost of sales; 6000 Operating expenses; 7000 Finance costs; 8000 Income tax | 5100 Cost of goods sold, 6100 Salaries, 6200 Rent, 6300 Utilities, 6400 Depreciation, 7100 Interest expense, 8100 Income tax expense |

#### Accounting standards (next_step.md 2026-11-24)
- Every template file carries `accountingStandard` (`IFRS` or `IND_AS`; absent = `IFRS`), stored in `coa_templates.accounting_standard` and returned by `GET /templates`.
- Second template `STANDARD-IND-AS` (`Templates/standard-ind-as.json`, 35 groups, 96 accounts), grouped after Schedule III Division II (Ind AS) of the Companies Act 2013:

| Type | Groups | Accounts (examples) |
|---|---|---|
| ASSET | 1000 Non-current assets › 1010 Property, plant and equipment, 1020 Capital work-in-progress, 1030 Right-of-use assets, 1040 Intangible assets, 1050 Financial assets (non-current), 1060 Deferred tax assets (net), 1070 Other non-current assets; 1100 Current assets › 1110 Inventories, 1120 Financial assets (current) › 1130 Trade receivables, 1140 Cash and cash equivalents; 1150 Current tax assets (net), 1160 Other current assets | 1011–1016 PPE classes, 1019 / 1039 / 1049 accumulated depreciation / amortisation (contra), 1111–1115 raw materials … stores and spares, 1131 / 1132 trade receivables (Receivable), 1139 expected credit loss allowance (contra), 1141 Cash on hand (Cash), 1142 Balances with banks (Bank), 1145 other bank balances, 1152 TDS receivable, 1161–1163 GST input credit CGST / SGST / IGST |
| LIABILITY | 2000 Non-current liabilities › 2010 Financial liabilities, 2020 Long-term provisions, 2030 Deferred tax liabilities (net); 2100 Current liabilities › 2110 Financial liabilities › 2120 Trade payables; 2130 Other current liabilities, 2140 Short-term provisions, 2150 Current tax liabilities (net) | 2011 / 2012 borrowings, 2013 / 2112 lease liabilities, 2121 dues of MSME, 2122 dues of other creditors (Payable), 2131–2133 GST output CGST / SGST / IGST, 2134 TDS payable, 2135 statutory dues |
| EQUITY | 3000 Equity › 3200 Other equity | 3100 Equity share capital, 3210 Securities premium, 3220 General reserve, 3230 Retained earnings, 3240 OCI reserve |
| INCOME | 4000 Revenue from operations; 4900 Other income | 4100 Sale of products, 4200 Sale of services, 4300 Other operating revenue, 4910–4940 interest, dividend, gains, FX gain |
| EXPENSE | 5000 Cost of materials and goods; 6000 Employee benefits expense; 7000 Finance costs; 7500 Depreciation and amortisation expense; 7800 Other expenses; 8000 Tax expense | 5100 Cost of materials consumed, 5200 Purchases of stock-in-trade, 5300 Changes in inventories, 6100–6400 salaries, PF contribution, gratuity, staff welfare, 7100–7300 interest, 7510–7530 depreciation / amortisation, 7810–7895 other expenses (incl. payments to auditors, CSR), 8100 Current tax, 8200 Deferred tax |

- Global setting `accounts.coa.default-standard` (Enum `IFRS` / `IND_AS`, default `IFRS`, global only) pre-selects the standard on the empty-chart screen. It never changes a company that already recorded its standard.
- Each company's standard is stored in `company_chart_profiles` (one row per company): applying a template records the template's standard (source `Template`, code, version); `POST /chart/start-manual { accountingStandard }` (`accounts.coa.create`, only while the chart is empty → else 409 `coa.not_empty`) records the chosen standard (source `Manual`); the first root group of an empty chart without a profile records the default standard (source `Manual`). While the chart is still empty, applying a template or starting from scratch records the standard again.
- Companies whose chart existed before standards were recorded stay unset (NS4-3); `PUT /chart/profile { accountingStandard }` (`accounts.coa.edit`) records it once (source `Declared`; a recorded standard → 409 `coa.standard_already_recorded`). `GET /chart/profile` (`accounts.coa.view`) returns the standard (or nulls), source, template, recorded at / by (name), the default standard, whether the chart is empty and the standards on offer. Invalid standard → 400 `coa.standard_invalid`. Every recording is audited (`accounts.coa.standard-recorded`, previous / new standard, source, template).
- UI: the empty chart first shows the **Accounting standard** (pre-selected from the company's record, else the setting) → **Apply standard template** (templates of that standard; "Show all templates" lifts the filter) or **Start from scratch** (records the standard, then opens the root-group form). The chart page shows the company's standard as a tag (tooltip: source, template, when and by whom); "not recorded" with a one-time **Set** action for older charts.

#### Table Design

TableName :company_chart_profiles

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key (= organization_id) | uuid | Yes | | |
| organization_id | Company (unique) | uuid | Yes | | organizations |
| accounting_standard | `IFRS` / `IND_AS` | varchar(20) | Yes | | |
| source | `Template` / `Manual` / `Declared` (template_code set exactly for `Template`) | varchar(20) | Yes | | |
| template_code, template_version | Template applied | varchar(30), integer | No | | |
| created_at/by, modified_at/by, xmin | Audit columns, row version | | | | |

TableName :coa_templates

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| code | Template code (as typed, unique ignoring case) | varchar(30) | Yes | | |
| version | Version from the file | integer | Yes | 1 | |
| name | Display name | varchar(200) | Yes | | |
| description | Purpose | varchar(1000) | No | | |
| accounting_standard | `IFRS` / `IND_AS` from the file | varchar(20) | Yes | IFRS | |
| active | Selectable | boolean | Yes | true | |

TableName :coa_template_lines

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| template_id | Template | uuid | Yes | | coa_templates |
| line_no | Order in the file | integer | Yes | | |
| kind | `Group` / `Account` | varchar(10) | Yes | | |
| parent_code | Code of the parent group (null = root group) | varchar(30) | No | | |
| account_type_code | Type (root groups) | varchar(20) | No | | account_types |
| code, name | Node code and name | varchar(30), varchar(200) | Yes | | |
| statement_classification_code, cash_flow_category, control_kind, is_contra, is_posting_allowed | Account attributes (accounts only) | as in ledger_accounts | No | | |

Indexes: unique (`lower(code)`, `version`) on templates; unique (`template_id`, `lower(code)`) on lines. Not auditable (reference data from files).

### 1.6 gRPC, REST API, events, permissions

#### Workflow / Process

gRPC `Protos/accounts/v1/account_lookup.proto` (provided):

| Method | Request → Response | Use |
|---|---|---|
| `AccountLookup.GetAccounts` | org id, account ids[] (≤ 1000) → per id: found, code, name, active, is_posting_allowed, account_type_code, normal_balance, control_kind, currency_code | Engine: validate one journal in one call |
| `AccountLookup.GetChart` | org id → groups (id, parent, code, name, type, path, active) and accounts (id, group, code, name, type, normal balance, classification, active) | Engine: names and group levels for ledger / trial balance (cached for `Chart:CacheSeconds`, evicted by the chart events) |

REST (all under `/api/v1/accounts/chart`, active organisation from the session):

| Method and path | Permission | Notes |
|---|---|---|
| `GET /types`, `GET /classifications` | `accounts.coa.view` | Seed lists |
| `GET /tree` | `accounts.coa.view` | Groups and accounts for the company, nested; `includeInactive` |
| `GET /groups`, `GET /groups/{id}` | `accounts.coa.view` | List conventions |
| `POST /groups`, `PUT /groups/{id}` | `accounts.coa.create` / `accounts.coa.edit` | Row version on PUT |
| `POST /groups/{id}/deactivate`, `/reactivate` | `accounts.coa.deactivate` | |
| `GET /accounts`, `GET /accounts/{id}` | `accounts.coa.view` | Filters: type, group (subtree), classification, control kind, active, posting allowed; search code/name |
| `POST /accounts`, `PUT /accounts/{id}` | `accounts.coa.create` / `accounts.coa.edit` | |
| `POST /accounts/{id}/deactivate`, `/reactivate` | `accounts.coa.deactivate` | |
| `GET /accounts/export` | `accounts.coa.export` | `ExportResult`, `Export:MaxRows` |
| `GET /templates`, `POST /apply-template` | `accounts.coa.view` / `accounts.coa.apply-template` | §1.5 |

| Event | Payload (besides standard metadata) |
|---|---|
| `AccountGroupChangedV1` | `GroupId`, `ParentId`, `Code`, `Name`, `AccountTypeCode`, `Change` (`Created` / `Updated` / `StatusChanged`), `Active` |
| `LedgerAccountCreatedV1` | `AccountId`, `GroupId`, `Code`, `Name`, `AccountTypeCode`, `NormalBalance`, `StatementClassificationCode`, `CashFlowCategory`, `ControlKind`, `IsPostingAllowed` |
| `LedgerAccountUpdatedV1` | `AccountId`, changed fields |
| `LedgerAccountStatusChangedV1` | `AccountId`, `Status` (`Active` / `Inactive`) |

#### Business Rules
- Audit category `MasterData`, actions `accounts.coa.group-created|group-updated|group-status-changed|account-created|account-updated|account-status-changed|template-applied`, previous/new values.
- Unique indexes registered with `UniqueViolations` (`coa.code_exists`).

| Permission | Use |
|---|---|
| `accounts.coa.view` | Tree, lists, details, types, templates |
| `accounts.coa.create` | Create groups and accounts |
| `accounts.coa.edit` | Edit groups and accounts |
| `accounts.coa.deactivate` | Deactivate / reactivate |
| `accounts.coa.export` | Export (Excel / CSV / PDF) |
| `accounts.coa.apply-template` | Apply the standard template |

#### Table Design
None.

### 1.7 User interface (`/accounts/chart`)

#### Workflow / Process
- Menu **Accounts → Chart of accounts**.
- Left: tree with the five types as fixed top nodes (type colour tag), groups and accounts below (account icon, code – name, inactive greyed), search box filtering the tree, "show inactive" switch.
- Right / drawer: details of the selected node; **Add group**, **Add account** (under the selected group), **Edit**, **Deactivate / Reactivate**; the account form shows type (read-only), normal balance with the contra switch, classification (only the type's), cash-flow category, control kind with a short explanation, posting allowed.
- Empty chart: an empty state with **Apply standard template** (template picker with counts and a confirm dialog) and **Add root group**.
- Toolbar: list view toggle (`DataTable` of accounts with filters), **Export** (Excel / CSV / PDF through `createPdf`, export key `accounts.chart`).
- Help content `domains/help/content/chartOfAccountsHelp.ts` registered for `/accounts/chart`: purpose, types vs groups vs accounts, contra accounts, control accounts, template, code rules, why accounts are deactivated rather than deleted.

#### Business Rules
- Buttons follow effective permissions; the API enforces every rule; errors show the server message.

#### Table Design
None.

---

## 2. Acceptance criteria
- Seed: five types and the classifications exist; they cannot be changed through the API.
- A child group of an ASSET root cannot be EXPENSE (400); depth beyond `accounts.coa.max-depth` → 400.
- `Cash` and `cash` as codes in one company → 409 `coa.code_exists` (also when one is a group and one an account); the same code in another company is allowed.
- An account with a classification of another type → 400; a contra ASSET account has normal balance Credit.
- Applying the template to an empty company creates all nodes and audits once; applying it again → 409 `coa.not_empty`.
- Deactivating a group with active accounts → 409; an account with a non-zero balance or a pending journal → 409 `coa.account_in_use`; with the Engine stopped → 503 and no change.
- Changing the code of an account with postings → 409 `coa.code_locked`.
- `AccountLookup.GetAccounts` with 200 ids answers in one call and reports unknown / inactive / non-posting accounts.
- Every create / edit / status change produces an audit record and the matching event.
- A user without `accounts.coa.view` gets 403 and no menu entry; a non-financial active organisation gets 400.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode account codes, account positions or template content in business logic; the template is data
- Other services never read `acctcfg` tables; they use `AccountLookup` gRPC or the chart events (D4)
