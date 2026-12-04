# Registers and Sub-ledger Reports

| Item | Value |
|---|---|
| Phase / checkpoint | 3 – **C5** (journal register, voucher register, AR / AP ageing, party statement, transaction summary – **APIs only**; screens in C6) |
| Status | **Approved 2026-11-27 (G1-C5)** with decisions Z1–Z14 of `docs/implementation/Phase3_C5_Task_Plan.md` §7 (all as recommended) and the cross-service items E-C5-1..4 |
| Services | Reporting (C5); Accounting Engine and Contracts (additive feed data – Z1, Z2, separate approval); App (C6) |
| Depends on | `ReportingProjections.md` (store, journal classes, rebuild, reconciliation), `FinancialReports.md` §1.2 (report gate, snapshot, branch scope, meta, row cap, errors), `ReceivablesPayables.md` (parties, control accounts, open items, allocations), `VoucherManagement.md` (Receipt / Payment / Contra), `Phase3_Overview.md` §4 |
| Decisions | P3-Q8 (ageing basis due date, buckets `30,60,90,120` – settings), P3-Q9 (permission families × view / export / print; viewing not audited), C3 D1–D13 apply unchanged (one snapshot, fail-closed scope, 503 not ready, 413 cap, APIs only) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Reports

Every report uses the C3 report foundation (`FinancialReports.md` §1.2): permission of its family, the company ready
(503 `dependency_unavailable` otherwise), branch scope resolved fail-closed, one read-only snapshot, `meta` with freshness,
reconciliation status and dead letters, offset paging with the 5 000-line interactive cap (413 `report.too_large`).

### 1.1 Journal register

`GET /api/v1/reports/journal-register?from=&to=&types=&unitIds=&sourceModules=&numberFrom=&numberTo=&pageNumber=&pageSize=`
(`reports.registers.view`)

- Posted journals by **journal date** in the range (all types: General, Receipt, Payment, Contra, Opening, Closing,
  Auto, Reversal), ordered by journal date, then number.
- Row: number, date, type, class, narration, header unit, source module / document, total debit = total credit (base),
  posted at / by (name), status **Posted** or **Reversed** (with the reversing journal's number and date), for a reversal
  the reversed journal's number.
- Footer: count and totals of the filtered range.
- Branch scope (Z9): a journal is listed when its **header unit** is in scope, as in the Engine journal list.

### 1.2 Voucher register

`GET /api/v1/reports/voucher-register?from=&to=&voucherTypes=&bankAccountIds=&mode=&partyId=&unitIds=&pageNumber=&pageSize=`
(`reports.registers.view`)

- Receipt, Payment and Contra journals (posted) by date: number, date, type, mode (Bank / Cash), bank or cash account,
  counter account (Contra), instrument number and date, payee, party, amount, narration, status (Posted / Reversed).
- Totals per bank / cash account and per voucher type; grand totals of receipts and payments.

### 1.3 AR / AP ageing

`GET /api/v1/reports/ageing?ledger=receivable|payable&asOf=&basis=&groupBy=party|category|branch&partyIds=&categories=&unitIds=&includeSettled=`
(`reports.receivables.view` / `reports.payables.view` by `ledger`)

- Open items of the ledger's control accounts (control kind Receivable / Payable) **open at `asOf`** (default today):
  posted on or before `asOf`, not reversed on or before it, open amount at `asOf` = original − allocations made on or
  before `asOf` and not released by then (Z1).
- **Basis** (setting `reports.ageing.basis`, parameter overrides): `DueDate` (default; an item without due date uses its
  document date) or `DocumentDate`. Days = `asOf` − basis date.
- **Buckets** (setting `reports.ageing.buckets`, ascending day limits, default `30,60,90,120`): `Not due` (days ≤ 0),
  `1–30`, `31–60`, `61–90`, `91–120`, `> 120`.
- Items on the ledger's natural side (receivable: debit; payable: credit) are aged; items on the other side (advances,
  credit notes, overpayments) are shown in an **Unallocated credits / debits** column, not aged, and reduce the balance (Z6).
- Rows grouped by party (default), party category or branch; per party: open items expandable (document, date, due
  date, days, open amount, bucket).
- **Reconciliation row:** per control account, the sum of open items at `asOf` against the control-account balance at
  `asOf` from the ledger (party rows); a difference is shown flagged, never plugged (exit criterion X5).

### 1.4 Party statement

`GET /api/v1/reports/party-statement?partyId=&from=&to=&ledger=&unitIds=` (`reports.receivables.view` or
`reports.payables.view`; `ledger` defaults from the party type, required for type `Both`)

- Opening balance (party rows on the ledger's control accounts before `from`), transactions in the range (date, journal
  number, type, document reference, description, debit, credit, running balance), closing balance.
- Allocations made in the range (date, debit item, credit item, amount, reversed flag) (Z1).
- Open items at `to` with age and bucket (as §1.3); totals equal the closing balance (or the difference is flagged).
- Printable layout in C6 (client PDF).

### 1.5 Transaction summary

`GET /api/v1/reports/transaction-summary?from=&to=&groupBy=account|journalType|sourceModule|period&thenBy=&unitIds=&accountIds=`
(`reports.registers.view`)

- Σ debit, Σ credit, net and line count of the posted ledger lines in the range, grouped by one dimension, optionally a
  second (`thenBy`); journal class shown for each row; totals.

### 1.6 Settings and permissions

| Key | Type | Default | Scope |
|---|---|---|---|
| `reports.ageing.basis` | Enum `DueDate` / `DocumentDate` | `DueDate` | Organisation |
| `reports.ageing.buckets` | String – ascending positive day limits, 1–8 values | `30,60,90,120` | Organisation |

Permissions (P3-Q9): `reports.registers.view`, `reports.receivables.view`, `reports.payables.view` in C5; the `.export` /
`.print` keys with C6 (export-log endpoint). Viewing is not audited.

### 1.7 Errors

As `FinancialReports.md` §1.8, plus: `report.ledger_required` (party of type Both without `ledger`), `report.group_invalid`,
`report.basis_invalid`, `report.buckets_invalid` (an unreadable organisation setting falls back to the default and is
reported in `meta`), 404 unknown party / bank account.

## 2. Acceptance criteria

| # | Criterion |
|---|---|
| RG-AC1 | Journal and voucher registers list exactly the Engine's posted journals of the range and filters, with the Engine's numbers, totals, narration and voucher details |
| RG-AC2 | Ageing at a date equals the Engine's open items at that date (allocations and reversals respected), per bucket and basis; the reconciliation row is 0 when open items cover the control accounts |
| RG-AC3 | A party statement's opening + movements = closing; its open items equal the ageing of the party; allocations listed |
| RG-AC4 | Transaction summaries equal the sums of the ledger lines |
| RG-AC5 | Branch scope, permissions, snapshot consistency, rebuild equivalence and row cap as for the C3 reports |

## CLAUDE **Important**
- Show the execution task plan (`Phase3_C5_Task_Plan.md`) before changing existing code; Engine / Contracts / closed C2
  changes need their own approval.
- Reporting never queries another service's database; buckets and basis come from settings, never hardcoded.
- No unit tests; runtime suite `Registers.Tests.ps1` RG-xx.

## 3. As built in C5 (2026-11-27; C5 approved and closed at G3-C5)

Deviations from the approved plan (reported for G3-C5):
- **Journal header details live on the ledger rows** (`ledger_lines.narration`, `voucher_mode`, `bank_account_id`,
  `counter_bank_account_id`, `instrument_no`, `instrument_date`, `payee`, `header_party_id`, repeated on every row of a
  journal) instead of a separate `journal_headers` table (plan §2.1). The consumer's one insert statement, the rebuild's
  shadow copy, the Engine-verified merge and the swap carry them without a new rebuild path, so the closed-C2 change stays
  smaller; registers group rows by journal at read time (index `ix_ledger_lines_register`; reversed-by lookup
  `ix_ledger_lines_reversal_of`).
- **One route per ledger** for the receivable / payable reports – `/api/v1/reports/receivables/ageing`,
  `/payables/ageing`, `/receivables/party-statement`, `/payables/party-statement` – instead of `?ledger=`: each route carries
  its own permission attribute (audited 403 like every endpoint); Z8 is met by the route (a `Both` party has a statement on
  each route).
- **Bank / cash accounts are ledger accounts** in the feed and the event (the Engine resolves the voucher's bank master
  to its ledger account), so the voucher register names them from the chart (`1112 Bank`) and filters by ledger account ids.
- **Transaction summary** rows carry no journal class (grouping by account or period mixes classes); group by
  `journalType` for that view.

As built:
- Endpoints: `GET /api/v1/reports/journal-register`, `/voucher-register`, `/transaction-summary`
  (`reports.registers.view`); `/receivables/ageing`, `/receivables/party-statement` (`reports.receivables.view`);
  `/payables/ageing`, `/payables/party-statement` (`reports.payables.view`).
- Ageing answer: `{ ledger, asOf, basis, groupBy, bucketLabels, rows [ { key, label, category, buckets[], aged, unallocated,
  balance, items? } ], totals, reconciliation [ { ledgerAccountId, accountCode, openItems, ledgerBalance, difference,
  flagged } ], openItemsConsistent (today only), settingsFallback, meta }`; the reconciliation is omitted when the
  answer is filtered to parties or categories.
- Party statement answer: `{ party…, ledger, from, to, openingBalance, transactions (running balance), totalDebit,
  totalCredit, closingBalance, allocations, bucketLabels, openItems, openItemsTotal, difference, flagged,
  settingsFallback, meta }` – balances signed as the ledger shows them (payables credit-positive).
- Allocation dates: the Engine's creation time as a UTC date (Z4). An allocation created by a manual request is published
  with the time it is queued (the stored creation time is stamped milliseconds later at the save); only a save crossing UTC
  midnight could give the two different dates – reconciliation would report it and a rebuild repairs it.
- Upgrade (Z3): run kind `Upgrade`, one per worker pass after manual runs, earliest-loaded company first; a failed upgrade
  waits 10 minutes; `reporting_companies.registers_ready_at` set by every swap. Until then the C5 reports answer 503 with
  the Q1 message and `Retry-After`.
- Tests: `Registers.Tests.ps1` RG-00..RG-13; RP-01 catalogue (E-C5-4).

## 4. Screens (Phase 3 C6b, 2026-11-28 – `Phase3_C6_Task_Plan.md` §2.5, §11)

All screens use the C6a report viewer (parameters in the URL, status strip, 503 retry, 413 / 400 / 403 messages) and the
export menu (CSV with `reports.<family>.export`, PDF / Print with `reports.<family>.print`, each audited through
`export-log`).

| Route | Permission | Screen |
|---|---|---|
| `/reports/journal-register` | `reports.registers.view` | Dates, journal types, source modules (free text), number range, branches; status Posted / Reversed (reversing number and date), the reversed journal's number on a reversal; totals of the whole range; journal drawer |
| `/reports/voucher-register` | `reports.registers.view` | Dates, voucher types, bank / cash accounts (ledger accounts of control kind Bank / Cash), mode, party, branches; instrument, payee, party, counter account; totals per account and type, receipts and payments |
| `/reports/transaction-summary` | `reports.registers.view` | Dates, group by, then by, accounts, branches; account rows open the Account Ledger for the same dates and branches |
| `/reports/receivable-ageing`, `/reports/payable-ageing` | `reports.receivables.view` / `reports.payables.view` | As-of date (today), basis (company default when empty), group by party / category / branch, parties, categories, branches, open items; bucket columns from the answer, unallocated column, reconciliation per control account (differences red), consistency note, settings-fallback notice; a party opens its statement (financial year to the ageing date) |
| `/reports/customer-statement`, `/reports/supplier-statement` | `reports.receivables.view` / `reports.payables.view` | Party (customers / suppliers and Both parties), dates (year to date), branches; opening, transactions with running balance, closing, allocations, open items with age and bucket, difference flag; link to the other ledger's statement for a Both party; PDF in statement layout (portrait) |

The party statement is one screen per ledger (D-C6-7): a route and a menu item carry one permission. Export keys:
`journal-register`, `voucher-register`, `transaction-summary`, `receivable-ageing`, `payable-ageing`,
`receivable-statement`, `payable-statement`. Test: RG-20.
