This file defines **Party Master (customers, suppliers and karigars)** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C1 (Sprint 17) |
| Service | **Party (new)**, `Api/src/Services/Party`, 7211 / 7212, `nexora_party` / `party`; Accounting Engine (party projection, migration export); Accounting Configuration (`AccountLookup`, `TaxService.GetRegions` – C2); App |
| Depends on | `Phase4_Overview.md` §4, `ReceivablesPayables.md` §1.1 (the 2B party model this replaces), `TaxConfiguration.md` §1.1 (tax regions), `DocumentManagement.md` (KYC copies) |
| Decisions | P4-Q1 (Party owns the master, same ids), P4-Q16 (walk-in customer), P4-Q18 / Q19 (KYC threshold as a setting), refinements R1 (`PartySnapshotV1`) and R3 (control accounts move with the party) |
| Status | Written 2026-12-14 – **approved 2026-12-14**. Physical design: `Phase4_Database_Design.md` §3–§4 (deviations DB-1 tax columns on `parties` – applied here; DB-2 party code sequences; DB-3 frozen Engine columns) |

---

## 1. Party Master

### 1.1 Parties
A party is a customer, a supplier, or both, of one company. Suppliers have a **supplier type**; *Job worker* marks a
**karigar**, who appears in the *Assigned karigar* list on orders and the *Supplier / karigar* list on bills and payments.

#### Key Entities
- **Party:** code, name, display name (printed on documents; defaults to the name), party type (`Customer` / `Supplier` /
  `Both`), supplier type (`Trade` / `BullionDealer` / `JobWorker` / `Service`, required when the party is a supplier),
  category (free code, used as a mapping dimension and a pricing group, e.g. `RETAIL`, `WHOLESALE`), walk-in flag, email,
  mobile, notes, active.
- **Tax details** (§1.2), **addresses and contacts** (§1.3), **terms and control accounts** (§1.4), **KYC** (§1.5).

#### Workflow / Process
1. `POST /api/v1/parties` (`parties.customer.create` for type Customer, `parties.supplier.create` for Supplier, both for `Both`)
   with the fields of §1.1–§1.4. The code is generated from `numbering.party.customer.format` / `…supplier.format` when
   `parties.code.mode` = `Auto` (default), or typed when `Manual`.
2. Party checks the control accounts through `AccountLookup.GetAccounts` (service token): each exists, is active, allows
   posting and has `control_kind` Receivable (customer accounts) / Payable (supplier accounts).
3. The party is saved. In the same transaction the outbox gets `PartySnapshotV1` (full state, `Version` = 1),
   `PartyCreatedV1` (existing contract, for Reporting) and `AuditRecordedV1` (`MasterData`, `parties.party.created`, tax ids
   masked).
4. `PUT /parties/{id}` (edit permission of the party's type, row version) changes any field. The **code is locked** once the
   party is used. Only when the code (or the type, §Business Rules) actually changes, Party asks the owners: the new Engine
   gRPC `PartyUsage.Get` (journal lines or open items exist; service token, `accounts.party.view`) and, from C5 / C8 on, the
   same `PartyUsage` method on Purchasing and Sales (documents exist). Any "used" → 409 `party.code_locked`; an owner
   unavailable → 503 `dependency_unavailable`, nothing saved. `GET /parties/{id}/usage` shows the combined answer on the form. Each change → `PartySnapshotV1` (`Version` + 1),
   `PartyUpdatedV1` (changed field names only), audit with previous / new values (masked).
5. `POST /parties/{id}/deactivate|reactivate` (`parties.customer.deactivate` / `parties.supplier.deactivate`) →
   `PartySnapshotV1`, `PartyStatusChangedV1`, audit. Open money or metal balances produce a warning in the answer, not a refusal.
6. Lists: `GET /parties?type=&supplierType=&category=&active=&q=` with the shared list conventions (sort, search, filter,
   export `parties.customer.export` / `parties.supplier.export` – a list containing both types needs both).

#### Business Rules
- Code: Phase 2A code rules (letters, digits, `.`, `-`, `_`, max 30), unique per company ignoring case
  (`ux_parties_code_ci`) → 409 `party.code_duplicate`.
- Name max 200, display name max 200, email (RFC format) max 256, mobile max 20 (digits, `+`, spaces).
- `Supplier` / `Both` require a supplier type; `Customer` must not have one → 400 `party.supplier_type_invalid`.
- Changing the type is allowed only when the removed side has no use (no open items, no documents) → 409 `party.type_in_use`.
  The accounts of the removed kind are dropped.
- No delete – deactivate only. A deactivated party cannot be chosen on new documents. Existing documents and open items stay,
  and can still be settled.
- Parties are company-level; every user of the company with the view permission of the party's type sees them, unless the
  party is restricted to branches (§1.6).

#### Table Design

TableName :parties

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key (UUID v7; **same id as the 2B Engine party** for migrated parties) | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (logical) |
| code | Party code as typed / generated (unique per company ignoring case) | varchar(30) | Yes | | |
| name | Legal / full name | varchar(200) | Yes | | |
| display_name | Name printed on documents | varchar(200) | Yes | name | |
| party_type | `Customer` / `Supplier` / `Both` (check) | varchar(20) | Yes | | |
| supplier_type | `Trade` / `BullionDealer` / `JobWorker` / `Service` (check; null for customers) | varchar(20) | No | | |
| category | Category code (mapping dimension, pricing group) | varchar(30) | No | | |
| is_walk_in | Walk-in customer (§1.7) | boolean | Yes | false | |
| walk_in_unit_id | Branch of a walk-in customer (null = company-wide walk-in) | uuid | No | | organization units (logical) |
| email | Contact email | varchar(256) | No | | |
| mobile | Contact mobile | varchar(20) | No | | |
| notes | Free text | varchar(1000) | No | | |
| snapshot_version | Version of the last `PartySnapshotV1` (increments on every change) | bigint | Yes | 1 | |
| active | Selectable on new documents | boolean | Yes | true | |
| created_by / created_at / modified_by / modified_at, xmin | Audit columns, row version | | Yes | | |

### 1.2 Tax details (GST)
The fields the GST invoice and the place-of-supply rule need.

#### Key Entities
- **Tax details** (one per party): registration type, GSTIN, PAN, state (tax region), other tax id.

#### Workflow / Process
1. Entered on the party form. When a GSTIN is typed, the screen fills the state (first two digits) and the PAN (characters
   3–12); the server checks them again.
2. The full GSTIN / PAN / other tax id is returned only by `GET /parties/{id}/tax-details` (`parties.taxid.reveal`, audited
   `Security`, `parties.taxid.revealed`). Lists, exports and the audit log show `••••` + the last 4 characters.

#### Business Rules
- Registration type `Registered` / `Composition` / `Unregistered` / `Consumer` / `Overseas` (check). `Registered` and
  `Composition` require a GSTIN when `parties.gstin.required-for-registered` = true (default) → 400 `party.gstin_required`.
- **GSTIN:** 15 characters, upper case; pattern `^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$`; **check character**
  (mod-36 algorithm) valid → otherwise 400 `party.gstin_invalid`; first two digits must be an active GST state code in the
  tax regions of Accounting Configuration (`TaxService.GetRegions`, cached in Redis) → 400 `party.state_mismatch`. A
  GSTIN is unique per company among active parties → 409 `party.gstin_duplicate`. A branch and its head office share a
  PAN, not a GSTIN.
- **PAN:** `^[A-Z]{5}[0-9]{4}[A-Z]$`; when a GSTIN is present the PAN must equal GSTIN characters 3–12 → 400 `party.pan_mismatch`.
- **State** (tax region code) is required for every party except `Overseas`. Walk-in and `Consumer` parties may leave it
  empty, and documents then use the branch's state (`Phase4_Overview.md` §4.4).
- Tax ids are never logged and never placed in events (events carry `HasGstin` and the state code only).

#### Table Design

TableName :parties (tax columns – `Phase4_Database_Design.md` DB-1: stored on `parties`, not in a separate table, so the
active-GSTIN uniqueness can be a partial unique index)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| registration_type | `Registered` / `Composition` / `Unregistered` / `Consumer` / `Overseas` (check) | varchar(20) | Yes | `Unregistered` | |
| gstin | GST identification number (masked in lists) | varchar(15) | No | | |
| pan | Permanent account number (masked in lists) | varchar(10) | No | | |
| state_code | GST state code (tax region) – place of supply | varchar(10) | No | | tax regions (logical, Accounting Configuration) |
| other_tax_id | Any other registration (migrated 2B `tax_id` that is not a GSTIN, foreign VAT no.) | varchar(50) | No | | |

Unique partial index `ux_parties_gstin_active` (`organization_id`, `gstin`) where `active` and `gstin` is not null.

### 1.3 Addresses and contacts

#### Key Entities
- **Party address:** address type (`BILLING`, `SHIPPING`, `REGISTERED` – the Phase 1 configurable address types) + the shared
  address model (`Nexora.BuildingBlocks.Domain.Addresses.Address`, same as the 2B party addresses).
- **Contact person:** name, role, mobile, email, primary flag.

#### Workflow / Process
Edited inside the party form (replace-the-list semantics, as in 2B: `addresses[]`, `contacts[]` on create / update).

#### Business Rules
- `Registered` / `Composition` parties need one `BILLING` address. At most one address per type; at most 10 contacts; at most
  one primary contact.
- The billing address state should match the tax state; a mismatch gives a warning (`party.address_state_differs`), not a
  refusal (a branch may bill to another office).

#### Table Design

TableName :party_addresses

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| party_id | Party (cascade) | uuid | Yes | | parties |
| address_type_code | Address type (unique per party) | varchar(30) | Yes | | address types (Phase 1, logical) |
| address_id | Shared address row | uuid | Yes | | addresses |

TableName :party_contacts

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| party_id | Party (cascade) | uuid | Yes | | parties |
| name | Contact name | varchar(200) | Yes | | |
| role | Role / designation | varchar(100) | No | | |
| mobile | Mobile | varchar(20) | No | | |
| email | Email | varchar(256) | No | | |
| is_primary | Primary contact (at most one per party) | boolean | Yes | false | |
| sort_order | Order as entered | integer | Yes | | |

### 1.4 Terms and control accounts

#### Key Entities
- **Terms:** credit days, credit limit, default payment mode, early-payment discount (% within n days) – used by Sales,
  Purchasing and the supplier-payment *Early discount* column.
- **Control accounts:** several receivable accounts (customers) and payable accounts (suppliers) per party, one default per
  kind. These move unchanged from the 2B Engine party (refinement R3).

#### Workflow / Process
- On the party form, "Add receivable account" / "Add payable account" (2B behaviour). The default of each kind is required
  for the side the party has.
- The default accounts travel in `PartySnapshotV1`, so the Engine's `PartyControl` mapping role keeps working unchanged.

#### Business Rules
- Credit days 0–3650; credit limit ≥ 0 (`numeric(19,4)`, 0 = no credit allowed when `sales.credit-limit.mode` ≠ `Warn`;
  null = unlimited); early discount 0–100 % with days 1–365, both or neither.
- Default payment mode one of `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` / `Credit` (check).
- Control accounts: kind `Receivable` / `Payable`, each account at most once per kind, at most 20 per kind → 400
  `party.control_account_duplicate`; wrong control kind → 400 `party.control_account_invalid`. Accounting Configuration
  unavailable → 503 `dependency_unavailable`, nothing saved.
- Walk-in customers: credit limit fixed at 0 and payment mode never `Credit` (§1.7).

#### Table Design

TableName :party_terms

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| party_id | Primary key and party (cascade) | uuid | Yes | | parties |
| credit_days | Days to due date | integer | Yes | 0 | |
| credit_limit | Credit limit in base currency (null = unlimited) | numeric(19,4) | No | | |
| default_payment_mode | `Cash` / `Card` / `Upi` / `BankTransfer` / `Cheque` / `Credit` | varchar(20) | No | | |
| early_discount_percent | Early-payment discount % | numeric(7,4) | No | | |
| early_discount_days | Discount applies when paid within these days of the document date | integer | No | | |
| xmin | Row version | | Yes | | |

TableName :party_control_accounts

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| party_id | Party (cascade) | uuid | Yes | | parties |
| control_kind | `Receivable` / `Payable` (check) | varchar(20) | Yes | | |
| ledger_account_id | The account; unique per (party, kind) | uuid | Yes | | ledger account (logical, Accounting Configuration) |
| is_default | Default of its kind (exactly one per kind in use, partial unique index) | boolean | Yes | false | |
| sort_order | Order as entered | integer | Yes | | |

### 1.5 KYC
Identity documents of a customer, required on invoices above the KYC threshold (rule enforced by Sales in `SalesInvoices.md`;
the data lives here).

#### Key Entities
- **KYC document type** (seeded data, editable): code, name, number pattern, `store_full_number` flag.
  Seeded: `PAN` (store full), `AADHAAR` (store **last 4 digits only**), `PASSPORT`, `VOTER_ID`, `DRIVING_LICENCE` (store full).
- **Party KYC record:** party, type, number (or last 4), attachment (Document service), verified by / at.

#### Workflow / Process
1. `POST /parties/{id}/kyc` (`parties.kyc.edit`) with type, number and optional document id (uploaded through the Document
   service with owner = party KYC; `DocumentOwner.CheckAccess` implemented by Party: `parties.kyc.view` / `parties.kyc.edit`).
2. `POST /parties/{id}/kyc/{kycId}/verify` (`parties.kyc.edit`) records verifier and time (verifier ≠ creator when
   `parties.kyc.independent-verification` = true, default false).
3. `GET /parties/{id}/kyc` (`parties.kyc.view`) returns masked numbers; `GET …/kyc/{kycId}/number` reveals (audited `Security`).
4. `GET /parties/{id}/kyc/status` → `{ hasVerifiedId: bool, types[] }` – no numbers; used by Sales through `PartyLookup`.

#### Business Rules
- Number validated against the type's pattern; for types with `store_full_number` = false only the last 4 characters are
  stored (the full number is checked and discarded, never logged).
- One active record per type and party; replacing a record keeps the old one as inactive (history), never deleted.
- A walk-in customer has no KYC; invoices above the threshold need a named customer (`SalesInvoices.md`).

#### Table Design

TableName :kyc_document_types

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| code | Type code (unique) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| number_pattern | Validation regular expression | varchar(200) | Yes | | |
| store_full_number | Store the full number (false = last 4 only) | boolean | Yes | true | |
| active | Selectable | boolean | Yes | true | |

TableName :party_kyc

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| party_id | Party | uuid | Yes | | parties |
| kyc_type_id | Document type | uuid | Yes | | kyc_document_types |
| number | Full number or last 4 characters (masked in answers) | varchar(50) | Yes | | |
| document_id | Copy in the Document service | uuid | No | | documents (logical) |
| verified_by / verified_at | Verification | uuid / timestamptz | No | | |
| active | Current record of its type | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

### 1.6 Branch restriction (optional)
A party may be limited to branches (for example a karigar who works for one showroom only).

#### Business Rules
- No rows = visible in every branch. With rows, users see and use the party only when one of their data-scope units is listed
  (filter applied in `PartyLookup` and lists). Walk-in customers of a branch are implicitly restricted to that branch.

#### Table Design

TableName :party_branch_access

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| party_id | Party (cascade) | uuid | Yes | | parties |
| unit_id | Branch / unit | uuid | Yes | | organization units (logical) |

Primary key (`party_id`, `unit_id`).

### 1.7 Walk-in customers (P4-Q16)
The default customer of a counter sale (*"Walk-in Customer · Retail"* on the client invoice screen).

#### Workflow / Process
1. `POST /parties/walk-in` (`parties.customer.create`) with an optional branch and the receivable account. Party creates
   `WALKIN` (company-wide) or `WALKIN-{BRANCH}` with name *Walk-in Customer*, category `RETAIL`, registration type `Consumer`,
   `is_walk_in` = true. The *Customers* screen shows "Create walk-in customer" when none exists.
2. Sales picks the walk-in customer of the invoice's branch, otherwise the company-wide one, otherwise refuses with
   `party.walkin_missing` and points to this screen (`SalesInvoices.md`).

#### Business Rules
- At most one walk-in per company + branch (null branch = company-wide) – partial unique index.
- A walk-in customer cannot be deactivated, cannot have credit, KYC or a GSTIN, and cannot be used on sales orders. Name,
  category and receivable account may be edited.
- The customer's name and mobile for a walk-in sale are captured on the invoice, not on the party.

### 1.8 Migration of the Phase 2B parties and the Engine projection (P4-Q1, R1)
Existing customers and suppliers move from the Engine to the Party service with their ids, so journals, open items, allocations
and Reporting stay valid.

#### Workflow / Process
1. **Engine export (new gRPC):** `PartyMigration.Export(organizationId, pageToken)` on the Engine (service token, permission
   `accounts.party.migrate`, client `nexora-party` only). It returns full 2B parties: id, code, name, type, category, tax id,
   email, phone, credit days, addresses, control accounts, active. (The existing `LedgerFeed.GetParties` returns only id,
   type, code, name, category and active, which is not enough.)
2. **Party import job** (runs at start-up and on demand through `POST /api/v1/parties/migration/run`, permission
   `parties.migration.run`, audited). Per company that has not completed migration (`party_migrations` row):
   a. pages the export and upserts each party **with the same id**. 2B `party_type` → `party_type`; suppliers get
      supplier type `Trade` (editable later); `tax_id` matching the GSTIN pattern and check character → `gstin` (+ state
      code, PAN derived), otherwise → `other_tax_id`; phone → mobile; credit days → terms; addresses and control accounts
      copied;
   b. records counts and a checksum (ids + codes + control accounts) and compares them with the export;
   c. marks the company **Migrated** and publishes `PartySnapshotV1` for every imported party (the Engine projection
      confirms them).
3. **Switch:** once a company is Migrated, the Engine's 2B party write endpoints answer **410 `party.moved`** for it (they
   read the Engine's `party_master_mode` per company, set by the Engine when it receives the first `PartySnapshotV1`
   carrying `MigrationCompleted` = true). The Engine stops publishing `PartyCreatedV1 / UpdatedV1 / StatusChangedV1`; Party
   publishes them from now on, so Reporting changes nothing.
4. **Engine projection:** a consumer of `PartySnapshotV1` upserts the Engine's `parties` and `party_control_accounts` when the
   event's `Version` is higher than the stored one (out-of-order and duplicate safe). Tax ids are not projected (the Engine
   no longer needs them). Unknown parties referenced by an accounting event before their snapshot arrives → posting exception
   `party.unknown`, reprocessed automatically when the snapshot arrives (existing reprocess-on-event rule).
5. **Verification:** `GET /api/v1/parties/migration/status` (`parties.migration.run`) lists per company: state, counts,
   checksum match, last run. Mismatch → state `Failed` with differences; the 2B endpoints stay active (no switch) until a
   rerun succeeds.

#### Business Rules
- The import is **idempotent**: rerunning upserts by id and changes nothing when the data is equal.
- No party is deleted in either service. The Engine keeps its `parties` table (now a projection) because journal lines and
  open items reference it.
- New companies created after C1 are Migrated from the start (nothing to import).
- The export carries tax ids, so the export call and the import are audited (`Security`, counts only, no values).

#### Table Design

TableName :party_migrations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Primary key – company | uuid | Yes | | |
| state | `Pending` / `Running` / `Migrated` / `Failed` (check) | varchar(20) | Yes | `Pending` | |
| imported_count | Parties imported | integer | Yes | 0 | |
| source_count | Parties in the Engine export | integer | Yes | 0 | |
| checksum_matches | Checksums equal | boolean | Yes | false | |
| differences | Mismatch details (JSON) | jsonb | No | | |
| started_at / completed_at | Run times | timestamptz | No | | |
| started_by | User or `SystemActor` | uuid | No | | |

Engine (changed) – TableName :parties (projection)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| snapshot_version | Highest applied `PartySnapshotV1.Version` | bigint | Yes | 0 | |
| supplier_type | Projected for mapping dimensions | varchar(20) | No | | |
| tax_id | **Dropped after migration** (kept nullable until every company is Migrated, then removed in a later migration) | varchar(50) | No | | |

Engine (new) – TableName :party_master_modes

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Primary key – company | uuid | Yes | | |
| mode | `Engine` (2B) / `PartyService` | varchar(20) | Yes | `Engine` | |
| switched_at | When the mode changed | timestamptz | No | | |

### 1.9 `PartyLookup` gRPC and events

#### Workflow / Process
- `PartyLookup.Get(organizationId, partyId)`, `GetMany(ids)`, `Search(organizationId, q, kind, supplierType, unitId, take)` –
  user token (view permission of the type, data scope applied) or service token (`parties.party.lookup`). The answer contains
  id, code, display name, type, supplier type, category, active, is_walk_in, registration type, **state code**, has GSTIN,
  GSTIN (only for service tokens and users with `parties.taxid.reveal`, used for invoice printing at posting), default
  control accounts, terms, KYC status, billing address.
- `PartySnapshotV1(PartyId, OrganizationId, Version, Code, Name, DisplayName, PartyType, SupplierType, Category, IsWalkIn,
  WalkInUnitId, RegistrationType, StateCode, HasGstin, CreditDays, CreditLimit, ReceivableAccountIds[], PayableAccountIds[],
  DefaultReceivableAccountId, DefaultPayableAccountId, BranchUnitIds[], Active, MigrationCompleted)` – no tax id values.

#### Business Rules
- Sales / Purchasing refuse an inactive party (`party.inactive`) and a party outside the user's data scope (`party.not_found`
  – never revealing that it exists).
- Party unavailable → callers answer 503 `dependency_unavailable` and save nothing (D4).

### 1.10 Screens (App)

| Route | Screen | Highlights |
|---|---|---|
| `/masters/customers` | Customers | List (code, name, category, state, GSTIN masked, mobile, outstanding, active); drawer form with tabs **Details · Tax · Addresses & contacts · Terms & accounts · KYC**; "Create walk-in customer" action; ledger and open items tabs (read from the Engine, as in 2B) |
| `/masters/suppliers` | Suppliers and karigars | Same layout; supplier type filter with a *Karigars* quick filter; money balance (and, from C7, metal balance) |
| `/masters/party-migration` | Party migration (administration) | Per company state, counts, checksum, rerun |
| `/accounts/parties` (removed) | – | Menu item removed; route redirects to `/masters/customers` |

GSTIN input fills state and PAN as the user types; tax-id reveal button with permission; help content per screen.

### 1.11 Permissions and settings

| Key | Purpose |
|---|---|
| `parties.customer.view|create|edit|deactivate|export` | Customers |
| `parties.supplier.view|create|edit|deactivate|export` | Suppliers and karigars |
| `parties.taxid.reveal` | Full GSTIN / PAN / other tax id (audited) |
| `parties.kyc.view|edit` | KYC records and copies |
| `parties.migration.run` | Migration run / status |
| `parties.party.lookup` | Service-token only (`nexora-sales`, `nexora-purchasing`, `nexora-reporting`) |
| Engine `accounts.party.migrate` | Service-token only (`nexora-party`) |

Settings (Configuration catalogue): `parties.code.mode` (`Auto`), `numbering.party.customer.format` (`C-{SEQ:5}`),
`numbering.party.supplier.format` (`S-{SEQ:5}`), `parties.gstin.required-for-registered` (true),
`parties.kyc.independent-verification` (false). Service client `nexora-party`: `accounts.coa.view` (AccountLookup),
`accounts.party.migrate`, `accounts.tax.view` (tax regions).

### 1.12 Acceptance criteria (`PartyMaster.Tests.ps1`)

| Id | Criterion |
|---|---|
| PM-01 | Create customer / supplier / both with tax details, addresses, contacts, terms, control accounts; `PartySnapshotV1` reaches the Engine projection |
| PM-02 | GSTIN with a wrong check character, a state code not in the tax regions, or a PAN mismatch is refused with the documented codes |
| PM-03 | Duplicate code (ignoring case) and duplicate active GSTIN are refused (409) |
| PM-04 | Control account of the wrong kind refused; Accounting Configuration down → 503, nothing saved |
| PM-05 | Code of a used party cannot change; type change refused while the removed side is in use |
| PM-06 | Walk-in: one per company / branch; cannot be deactivated or given credit, KYC or GSTIN |
| PM-07 | KYC: pattern validation; Aadhaar stores last 4 only; reveal audited; independent verification setting |
| PM-08 | Lists and exports mask GSTIN / PAN; reveal needs `parties.taxid.reveal` and is audited |
| PM-09 | Branch restriction hides a party from users outside the branch (lookup and list) |
| PM-10 | Migration imports every 2B party with the same id; checksum matches; rerun changes nothing; 2B write endpoints answer 410 afterwards; 2B / 3 suites (open items, allocations, ageing, party statement) still pass (X11) |
| PM-11 | Out-of-order / duplicate `PartySnapshotV1` never lowers the projection's version |
| PM-12 | Every endpoint enforces its permission (403 audited); Party outage → Sales / Purchasing lookups 503 (outage test) |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- The migration touches existing Engine code and data: take the snapshot first, and keep the 2B endpoints active until a company's migration is verified
- Never log or put tax ids or KYC numbers in events, logs or audit values
