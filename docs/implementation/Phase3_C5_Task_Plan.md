# Phase 3 – Checkpoint C5 Execution Task Plan: Registers and Sub-ledger Reports

| Item | Value |
|---|---|
| Checkpoint | Phase 3, Sprint 14, **C5** |
| Status | **G1-C5 APPROVED 2026-11-27** ("C5 approved all recommendations": Z1–Z14 as recommended, E-C5-1..4 approved) – S0–S8 done (§11); **G3-C5 APPROVED 2026-11-27 – C5 closed**. Gates: **G1-C5** (this plan, the sprint file and the decisions of §7, including the cross-service items E-C5-1..4), **G3-C5** (review of the result). No layout trees, so no G2 |
| Specification | `docs/sprints/RegistersAndSubledgerReports.md` (new, draft) |
| Depends on | C2 (store, rebuild, reconciliation), C3 / C4 (report foundation, closed); Engine allocations (`ReceivablesPayables.md` §1.4) and vouchers (`VoucherManagement.md`) |
| Scope | **APIs only**: journal register, voucher register, AR / AP ageing, party statement, transaction summary; settings `reports.ageing.basis` / `.buckets`; permissions `reports.registers.view`, `reports.receivables.view`, `reports.payables.view`. **Not in C5:** screens, export / print (C6), background exports (C10), dashboard ageing tiles (C11) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-11-27, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Reporting has `ledger_lines` (posted GL rows with journal number / type / class, party, document ref, header unit, source, posted at / by) and `open_items` with the **current** open amount and status only | Registers and summaries can be built; **ageing at a past date and the allocations of a party statement cannot** – no allocation history (Z1) |
| F2 | The Engine keeps `allocations` (debit / credit open item, amount, source, `created_at`, `reversed_at`); no event or feed carries them to Reporting | Z1 option A needs an additive Engine event and feed (cross-service, E-C5-1) |
| F3 | `LedgerEntriesPostedV1` and `LedgerFeed.FeedEntry` carry no **narration** and no **voucher header** (mode, bank account, counter account, instrument number / date, payee, header party). Engine data: Receipt 129, Payment 58, Contra 29 posted vouchers, all with a bank / cash account; instrument and payee on some | The voucher register needs additive contract fields (Z2, E-C5-2); existing companies get them through a rebuild (Z3) |
| F4 | Party types `Customer`, `Supplier`, `Both`; open-item kinds `Invoice`, `CreditNote`, `Advance`, `Opening` on both sides; statuses `Open`, `PartlyAllocated`, `Settled`, `Reversed` | Ageing needs a rule for items on the other side (Z6) and for `Both` parties (Z8) |
| F5 | `reporting.accounts.control_kind` is projected (Receivable / Payable control accounts) | Ageing and statements select control accounts by attribute, never by code |
| F6 | Rebuild (`RebuildRunner`) and reconciliation (`ReconciliationRunner`) are **closed C2 code** | New projected data must be rebuilt and reconciled too – changes reported separately for approval (E-C5-3) |
| F7 | `RP-01` expects the exact permission and setting catalogue (closed C1 test) | Extended again (E-C5-4, as E1 in C3) |

## 1. Deliverables

1. Projection extensions (after G1-C5): journal headers (narration, voucher data) and allocations.
2. Report APIs of the sprint file §1.1–§1.5 on the C3 foundation (gate, scope, snapshot, meta, cap).
3. Settings and permissions (§1.6), catalogue registration.
4. Runtime suite `Registers.Tests.ps1` (RG-xx) and extensions of the RP / RB suites for the new data.
5. Docs: sprint file §3 as built, plan §17, Overview §7, `Phase3_Database_Design.md`, `context.md`.

## 2. Design

### 2.1 New projected data (Reporting schema)

| Table | Content | Fed by |
|---|---|---|
| `journal_headers` | One row per posted journal: id, organization, number, type, class, journal date, period, year, header unit, narration, source module / document, posted at / by, reversal-of id, **reversed-by id / number / date** (set when the reversal arrives), voucher mode, bank account, counter bank account, instrument number / date, payee, header party, total debit / credit (base) | `LedgerEntriesPostedV1` (header, idempotent upsert per chunk); reversal events update the reversed journal's row; rebuild from the feed |
| `allocations` | Engine allocation id, organization, party, debit / credit open item, amount, source, journal id, `allocated_on` (Z4), `reversed_on`, version | New `AllocationChangedV1` (created / reversed) and feed `LedgerFeed.GetAllocations` (Z1) |

Both are branch-scoped like the ledger tables (header unit / open item unit), included in the rebuild shadow-and-swap and
in the reconciliation (counts and checksums), and listed in the FR-28-style column equivalence (rebuilt = live).

### 2.2 Open amount at a date (Z1, Z4)

`open(asOf)` = original amount − Σ allocations of the item with `allocated_on ≤ asOf` and (`reversed_on` null or
`> asOf`); an item counts when its journal date ≤ `asOf` and it is not reversed on or before `asOf` (reversal journal
date). For `asOf` = today the result must equal the projected current `open_amount` – a built-in consistency check
reported in `meta` (and tested).

### 2.3 Ageing

Basis date = due date (or document date when there is none / basis `DocumentDate`); days = `asOf` − basis date; buckets
from the setting (`Not due`, then each limit, then `> last`). Natural side aged; the other side in **Unallocated**
(not aged, Z6). Grouping by party / category / branch. Reconciliation row per control account: Σ open(asOf) signed vs the
ledger balance of the party rows of that account through `asOf`; difference flagged, never plugged.

### 2.4 Registers and summary

Journal register and voucher register read `journal_headers` (index `(organization_id, journal_date, number)`), names
from accounts / parties / organisations / user names (existing `UserNames` client, cached). Transaction summary
aggregates `ledger_lines` (by account, journal type, source module, period). All through `ReportCommand` with the scope
placeholder (fail closed, as C3).

### 2.5 API, errors, meta

As the sprint file §1. `meta` as C3 plus `openItemsConsistent` (ageing / statement, §2.2) and `settingsFallback` when an
organisation setting could not be read.

## 3. Code affected

### 3.1 Within C5 (Reporting)

| Area | Change |
|---|---|
| Domain | `JournalHeader`, `ProjectedAllocation`; ageing bucket parsing (`AgeingBuckets`) |
| Application | Consumers: header upsert in `LedgerEntriesPostedHandler` (same CTE transaction), `AllocationChangedHandler`; report requests and handlers (`Registers.cs`, `Ageing.cs`, `PartyStatement.cs`, `TransactionSummary.cs`); catalogue: three permissions, two settings |
| Infrastructure | Migration `RegistersAndSubledger` (two tables, indexes, check constraints); `SqlReportReader` additions; feed mapping of the new fields |
| Api | `ReportsController` endpoints |

### 3.2 Changes outside C5 – **each needs its own approval** (§7)

| # | Change | Why |
|---|---|---|
| **E-C5-1** | **Engine + Contracts:** `AllocationChangedV1 { allocationId, organizationId, partyId, debitOpenItemId, creditOpenItemId, amount, source, journalId?, allocatedAt, reversedAt?, version }` published in the allocation / release transaction (outbox, as `OpenItemChangedV1`); `LedgerFeed.GetAllocations(organization_id, after_id, limit)` (service clients, `accounts.ledger.feed`) | Allocation history (Z1) |
| **E-C5-2** | **Engine + Contracts (additive):** `LedgerEntriesPostedV1` and `FeedEntry` gain narration, voucher mode, bank account, counter bank account, instrument number / date, payee, header party | Voucher register and narration (Z2) |
| **E-C5-3** | **Closed C2 (Reporting):** rebuild and reconciliation include `journal_headers` and `allocations` (shadow tables, swap, checksums of the new tables; the existing ledger checksum unchanged) | Rebuild equivalence (R5) for the new data |
| **E-C5-4** | **Closed C1 test RP-01:** expected permissions and settings extended | Catalogue changes |

## 4. Migration and data upgrade

- Reporting migration `RegistersAndSubledger`: `journal_headers`, `allocations` (+ shadow tables), indexes
  `(organization_id, journal_date, number)`, `(organization_id, party_id)`, `(debit_open_item_id)`, `(credit_open_item_id)`.
- Existing companies (Z3): after deployment every live company needs the new data. Recommended: a one-time **upgrade
  rebuild** queued by the migration as ordinary `Manual`-kind runs with reason "C5 upgrade" (the run worker processes
  them one per pass after the C3 follow-up fix); reports stay served from the live data meanwhile, and the new reports
  answer 503 with the Q1 message for a company until its upgrade run completed (`registers_ready_at` on the company).
- Deployment order: Contracts → Engine → Reporting.

## 5. Implementation sequence

| Step | Work | Depends on | Gate |
|---|---|---|---|
| S0 | Snapshot `YOA-pre-P3-C5-*`; sprint file updated from the approved decisions | G1-C5 | **G1-C5** |
| S1 | Contracts + Engine (E-C5-1, E-C5-2): event fields, `AllocationChangedV1`, feed `GetAllocations`, publisher in the allocation / release paths | S0 | |
| S2 | Reporting projection: migration, consumers, feed mapping; rebuild / reconciliation (E-C5-3); upgrade runs (Z3) | S1 | |
| S3 | Journal and voucher registers; transaction summary | S2 | |
| S4 | Ageing and party statement (open amount at a date, reconciliation row) | S2 | |
| S5 | Settings, permissions, catalogue; RP-01 (E-C5-4) | S0 | |
| S6 | Runtime suite `Registers.Tests.ps1`; RP / RB extensions | S3–S5 | |
| S7 | Performance check (synthetic company: 100 000 lines, 20 000 open items, 10 000 allocations; rolled back) | S3, S4 | findings reported |
| S8 | Close-out: build the solution first (the runner does not build), Release + Debug 0 / 0, complete suite with outage tests, docs, report; **stop** | S6, S7 | **G3-C5** |

## 6. Test matrix (`tests/runtime/Registers.Tests.ps1`, runtime only)

| # | Area | Scenario | Expected |
|---|---|---|---|
| RG-00 | Set-up | Company with branches B1 / B2, chart, FY, customers / suppliers / a `Both` party, invoices, credit notes, advances, receipts / payments (bank and cash, instrument, payee), contra, allocations (one reversed), a reversed journal, opening balances | Live, equal to the Engine |
| RG-01 | Catalogue | Three permissions, two settings registered (RP-01 updated) | as stated |
| RG-02 | Journal register | Range / types / source / number filters vs Engine posted journals; narration; Reversed status with the reversing number; paging; cap 413 | identical |
| RG-03 | Voucher register | Bank / cash, contra counter account, instrument, payee, party; totals per account and type vs Engine | identical |
| RG-04 | Ageing – today | AR and AP by party / category / branch vs Engine open items; buckets; both bases; unallocated column; reconciliation row 0 | identical |
| RG-05 | Ageing – past date | `asOf` before an allocation, before its reversal and after; an item reversed later; `open(today)` = projected open amount | as §2.2 |
| RG-06 | Settings | Buckets `15,45` and basis `DocumentDate` per organisation change the answer; invalid setting value → default + `meta.settingsFallback` | as stated |
| RG-07 | Party statement | Opening + movements = closing; open items = ageing of the party; allocations in range; `Both` without `ledger` 400 | as stated |
| RG-08 | Transaction summary | Each grouping (and a second dimension) equals Σ ledger lines | identical |
| RG-09 | Isolation | Branch user (header unit rule for registers, unit rule for items); foreign `unitIds` 403; permissions per family (receivables user cannot run payables ageing) 403; other company invisible | as stated |
| RG-10 | Event handling | `AllocationChangedV1` duplicate / out of order (older version ignored); header chunks idempotent; reversal updates the reversed journal's row | as stated |
| RG-11 | Rebuild / reconciliation | Every new endpoint identical before / after a rebuild; every column of `journal_headers` / `allocations` live = rebuilt; a tampered allocation → Drift, rebuild repairs | identical |
| RG-12 | Upgrade (Z3) | A company loaded before C5 answers 503 for the new reports until its upgrade run completed, then serves them; the other reports never stop | as stated |
| RG-13 | Ledger-first | A party / account not yet synchronised: rows kept with placeholders (as C3 R2) | as stated |

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation |
|---|---|---|
| Z1 | Allocation history for ageing at a past date and statement allocations: **A** project allocations (E-C5-1) – exact historical ageing; **B** current open items only – `asOf` limited to today, no allocation list | **A** (month-end ageing reconciling with the GL at month end is the main use; exit criterion X5) |
| Z2 | Narration and voucher header in the feed (E-C5-2) | Approve (additive fields) |
| Z3 | Existing companies: one-time upgrade rebuild per company; new reports 503 until done | Approve |
| Z4 | Allocation date = the allocation's own date (`created_at` converted to a date in UTC; allocations have no business date) | Approve; revisit if allocations get a business date |
| Z5 | Ageing basis / buckets from settings, overridable per request (`basis`); buckets not overridable per request | Approve |
| Z6 | Items on the other side (advances, credit notes, overpayments) in an "Unallocated" column, not aged, reducing the balance | Approve |
| Z7 | Reconciliation row per control account (open items vs ledger), flagged, never plugged | Approve |
| Z8 | `Both` parties: one ledger per request (`ledger` required) | Approve |
| Z9 | Register branch scope by **header unit** (as the Engine journal list); ageing / statements by the open item / line unit | Approve |
| Z10 | Permission families: registers (journal / voucher register, transaction summary), receivables, payables – view only in C5 | Approve |
| Z11 | Transaction summary dimensions: account, journal type, source module, period; at most two | Approve |
| Z12 | Row cap 5 000 (413) for registers, statement transactions and expanded ageing items; summaries and grouped ageing uncapped | Approve |
| Z13 | Reversed journals stay in the journal register with status Reversed (both the original and the reversal are listed) | Approve |
| Z14 | E-C5-3 (closed C2 rebuild / reconciliation extended) and E-C5-4 (RP-01) | Approve |

## 8. Risks

| # | Risk | Mitigation |
|---|---|---|
| K1 | Cross-service change (Engine publish path) | Additive, outbox-based like `OpenItemChangedV1`; Engine suites rerun; deploy order Contracts → Engine → Reporting |
| K2 | Upgrade rebuild of every company takes time | One run per pass; other reports unaffected; progress on the status screen |
| K3 | Allocation dates in UTC vs the company's local date (Z4) | Documented; revisit with a business date |
| K4 | Control accounts with postings that have no open item (e.g. manual journals) | Reconciliation row shows the difference instead of hiding it |
| K5 | Volume: open-amount-at-date over many allocations | Indexes on open item ids; S7 measures |

## 9. Not changed

No C3 / C4 report changes; no frontend (C6); no Configuration / Identity / User Administration change.

## 10. Close-out

Plan §17 row, Overview §7, sprint file §3 as built, database design, `context.md`; report with results; stop for G3-C5.

## 11. Results (2026-11-27)

- Snapshot `YOA-pre-P3-C5-20261127-142844.zip`. Migration `RegistersAndSubledger` (Reporting). Deviations: see the sprint
  file §3 (header details on the ledger rows instead of `journal_headers`; one route per ledger; bank / cash accounts as
  ledger accounts; no journal class in the transaction summary).
- **Engine / Contracts (E-C5-1, E-C5-2):** `AllocationChangedV1` (captured with the open-item changes in the unit of work and
  the posting flush; version 1 created, 2 reversed); `LedgerFeed.GetAllocations`; `LedgerEntriesPostedV1` and `FeedEntry`
  additive header fields (narration, voucher mode, bank / counter bank ledger account, instrument number / date, payee,
  header party). No Engine schema change.
- **Closed C2 (E-C5-3):** rebuild swap reloads the allocations from the Engine under the exclusive lock and sets
  `registers_ready_at`; reconciliation compares allocations (difference kind `Allocation`); run worker: run kind `Upgrade`
  (one per pass, earliest-loaded first, 10-minute wait after a failure). All 420 existing companies upgraded in ~20 minutes
  in the local environment.
- **Closed C2 / C3 settings readers (approved during G3 preparation):** the freshness threshold and the statement standard
  fall back to their defaults when neither the settings cache nor the Configuration service answers – found by FR-40 /
  FR-41 (500 while Configuration was down / just restarted). The new ageing reader does the same and reports
  `settingsFallback`.
- **Code defect found by the tests:** RG-08 – an absent `accountIds` binds as an empty array and filtered out every row;
  fixed (also the party filter).
- **Tests:** `Registers.Tests.ps1` 14/14; RP-01 catalogue (E-C5-4). Test defects fixed on the way: allocation answer 201;
  setting column `default_value`; a setting is replaced by delete + set; RG-12 makes its company the earliest-loaded;
  RG-09 repeats the first request of the other company; FR-41 restarts Reporting under its own log name.
- **S7 performance** (synthetic: 100 000 lines, 20 000 open items, 10 000 allocations; rolled back): register totals of a
  month 139 ms, register page 98 ms, transaction summary of a year 88 ms, open items at a date 244 ms, party lines 25 ms.
  The register and summary read the company's lines sequentially (grow linearly, as the C3 reads).
- **Complete suite with outage tests:** run 1 447/453 (RB-05 / RB-12 / RB-14 timing, passed 12/12 standalone; RG-11 an
  Engine call timed out right after an outage test's restart – the rebuild failed cleanly; FR-40 / FR-41 the settings
  defect above); run 2 **452/453** – only FH-02 (Phase 1 gateway test: exact 20 / 5 counts across a fixed window that is not
  aligned to the burst – the ID-16 pattern of C4; not changed).
- Finding: transient 503 `AUTHORIZATION_UNAVAILABLE` (permission check timing out under load) appeared in several runs
  today (FR-00, RB-14, RG-09's first request) – platform behaviour, not C5.
- **FH-02 resolved (user request, test-only, 2026-11-27):** the burst helper of `ForwardedHeaders.Tests.ps1` re-aligned a
  repeated burst to the client's own clock, while the gateway's 1-second window starts at the partition's first received
  request – a repeat could straddle the gateway's boundary (21 allowed). Each attempt now targets a never-used resource
  (`/api/v1/rt-burst-<id>`), so its window starts with the burst; a burst slower than 800 ms is repeated on a new
  resource; allowed = every answer that is not 429. No gateway change. ForwardedHeaders 4/4 in three consecutive runs
  (one run repeated two slow bursts as designed).
