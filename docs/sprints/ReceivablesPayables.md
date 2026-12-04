This file defines **Receivables and Payables (party sub-ledger)** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoints | 2B – C1 (parties, control-account rule, open items, party ledger, verify), C3 (screens), C5 (allocations and advances) |
| Service | Accounting Engine (`engine` schema); Accounting Configuration (`AccountLookup` additive fields); App |
| Depends on | `Phase2B_Overview.md` §4, `JournalManagement.md`, `PostingEngine.md`, `ChartOfAccounts.md` (control kinds) |
| Decisions | P2B-Q1 (lightweight parties in the Engine), P2B-Q3 (party required on control accounts), P2B-Q4 (what an invoice is), P2B-Q5 (allocation rules) |

---

## 1. Receivables and Payables

### 1.1 Parties (customers and suppliers)
A party is a customer, a supplier or both, of one company. It is deliberately small: enough to keep open items and a
party ledger until the Phase 4 Customer / Supplier masters exist, which will import parties through the party events.

#### Key Entities
- **Party**: code, name, type (`Customer` / `Supplier` / `Both`), category (free code used by mapping dimensions), tax id
  (sensitive), contact (email, phone), address (reusable address value object of Phase 1), credit days, receivable
  control accounts (customers), payable control accounts (suppliers), active.
- **Party control account** (next_step.md 2026-11-25): a party may hold **several** receivable and payable accounts
  (up to 20 per kind), maintained like addresses ("Add receivable account" / "Add payable account"). One per kind is
  the **default**; it stays on the party row (`receivable_account_id` / `payable_account_id`), so automatic postings
  (`PartyControl`), events and reports are unchanged, and receipt / payment vouchers fill it in.

#### Workflow / Process
1. `POST /api/v1/accounts/parties` (`accounts.party.create`) with the fields above; the Engine checks the control
   accounts through `AccountLookup.GetAccounts` (exists, active, posting allowed, `control_kind` Receivable for the
   receivable accounts / Payable for the payable accounts). `receivableAccountId` / `payableAccountId` are the defaults;
   `receivableAccountIds` / `payableAccountIds` list every assigned account (optional – omitted lists keep the default
   only, the old request shape; a default missing from its list is added first). Answers and the `/form/parties`
   options return both the default and the list (default first).
2. `PUT /parties/{id}` (`accounts.party.edit`, row version) changes any field except the code once the party is used
   (has a journal line or open item → 409 `party.code_locked`).
3. `POST /parties/{id}/deactivate|reactivate` (`accounts.party.deactivate`). A deactivated party cannot be chosen on new
   lines; existing open items stay and can still be allocated.
4. Each change publishes `PartyCreatedV1` / `PartyUpdatedV1` / `PartyStatusChangedV1` and an audit record
   (`MasterData`, `accounts.party.created|updated|status-changed`, previous / new values; tax id masked).

#### Business Rules
- Code: Phase 2A code rules (letters, digits, `.`, `-`, `_`, max 30, unique per company ignoring case).
- Type `Customer` needs a receivable account; `Supplier` a payable account; `Both` both. An account of the wrong kind →
  400 `party.control_account_invalid`.
- Each account at most once per kind and party, at most 20 per kind → 400 `party.control_account_duplicate`. Changing
  the type drops the accounts of the kind no longer used.
- Parties are company-level (not branch-scoped); every user of the company with `accounts.party.view` sees them.
- No delete – deactivate only. A party with open (unsettled) items may still be deactivated (warning in the response).
- Tax id and contact data are personal / business data: masked in lists and exports (Overview §4.7); never logged.
- Credit days default the due date of invoice open items (document date + credit days) when the line has none.

#### Table Design

TableName :parties

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| code | Party code (as typed, unique ignoring case) | varchar(30) | Yes | | |
| name | Display name | varchar(200) | Yes | | |
| party_type | `Customer` / `Supplier` / `Both` | varchar(20) | Yes | | |
| category | Category code (mapping dimension) | varchar(30) | No | | |
| tax_id | Tax registration (GSTIN, VAT no.) – masked in lists | varchar(50) | No | | |
| email, phone | Contact | varchar(256), varchar(30) | No | | |
| address | Postal address (Phase 1 reusable address columns) | owned columns | No | | |
| credit_days | Default days to due date | integer | Yes | 0 | |
| receivable_account_id | Receivable control account (customers) | uuid | No | | ledger account (logical) |
| payable_account_id | Payable control account (suppliers) | uuid | No | | ledger account (logical) |
| active | Selectable on new lines | boolean | Yes | true | |
| + audit, xmin | | | | | |

`receivable_account_id` / `payable_account_id` hold the **default** account of each kind (next_step.md 2026-11-25).

TableName :party_control_accounts (next_step.md 2026-11-25; back-filled from the party row; runtime grants incl. DELETE)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| party_id | Party (cascade) | uuid | Yes | | parties |
| control_kind | `Receivable` / `Payable` (check) | varchar(20) | Yes | | |
| ledger_account_id | The account; unique per (party, kind) | uuid | Yes | | ledger account (logical) |
| sort_order | Order as entered | integer | Yes | | |

### 1.2 Control-account rule on journal and voucher lines
Receivable / Payable control accounts are the sub-ledger's totals: every amount on them must belong to a party (P2B-Q3).

#### Key Entities
- **Journal line** (changed): gains `party_id`, `document_ref` (invoice or document number), `document_date`, `due_date`.

#### Workflow / Process
1. On save and submit of any journal type with user lines (General, Receipt, Payment, Opening) the Engine reads the
   accounts through `AccountLookup` (as today) and checks each line:
   - account `control_kind` = `Receivable` → `party_id` required, party active, type `Customer` / `Both`;
   - `Payable` → party type `Supplier` / `Both`;
   - any other account → `party_id` must be empty (400 `journal.party_not_allowed`).
2. Missing party: setting `accounts.control-account.manual-lines` = `Block` → 400 `journal.party_required` (line
   numbers listed); `Warn` → accepted, warning `journal.party_missing` in the submit answer (like the 2A control-account
   warning).
3. The line's account must be one of the party's control accounts? **No** – any Receivable / Payable account of the
   matching kind is accepted (e.g. a separate "Customer advances" receivable account); the party's own accounts are the
   defaults the form fills in.

#### Business Rules
- The rule is checked again inside the posting transaction for every type (an auto-posted journal whose party line is
  invalid becomes a posting exception `party.unknown` / `party.inactive`, AccountingEventMapping §1.5).
- `document_ref` max 50, `due_date ≥ document_date`; both optional; `document_date` defaults to the journal date.

#### Table Design

TableName :journal_lines (changed)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| party_id | Party of a control-account line | uuid | No | | parties |
| document_ref | Invoice / document number of the open item | varchar(50) | No | | |
| document_date | Document date (defaults to the journal date) | date | No | | |
| due_date | Due date (defaults to document date + credit days) | date | No | | |
| is_generated | Line created by the Engine (voucher bank line, opening difference) – not editable | boolean | Yes | false | |

### 1.3 Open items
An open item is one posted party amount still waiting to be settled. Open items are written **in the posting
transaction** for every party line, so the sub-ledger can never drift from the control accounts.

#### Key Entities
- **Open item**: party, account, branch, source journal / line, document ref / date, due date, side (`Dr` / `Cr`),
  original amount, open amount, kind, status.

#### Workflow / Process
1. Posting (manual or automatic) creates one open item per party line, with the line's base amount:

| Party / side of the line | Journal type | Kind |
|---|---|---|
| Customer debit, Supplier credit | General, Auto (invoice events) | `Invoice` |
| Customer credit, Supplier debit | General, Auto (credit events) | `CreditNote` |
| Customer credit (Receipt), Supplier debit (Payment), advance events | Receipt, Payment, Auto | `Advance` (open amount = amount not allocated at posting, §1.4) |
| Any party line | Opening | `Opening` |

   A reversal journal does **not** create open items: the reversed journal's open items move to status `Reversed`
   with open amount 0 in the reversal transaction (allowed only without active allocations, Overview §4.3).
2. `GET /api/v1/accounts/parties/{id}/open-items?status=&side=` lists them (oldest due first).
3. `GET /api/v1/accounts/open-items?partyId=&status=&dueBefore=` lists across parties (screen and allocation panel).

#### Business Rules
- `open_amount` changes only through allocations, their reversals, and the reversal of the source journal; never by
  edit. `0 ≤ open_amount ≤ original_amount`.
- Status: `Open` (open = original), `PartlyAllocated` (0 < open < original), `Settled` (open = 0), `Reversed`.
- Open items are branch-scoped like journals (`IUnitScoped`): a branch user sees open items of their branches.
- **Integrity (exit X5):** for every company, control account and party, Σ open amount (Dr) − Σ open amount (Cr) of the
  items not `Reversed` = the GL balance (base debit − base credit) of that party's posted lines on the account. An
  allocation lowers a Dr and a Cr item by the same amount, so the net never changes; a reversal sets the reversed
  journal's items to 0 while its GL effect is cancelled by the reversal journal.

#### Table Design

TableName :open_items

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| organization_unit_id | Branch of the line (or the company id) | uuid | Yes | | |
| party_id | Party | uuid | Yes | | parties |
| ledger_account_id | Control account | uuid | Yes | | ledger account (logical) |
| journal_id, journal_line_id | Source posting | uuid | Yes | | journals, journal_lines |
| journal_number | Accounting number of the source | varchar(50) | Yes | | |
| kind | `Invoice` / `CreditNote` / `Advance` / `Opening` | varchar(20) | Yes | | |
| side | `Dr` / `Cr` | varchar(2) | Yes | | |
| document_ref | Document number | varchar(50) | No | | |
| document_date | Document date | date | Yes | | |
| due_date | Due date | date | Yes | | |
| original_amount | Base amount of the line | numeric(19,4) | Yes | | |
| open_amount | Amount still open | numeric(19,4) | Yes | | |
| status | `Open` / `PartlyAllocated` / `Settled` / `Reversed` | varchar(20) | Yes | Open | |
| created_at, created_by, xmin | Creation pair, row version (allocations update `open_amount`) | | | | |

### 1.4 Allocations and advances (C5)
Allocation matches a debit open item with a credit open item of the same party and account (P2B-Q5). It is a
sub-ledger operation: both sides are already in the GL, so **GL never changes**.

#### Key Entities
- **Allocation**: party, debit open item, credit open item, amount, allocated by / at, reversed by / at and reason.
- **Voucher allocation** (proposal): on a draft Receipt / Payment voucher, the open items the user wants to settle;
  applied at posting.

#### Workflow / Process
1. `GET /api/v1/accounts/allocations/suggest?partyId=&creditOpenItemId=` (`accounts.allocation.manage`) proposes
   allocations **oldest due date first** (then document date, then journal number) until the credit item is used up.
   The setting `accounts.allocation.auto-suggest` pre-fills the voucher panel with this suggestion.
2. `POST /api/v1/accounts/allocations { partyId, items: [{ debitOpenItemId, creditOpenItemId, amount }] }`
   (`accounts.allocation.manage`, max `Allocations:MaxPerRequest`) applies all items in one transaction: each pair must
   belong to the same party and account, one Dr and one Cr side, both not `Reversed`; amount > 0 and ≤ both open
   amounts (locked `FOR UPDATE` in id order to avoid deadlocks); open amounts and statuses updated; audit
   `accounts.allocation.created` (Transaction) with the pairs.
3. `POST /allocations/{id}/reverse { reason }` restores both open amounts; the allocation row keeps `reversed_*`
   (never deleted); audit `accounts.allocation.reversed`.
4. Receipt / Payment vouchers: the entry drawer shows the party's open items (opposite side); the user ticks items and
   amounts (or accepts the suggestion); stored in `voucher_allocations` while draft. At posting the voucher's party
   credit (receipt) / debit (payment) line creates an `Advance` open item and the proposals are applied as allocations
   in the posting transaction; the remainder stays open as the **advance** (P2B-Q5). If a proposal exceeds the current
   open amount at posting → 409 `allocation.exceeds_open`, nothing is posted.

#### Business Rules
- Allocation dates are the allocation timestamp; ageing (Phase 3) uses due dates and allocation timestamps.
- Allocations never cross companies, parties or control accounts; Customer and Supplier sides of a `Both` party are
  never netted against each other (different accounts).
- Allocations are company-wide for users with access to both items' branches; otherwise 403 `data_scope.denied`.

#### Table Design

TableName :allocations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| party_id | Party | uuid | Yes | | parties |
| debit_open_item_id | Dr side | uuid | Yes | | open_items |
| credit_open_item_id | Cr side | uuid | Yes | | open_items |
| amount | Allocated amount | numeric(19,4) | Yes | | |
| source | `Manual` / `Voucher` (applied at posting) | varchar(20) | Yes | Manual | |
| journal_id | Voucher that applied it (source Voucher) | uuid | No | | journals |
| reversed_at, reversed_by, reverse_reason | Reversal (row kept) | timestamptz, varchar(100), varchar(500) | No | | |
| + audit | | | | | |

TableName :voucher_allocations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| journal_id | Draft voucher | uuid | Yes | | journals |
| open_item_id | Item to settle | uuid | Yes | | open_items |
| amount | Proposed amount | numeric(19,4) | Yes | | |

### 1.5 Party ledger and verification
#### Workflow / Process
1. `GET /api/v1/accounts/parties/{id}/ledger?from=&to=&accountId=` (`accounts.party.view`): opening balance at `from`,
   posted party lines in date / number order with running balance, closing balance; drill-down to the journal.
2. `GET /parties/export` (`accounts.party.export`): list export (masked tax id unless also `accounts.party.edit`).
3. `GET /api/v1/accounts/open-items/verify?accountId=` (`accounts.party.view`): per control account, GL balance, Σ party
   balances from open items, unassigned amount (lines without party under `Warn`), difference (must be 0).

#### Business Rules
- The ledger reads `gl_entries` joined to `journal_lines.party_id` (posted only); data scopes apply.

### 1.6 User interface (C3, C5)
#### Workflow / Process
- `/accounts/parties` **Customers and suppliers**: `DataTable` (code, name, type, category, receivable / payable
  balance, open items, status), filters by type / category / status, export; drawer form (masked tax id with "show"
  for editors); tabs in the drawer: **Ledger** (period filter, running balance), **Open items** (with allocations and
  a **Allocate** action opening the allocation dialog with "Suggest oldest first"), **Allocations** (reverse with
  reason).
- Journal and voucher line grids gain a **Party** column (shown for control accounts, searchable select of active
  parties of the matching type), document ref and due date.
- Help content `partiesHelp.ts`.

## 2. Acceptance criteria
- A party with a receivable account of kind Payable → 400 `party.control_account_invalid`; codes unique ignoring case.
- With `Block`, a journal line on a Receivable account without party is refused (400 `journal.party_required`); with
  `Warn` it posts with a warning and appears as unassigned in verify.
- Posting a customer invoice line creates one `Invoice` open item; posting a receipt with a 60 % allocation leaves a
  40 % `Advance`; GL rows and balances are unchanged by allocations and their reversals (X5).
- Over-allocation and cross-party allocation → 400 / 409; reversal restores open amounts and keeps the row.
- Reversing a journal with active allocations → 409 `journal.allocated`; without allocations its open items become
  `Reversed`.
- Verify shows difference 0 for every control account after the test postings (X5); party ledger running balance
  equals the open-item balance.
- Every party change, allocation and reversal is audited; a branch user sees only open items of their branches.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never write or update GL rows from allocation, verification or party code
