This file defines **Cash and Bank** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoints | 2B – C2 (bank and cash accounts API, §1.1–§1.2 – vouchers need them), C3 (Bank and cash accounts screen), C4 (bank reconciliation API and screen) |
| Service | Accounting Engine; Accounting Configuration (`AccountLookup` for control kinds); App |
| Depends on | `Phase2B_Overview.md` §4, §4.7 (sensitive data), `PostingEngine.md` (GL rows, balances), `VoucherManagement.md` |
| Decisions | P2B-Q15 (manual statement input) |

---

## 1. Cash and Bank

### 1.1 Bank and cash accounts
A bank / cash account describes one Bank or Cash control ledger account: where the money is held and the bank details
printed on vouchers. Vouchers choose a bank / cash account; the GL uses its ledger account.

#### Key Entities
- **Bank account**: kind (`Bank` / `Cash`), ledger account (control kind `Bank` resp. `Cash`), name, bank name, branch
  name, account number (sensitive), IFSC / SWIFT / routing code, currency (base currency in 2B), active.

#### Workflow / Process
1. `POST /api/v1/accounts/bank-accounts` (`accounts.bank.configure`): the Engine checks the ledger account through
   `AccountLookup` (active, posting allowed, `control_kind` = the kind) and that no other bank account uses it.
2. `PUT /bank-accounts/{id}` (row version), `POST /…/{id}/deactivate|reactivate` (`accounts.bank.configure`).
3. `GET /bank-accounts` (`accounts.bank.view`): list with book balance (from `account_balances` of the ledger account,
   all branches of the caller's scope); `GET /bank-accounts/{id}` shows the full account number only with
   `accounts.bank.configure`.
4. Audit `MasterData` `accounts.bank-account.created|updated|status-changed` (account number masked).

#### Business Rules
- One bank account per ledger account (`ux_bank_accounts_ledger_account`); the ledger account cannot change after the
  bank account is used on a voucher (409 `bank_account.in_use`).
- A deactivated bank account cannot be chosen on new vouchers; posted history stays.
- Bank accounts are company-level; vouchers and reconciliations carry the branch.
- Account number: max 34 (IBAN length), stored as entered, masked `••••` + last 4 everywhere except the detail
  endpoint for `accounts.bank.configure`; never logged.

#### Table Design

TableName :bank_accounts

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| kind | `Bank` / `Cash` | varchar(10) | Yes | | |
| ledger_account_id | Bank / Cash control ledger account (unique) | uuid | Yes | | ledger account (logical) |
| name | Display name ("HDFC current a/c", "Petty cash HO") | varchar(200) | Yes | | |
| bank_name | Bank | varchar(200) | No | | |
| branch_name | Bank branch | varchar(200) | No | | |
| account_number | Account number (sensitive) | varchar(34) | No | | |
| routing_code | IFSC / SWIFT / sort code | varchar(20) | No | | |
| currency_code | Currency (base currency in 2B) | char(3) | Yes | | |
| active | Selectable on new vouchers | boolean | Yes | true | |
| + audit, xmin | | | | | |

### 1.2 Book balance and GL rows of a bank account
#### Workflow / Process
1. `GET /bank-accounts/{id}/transactions?from=&to=&cleared=` (`accounts.bank.view`): GL rows of the ledger account in
   date order with cleared status and running balance (reads `gl_entries`, `bank_reconciliation_items`).

#### Business Rules
- Book balance as of a date = Σ (base debit − base credit) of the ledger account's GL rows dated ≤ that date (all
  branches the caller may see; reconciliation itself needs company-level scope, §1.3).

### 1.3 Bank reconciliation (P2B-Q15)
The user compares the bank statement with the books: ticks the GL rows that appear on the statement (cleared), and the
reconciliation completes when the books and the statement agree.

#### Key Entities
- **Bank reconciliation**: bank account, statement date, statement closing balance, status (`Draft` / `Completed`).
- **Reconciliation item**: a cleared GL row (with the date it cleared on the statement) or a statement-only line (date,
  description, amount) noted for follow-up (bank charges not yet booked).

#### Workflow / Process
1. `POST /api/v1/accounts/bank-reconciliations { bankAccountId, statementDate, statementBalance }`
   (`accounts.bank.reconcile`) starts a Draft; only one Draft per bank account (409 `reconciliation.draft_exists`);
   the statement date must be after the last Completed one (409 `reconciliation.date_not_after_last`).
2. `GET /bank-reconciliations/{id}` returns: book balance at the statement date, the GL rows of the ledger account
   dated ≤ statement date that are not cleared in an earlier Completed reconciliation, which of them are ticked here,
   statement-only lines, and the live difference.
3. `PUT /bank-reconciliations/{id}/items { cleared: [{ glEntryId, clearedDate }], statementLines: [{ date, description,
   amount }], statementBalance, rowVersion }` replaces the selection while Draft.
4. `POST /bank-reconciliations/{id}/complete` (`accounts.bank.reconcile`): allowed only when
   **book balance − Σ uncleared GL rows (debit − credit) = statement balance** (exit X7); otherwise 409
   `reconciliation.difference` with the difference. Statement-only lines are informational: they must be booked by a
   voucher and cleared in a later reconciliation before they affect the books. Completed reconciliations are read-only.
5. `POST /bank-reconciliations/{id}/cancel` deletes a Draft (its items too). A Completed reconciliation can be
   **re-opened** only if it is the latest one (`POST /…/reopen`, reason, `accounts.bank.reconcile`) – needed to fix a
   wrong tick; audited.
6. Audit `Transaction`: `accounts.bank-reconciliation.started|completed|reopened|cancelled` (statement balance,
   cleared count and amount).

#### Business Rules
- A GL row is cleared at most once across all non-cancelled reconciliations (`ux_bank_reconciliation_items_gl_entry`);
  only rows of the bank account's ledger account dated ≤ statement date may be ticked (400
  `reconciliation.row_invalid`).
- Reconciliation needs company-level data scope (it sees rows of every branch); a branch-scoped user → 403.
- GL rows stay immutable – clearing lives only in `bank_reconciliation_items`.

#### Table Design

TableName :bank_reconciliations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations |
| bank_account_id | Account reconciled | uuid | Yes | | bank_accounts |
| statement_date | Statement closing date | date | Yes | | |
| statement_balance | Statement closing balance | numeric(19,4) | Yes | | |
| book_balance | Book balance at completion (frozen) | numeric(19,4) | No | | |
| uncleared_total | Σ uncleared at completion (frozen) | numeric(19,4) | No | | |
| status | `Draft` / `Completed` | varchar(20) | Yes | Draft | |
| completed_at, completed_by | Completion | timestamptz, varchar(100) | No | | |
| + audit, xmin | | | | | |

TableName :bank_reconciliation_items

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| reconciliation_id | Reconciliation | uuid | Yes | | bank_reconciliations |
| item_kind | `Cleared` (GL row) / `StatementLine` | varchar(20) | Yes | | |
| gl_entry_id | Cleared GL row | uuid | No | | gl_entries |
| cleared_date | Date on the statement | date | No | | |
| statement_date, description, amount | Statement-only line | date, varchar(200), numeric(19,4) | No | | |

### 1.4 User interface (C4)
#### Workflow / Process
- `/accounts/bank-accounts` **Bank and cash accounts**: `DataTable` (name, kind, bank, masked number, ledger account,
  book balance, status), drawer form (ledger account picker limited to Bank / Cash control accounts without a bank
  account), **Transactions** tab with cleared marks.
- `/accounts/bank-reconciliation` **Bank reconciliation**: choose account → list of reconciliations (date, statement
  balance, status) → reconciliation workspace: statement date / balance, table of uncleared GL rows with checkboxes
  (`DataTable` `selection`) and cleared date, statement-only lines, a live summary (book balance, uncleared, adjusted
  balance, statement balance, **difference** in red until 0), Save, **Complete** (enabled at difference 0), Re-open
  (latest only).
- Help content `bankAccountsHelp.ts`, `bankReconciliationHelp.ts`.

## 2. Acceptance criteria
- A bank account on a non-Bank ledger account → 400; a second bank account on the same ledger account → 409.
- Lists and exports show the account number masked; the detail shows it only with `accounts.bank.configure`; the audit
  record contains the masked value only.
- A reconciliation with a non-zero difference cannot complete; after ticking the right rows it completes and
  book balance − uncleared = statement balance (X7); the same GL row cannot be cleared twice.
- A branch-scoped user cannot open a reconciliation; every start / complete / re-open is audited (X9, X10).

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never log or export full bank account numbers outside the rules in Phase2B_Overview §4.7
