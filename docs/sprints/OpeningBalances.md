This file defines **Opening Balances** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 2B – C6 (opening balances API and screen) |
| Service | Accounting Engine; Accounting Configuration (Opening Balance Difference flag); Workflow (`accounts.opening`); App |
| Depends on | `Phase2B_Overview.md` §4, `JournalManagement.md`, `PostingEngine.md`, `ReceivablesPayables.md` §1.2–§1.3, `CashAndBank.md` §1.1 |
| Decisions | P2B-Q6 (one opening journal per company, difference to a flagged account) |

---

## 1. Opening Balances

### 1.1 Opening Balance Difference account
The cut-over rarely balances on the first try. The difference is posted to one flagged account so the opening journal
always balances and the open difference stays visible until someone clears it.

#### Key Entities
- **Ledger account** (Accounting Configuration, changed): flag `is_opening_difference`.

#### Workflow / Process
1. The account form (Chart of accounts) gains a switch **Opening balance difference** (`accounts.coa.edit`); only an
   active, posting-allowed **Equity** (or Liability) account without control kind may carry it; one per company
   (`ux_ledger_accounts_opening_difference`).
2. `AccountLookup.GetAccounts` / `GetChart` return the flag (additive proto field); the Engine finds the account through
   `AccountLookup.GetFlaggedAccounts(org)` (new method, also used for Retained Earnings).

#### Business Rules
- The flag cannot be removed while the account has a balance (409 `coa.flag_in_use`).
- Trial balance and the opening screen highlight the flagged account while its balance is not zero.

#### Table Design

TableName :ledger_accounts (changed, Accounting Configuration)

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| is_opening_difference | Receives the opening-balance difference (one per company) | boolean | Yes | false | |
| is_retained_earnings | Receives the year-end result (one per company; `YearEndClosing.md`) | boolean | Yes | false | |

### 1.2 Opening journal
#### Key Entities
- **Opening journal**: a `journals` row of type `Opening`, dated on the first day of the company's **first** financial
  year, with lines for balance-sheet accounts, party detail lines and bank lines.

#### Workflow / Process
1. `GET /api/v1/accounts/opening-balances` (`accounts.opening.view`): the company's opening journal (Draft or later)
   or an empty template with the date (first day of the earliest financial year) and the first-year period status.
2. `PUT /opening-balances { organizationUnitId?, narration, lines[], rowVersion? }` (`accounts.opening.edit`) creates or
   replaces the Draft: each line has account, branch, debit or credit, description; party lines (Receivable / Payable
   accounts) carry party, document ref, document date and due date (one line per open invoice / advance); lines on
   Bank / Cash accounts are allowed (the bank account follows from the ledger account).
3. `POST /opening-balances/finalise` (`accounts.opening.finalise`): the Engine reads the flagged account; if Σ debit ≠
   Σ credit it adds (or replaces) one generated line on that account for the difference (`is_generated`), then submits
   the journal (normal Phase 2A submit: `ApprovalRequestedV1` with transaction type `accounts.opening`). No flagged
   account and a difference → 409 `opening.difference_account_missing`.
4. After approval the journal is posted with `/journals/{id}/post` (or the Post button on the screen;
   `accounts.journal.post`) and receives the next number of the `Opening` sequence (`OB-…`).
5. Corrections after posting: reverse the opening journal (Phase 2A reverse) and enter a new one, or post ordinary
   journals dated in the first year.

#### Business Rules
- One opening journal per company that is not `Cancelled` / `Rejected` / `Reversed`
  (`ux_journals_opening_per_company`); a second one → 409 `opening.exists`.
- Date fixed to the first day of the earliest financial year; that period must be Open at submit and posting.
- Only balance-sheet accounts (`ASSET`, `LIABILITY`, `EQUITY` from `AccountLookup`) → income / expense lines 400
  `opening.pl_account_not_allowed`.
- Party lines create open items of kind `Opening` at posting (`ReceivablesPayables.md` §1.3); the control-account rule
  applies (with `Block`, a Receivable line without party is refused).
- `Journals:MaxLines` applies to opening journals with the larger limit `Opening:MaxLines` (2000) – cut-overs list
  every open invoice.
- Audit: `Transaction`, `accounts.opening.saved|finalised` plus the Phase 2A submit / approve / post records.

#### Table Design
No new table: `journals` (type `Opening`), `journal_lines` (`party_id`, `document_ref`, `document_date`, `due_date`,
`is_generated` from ReceivablesPayables §1.2). Partial unique index `ux_journals_opening_per_company` on
(`organization_id`) where `journal_type = 'Opening' AND status NOT IN ('Cancelled','Rejected','Reversed')`.

### 1.3 Clearing the difference
#### Workflow / Process
1. The flagged account's balance is shown on the opening screen and highlighted in the trial balance.
2. Once missing balances are found, the accountant posts ordinary journals moving the amount from the flagged account
   to the right accounts; the highlight disappears at zero.

### 1.4 User interface (C6)
#### Workflow / Process
- `/accounts/opening-balances` **Opening balances**: header (date, status, number when posted), grid by account with
  debit / credit, expandable **party detail rows** (party, document ref, dates, amount) and bank lines, running totals
  and the **difference** (red until 0, "will go to <flagged account>" hint), import of rows from CSV is **not** in 2B;
  actions Save draft, **Finalise and submit**, Post (after approval), Reverse (posted).
- Help content `openingBalancesHelp.ts`.

## 2. Acceptance criteria
- Lines on an income account → 400; a second opening journal → 409; a date other than the first day of the first year
  is impossible (set by the Engine).
- Finalise with a difference adds one line on the flagged account so the journal balances; posting gives `OB-FY2026-000001` (default format);
  the trial balance balances and the flagged account shows the difference (X6).
- Party opening lines create `Opening` open items; verify shows difference 0 for the control accounts (X5).
- Finalise without a flagged account but with a difference → 409; every save / finalise / post is audited (X10).

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never post an opening difference to a hardcoded account; always use the flagged account
