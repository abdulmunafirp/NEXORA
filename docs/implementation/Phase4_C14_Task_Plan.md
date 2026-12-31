# Phase 4 – Checkpoint C14 Execution Task Plan: Old-Gold Purchase and Exchange

| Item | Value |
|---|---|
| Checkpoint | Phase 4, **C14** (P4-Q20, included at G3-C13 on 2026-12-26) – sub-checkpoints **C14a** (old-gold receipt, stock lot, customer metal account, accounting) and **C14b** (old gold on the invoice, balance return in cash or gold, revaluation, reconciliation) |
| Status | **G1-C14 approved 2026-12-26; **G3-C14a approved 2026-12-26** (follow-up §10.2: 811/811); **C14b code complete 2026-12-27 – awaiting G3-C14b** (go-ahead 2026-12-26, snapshot `YOA-pre-P4-C14b-20261226-204418.zip`; checkpoint snapshot `YOA-pre-P4-C14b-G3-20261226-222802.zip`; complete suite **819/819** with outage tests in one run, §10.3)** (results and deviations D-C14a-1..8 in §10; snapshot `YOA-pre-P4-C14a-20261226-121722.zip`). Gates: **G1-C14** (this plan with decisions V1–V27 and cross-service changes E-C14-1..8 in §3.2 / §7) → C14a → **G3-C14a** → C14b → **G3-C14b** (Phase 4 closed) |
| Specification | `docs/sprints/OldGoldExchange.md` (new, written with this plan – part of G1-C14); the user's business process (G3-C13 message, `OldGoldExchange.md` §0) |
| Depends on | C1–C13 closed (**G3-C13 approved 2026-12-26**); complete suite at G3-C13: 798 tests with outage tests, all green |
| Scope | Sales: old-gold receipts `OG/…` (PayOut / MetalCredit), customer metal ledger, tender `OldGold` on the invoice, balance returns `OGR/…` (Cash / Bank / Gold), prints, screens. Inventory: stock types `OldGoldReceipt`, `CustomerMetalIssue`. Accounting Configuration: two events, three invoice components, template v2. Reporting: reconciliation check for the customer metal payable. Suite `OldGold.Tests.ps1`. **Not in C14:** sale of old gold as is (margin scheme), party statement / Party screen metal balance, old-gold register and dashboard tile, cancelling posted documents, Docker / CI wiring (D7) |
| Closes | P4-Q20; `Phase4_Operational_Services.md` §10 item 8; Phase 4 (after G3-C14b) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-26, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | `InventoryMasters.md` seeds category `OLDGOLD` (kind `Metal`, gold 22K, HSN 7113); metal lots are valued in the metal's **average pool** per fine gram (`StockManagement.md` §1) | The old-gold lot is an ordinary metal lot; no new category kind |
| F2 | C7 *Metal issue* takes an `Open` lot of any `Metal` category in the branch and moves it to the karigar's `Karigar` location; it stays our asset in *Stock with job workers* (P4-Q8) – the lot leaves the branch's available stock | Process step 2 ("deducted from our inventory") needs **no change** (§0.1 of the spec) |
| F3 | A job-work receipt creates the tagged pieces; a job order created from a Custom sales order sets the order `Ready` when completed (C8b); *Invoice order* invoices them (C9b) | Steps 5 and 6 need no change; the invoice gains a tender |
| F4 | `TenderModes` (`Nexora.Sales.Domain/Invoices/SalesInvoices.cs`): Cash, Card, Upi, BankTransfer, Cheque, Advance, Credit; Σ tenders = total (SI-R5); validators in `InvoiceInputs.cs`, cash / credit controls in `InvoiceControls.cs` | New mode `OldGold` (server-computed amount, no account) |
| F5 | Order lines with a rate lock price `min(net, locked − invoiced)` at the locked rate and the rest at the board rate (AB-C9b-2) | The covered value is taken pro rata from the line's own metal value (V15), so locks need no special case |
| F6 | Catalogue has **19** events (`accounting-events.json`); `SALES_TAX_INVOICE_POSTED` has 16 components incl. `Tendered` (Dr / Cr); `METAL_SETTLEMENT_POSTED` = `PayableSettled` / `InventoryIssued` / `SettlementGain` / `SettlementLoss` | Two new events (→ 21); three optional invoice components (V16); the return event copies the settlement pattern |
| F7 | C7b fine-gold settlement: Purchasing publishes, Inventory issues the bullion lot at average cost and answers with the value, then the accounting event follows | Gold return (§3 of the spec) uses the same three-step pattern |
| F8 | Inventory stock document types in `Nexora.Inventory.Domain/Stock/StockModel.cs` (Receipt, Tagging, Transfer, Adjustment, Melt, Count, PurchaseReturn, KarigarIssue, …); answer contracts `…RecordedV1` / `…RefusedV1` in `InventoryEvents.cs` | Two new types, four new answer contracts (E-C14-1 / -2) |
| F9 | KYC `sales.kyc.threshold-amount` and cash limit `sales.cash.limit-amount` (defaults 2,00,000, AB-C10a-9) with isolated audit of refusals (AB-C10a-7); the cash limit counts **receipts** from a customer | KYC reused for the purchase value (V10); payouts get their own limit (V11) |
| F10 | Party registration types `Registered` / `Composition` / `Unregistered` / `Consumer` / `Overseas` | Old gold only from `Consumer` / `Unregistered` (V4) |
| F11 | Mapping-set templates are versioned; a higher version is added beside the old one and applying it adds only missing slots (C11 O8) | `JEWELLERY-RETAIL-IND-AS` **v2** (V24) |
| F12 | Operational reconciliation (C11b) has check **M** – karigar metal payable ↔ GL (`OperationalChecks.cs` `PayableCheck`), document check D over the Sales source, stock and stock-leg checks | New check for the customer metal payable; D, stock and stock-leg checks must know the new documents (E-C14-4) |
| F13 | Reporting carries tender modes as strings (`SalesDocumentTender.Mode`) | `OldGold` reaches the projections; any check constraint or mode list there is verified at S1 (R4) |
| F14 | Number prefixes `OG/` and `OGR/` are unused; gateway route `/api/v1/sales/{everything}` covers the new endpoints | No gateway change |

## 1. Deliverables

1. **C14a** – old-gold receipt (draft, preview, approval, posting, print, export), customer metal ledger and balances, Inventory
   `OldGoldReceipt` (lot per line), event `OLD_GOLD_RECEIVED`, catalogue and template v2, *Sales → Old gold* (tabs *Receipts*, *Balances*), suite cases OG-00..OG-08.
2. **C14b** – tender `OldGold` on the invoice (preview, save, posting, ledger debit, revaluation components), *Old gold* block on the invoice
   drawer and *Invoice order* prefill, balance return Cash / Bank / Gold with Inventory `CustomerMetalIssue`, event
   `OLD_GOLD_BALANCE_RETURNED`, reconciliation check, tab *Returns*, suite cases OG-09..OG-15.
3. **Docs** – `OldGoldExchange.md` as-built section, `Phase4_Operational_Services.md` (Sales / Inventory sections, events, keys, settings),
   `Local_Development_Setup.md` §10 history line, plan §19 rows, overview change log.

## 2. Design

### 2.1 Layers (Sales)

- **Domain** `Nexora.Sales.Domain/OldGold/`: `OldGoldReceipt` (+ lines), `OldGoldReturn` (+ lines), `CustomerMetalBalance`,
  `CustomerMetalLedgerEntry`, `OldGoldPricing` (pure: net, fine, credited, fine rate, value; invoice allocation of §2.1 of the spec – one
  function used by the preview, the save and the posting), status / settlement / mode constants.
- **Application** `Nexora.Sales.Application/OldGold/`: commands and queries (create, update, cancel, preview, post, retry stock, list, detail,
  export, print, balances), validators (FluentValidation, rule ids of the spec), ports (`IOldGoldRepository`, `ICustomerMetalLedger`),
  consumers of the Inventory answers and the Workflow answer, controls (KYC reuse, cash payout). Invoice: `OldGoldApplication` in the invoice
  input, allocation in the invoice pricing, ledger debit in `PostInvoice`.
- **Infrastructure**: EF configurations, migration `C14a_OldGold` / `C14b_OldGoldReturns`, guard triggers (immutability of posted rows and
  ledger rows), grants for the runtime role, outbox publications through `EfOutboxUnitOfWork`.
- **Api**: `OldGoldController` (`/api/v1/sales/old-gold…`), invoice form endpoint `form/old-gold-balance`, PDF templates.

### 2.2 Data model (schema `sales`)

| Table | Key columns | Notes |
|---|---|---|
| `old_gold_receipts` | id, company, branch, customer id + snapshot / walk-in name + mobile (encrypted / masked as walk-in invoices), date, settlement, order id, payment mode, bank account id, number, status, approval, stock status, accounting status, totals, row version | number unique per company; check constraints for settlement ↔ account / order |
| `old_gold_receipt_lines` | receipt id, line no., category, purity, gross, less, net, tested purity, fine, deduction %, credited fine, fine rate, value, lot id, lot number | numeric(12,3) weights, (7,4) purity, (18,2) money |
| `customer_metal_balances` | company, branch, customer, metal; fine, carried value, row version | `FOR UPDATE` at every posting; check fine ≥ 0 |
| `customer_metal_ledger` | balance key, date, fine (signed), carried value (signed), source type / id / number | append-only (trigger + no UPDATE / DELETE grant) |
| `old_gold_returns` | id, company, branch, customer snapshot, metal, date, mode, bank account id, fine, amount, carried released, number, status, approval, stock status, accounting status | |
| `old_gold_return_lines` | return id, line no., lot id, gross, purity, fine, cost (from Inventory) | Gold mode only |
| `sales_invoice_tenders` (existing) | + `old_gold_fine`, `old_gold_carried` | null except mode `OldGold` |
| `sales_invoice_lines` (existing) | + `old_gold_covered_net` | shown on the print and the detail |

### 2.3 Flows and contracts (E-C14-2)

| Flow | Contract | Answer |
|---|---|---|
| Receipt posted → Inventory | `OldGoldReceivedV1` (receipt id, number, branch, date, lines: category, purity, net, fine, cost) | `OldGoldStockRecordedV1` (stock document, lot id / number per line) / `OldGoldStockRefusedV1` |
| Receipt stock recorded → Engine | `OLD_GOLD_RECEIVED` via the existing operational accounting contract | `AccountingPostingCompletedV1` / `…FailedV1` (existing) |
| Invoice posted → Engine | `SALES_TAX_INVOICE_POSTED` with `OldGoldApplied`, `OldGoldGain` / `OldGoldLoss` | existing |
| Gold return posted → Inventory | `OldGoldReturnIssuedV1` (return id, lines: lot, gross) | `OldGoldReturnStockRecordedV1` (cost per line) / `…RefusedV1` |
| Return → Engine | `OLD_GOLD_BALANCE_RETURNED` | existing |
| Sales → Reporting | `SalesDocumentRecordedV1` gains nothing; new feed record `CustomerMetalBalanceFact` through the existing `ReportingFeed` RPC for check C | |

Every flow is idempotent on the source document id (Inventory keys its stock document on it; Sales ignores a second answer), as C6b / C7.

### 2.4 Frontend (App, `domains/sales`)

- *Old gold* page with tabs *Receipts* / *Balances* / *Returns* (DataTable pattern, filters in one row, export), drawers *New old-gold
  receipt* and *Return balance* (server preview for every figure), detail drawers (lots, ledger, approval, stock document, journal, print,
  *Retry stock*). Invoice drawer: `OldGoldBlock` (balance per metal, apply fine weight, covered / uncovered per line from the preview),
  read-only `OldGold` tender row in `TenderList`.
- Functions ≤ 30 lines; masked mobile / KYC; cost and carried value only with `inventory.cost.view`; user ids never shown; no new npm package;
  help text per screen; `Check-FrontendRules.ps1` clean.

## 3. Code affected

### 3.1 Within C14

Sales (Domain, Application, Infrastructure, Api), its migrations and PDF templates; App `domains/sales` (pages, components, models, services,
routes); `tests/runtime/OldGold.Tests.ps1` (new, ASCII) and its runner registration; docs listed in §1.

### 3.2 Changes outside C14 scope – **each needs its own approval** (§7)

| Id | Change | Why |
|---|---|---|
| E-C14-1 | **Inventory**: stock types `OldGoldReceipt` (lot per line at the given cost, average pool, movement `OldGoldReceipt`) and `CustomerMetalIssue` (lot weight out at average cost, movement `CustomerMetalIssue`); consumers of `OldGoldReceivedV1` / `OldGoldReturnIssuedV1`; type list and stock document views | Steps 1 and 4 move real metal |
| E-C14-2 | **Contracts**: the six integration events of §2.3 (`Sales/SalesEvents.cs`, `Inventory/InventoryEvents.cs`) and the feed record | Cross-service messages |
| E-C14-3 | **Accounting Configuration**: catalogue + `OLD_GOLD_RECEIVED`, `OLD_GOLD_BALANCE_RETURNED`; `SALES_TAX_INVOICE_POSTED` + optional `OldGoldApplied`, `OldGoldGain`, `OldGoldLoss` (V16); template `JEWELLERY-RETAIL-IND-AS` v2 (2 accounts + rules, V24) | Every account a mapping |
| E-C14-4 | **Reporting**: operational reconciliation check **C** (Sales' Σ carried value of open customer balances ↔ Σ (Cr − Dr) of the accounts mapped to `CustomerMetalPayable`), the Sales source of check D includes `OG` / `OGR`, stock and stock-leg checks include the two new stock types; projections accept tender `OldGold` | Reconciliation stays complete (V25) |
| E-C14-5 | **User Administration**: menu *Sales → Old gold* (order after *Returns*), keys `sales.oldgold.view|create|post|override|return|export|print`; **Workflow**: type `sales.old-gold` in `appsettings.json` | Seeds |
| E-C14-6 | **Configuration**: settings `sales.old-gold.deduction-percent`, `sales.old-gold.cash-payout-limit`, `numbering.old-gold.format`, `numbering.old-gold-return.format` with defaults (V8, V11, V27) | Settings, never constants |
| E-C14-7 | **Runner**: suite `OldGold` in `Invoke-RuntimeTests.ps1` (ValidateSet + dispatch) | Test registration |
| E-C14-8 | **Closed suites** (reported at G3): `EventMapping` EM-01 and `SalesInvoices` SI-00 catalogue 19 → 21; `Stock` type list; `SalesInvoices` tender list; `OperationalReports` / `Phase4Recon` / `Phase4Exit` where they count templates, checks, keys, menu items or Workflow types | Counts change; no assertion weakened |

## 4. Implementation sequence

| Step | Work |
|---|---|
| S0 | Snapshot (`YOA-pre-P4-C14a-…zip`); baseline builds |
| S1 | Contracts, catalogue (all three event changes) and template v2, settings, seeds (E-C14-2/3/5/6); verify Reporting tender handling (F13) |
| S2 | Sales domain + pricing (OG-1 figures), persistence, migration, guards, grants |
| S3 | Receipt use cases, controls (KYC, cash payout, override), Workflow, posting, outbox |
| S4 | Inventory `OldGoldReceipt` (E-C14-1 part 1); answers; `OLD_GOLD_RECEIVED` |
| S5 | App: *Old gold* receipts and balances; print |
| S6 | `OldGold.Tests.ps1` OG-00..08; closed-suite counts; **C14a checkpoint** (builds, frontend checks, full suite with outage tests) → G3-C14a |
| S7 | Invoice application (pricing, save / post, ledger, components), invoice drawer block and prefill |
| S8 | Balance returns Cash / Bank / Gold, Inventory `CustomerMetalIssue`, `OLD_GOLD_BALANCE_RETURNED`; reconciliation check C (E-C14-4) |
| S9 | OG-09..15; closed suites; docs; **C14b checkpoint** → G3-C14b |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases | Notes |
|---|---|---|
| `OldGold` (new) | OG-00..OG-08 (C14a), OG-09..OG-15 (C14b) – `OldGoldExchange.md` §6 | Own company, karigar, customer with and without KYC, board rates of today; worked examples OG-1, EX-1, EX-2 exact to the paisa and the milligram; outage cases with `-IncludeOutageTests` |
| `Phase4Recon` (closed) | + one case: drift on *Old gold payable* detected by check C; matched after undo | Reported as a closed-suite addition |
| Closed suites | E-C14-8 count updates | Each change listed at G3 |
| Complete suite | all, with `-IncludeOutageTests` | Expected ≈ 798 + 17 |

## 6. Verification

Per sub-checkpoint: snapshot → non-incremental Release + Debug builds (0 warnings, 0 errors) → frontend checks (tsc, eslint, `npm run
build`, `Check-FrontendRules.ps1`) → `OldGold` suite → complete suite with outage tests → report → plan §19 and overview rows → wait for G3.
Nothing is committed unless asked.

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| V1 | Checkpoint size | **C14a (receipt, stock, ledger, accounting) and C14b (invoice application, balance return, reconciliation)**, one G1, two G3 | One checkpoint |
| V2 | Owning service | **Sales** (counter process, customer, KYC and cash rules, the invoice that consumes the credit) | Purchasing (it buys metal, but has no customers) |
| V3 | Settlement kinds | **PayOut** (bought for money now) and **MetalCredit** (held by fine weight for an exchange – the user's process) | Also a money credit (advance `AR/…`) – the weight comparison of the process would be lost |
| V4 | Who may sell old gold | **Customers with registration `Consumer` / `Unregistered`**; registered dealers via a supplier bill | Anyone |
| V5 | Walk-in | **PayOut only** (name + mobile); a metal credit needs a named customer | Walk-in credit per mobile |
| V6 | Weight compared | **Fine weight** (pure gold content), so 18K old gold against 22K ornaments is fair | Net weight of the same karat |
| V7 | Valuation | **Fine rate** = basis-purity board rate × 100 ÷ basis purity %, on the document date | The declared karat's board rate |
| V8 | Deduction | **Applied to the weight** (credited fine = fine × (100 − d %)); setting `sales.old-gold.deduction-percent` default **0**; lower per line only with `sales.oldgold.override` | Deduction on the money value |
| V9 | Lot weight | **The whole received net / fine weight goes into the lot**, cost = value; the deduction shows as a gain at melting (C4) | Lot at the credited weight |
| V10 | KYC | **Reuse `sales.kyc.threshold-amount`** on the receipt value (PAN rule for jewellery purchases) | Separate setting |
| V11 | Cash payout limit | **Setting `sales.old-gold.cash-payout-limit` default 10,000 per customer per day** (receipts + returns; Income-tax s.40A(3) – accountant confirmation O-C14-4), 0 = off | Default 0 (off) |
| V12 | GST on the receipt | **None** – inward supply from an unregistered person, no reverse charge; no tax lines (O-C14-1) | Tax resolution through `TaxService` Inward |
| V13 | GST on the invoice | **Full taxable value** – old gold is a tender, not a discount (O-C14-2) | GST on the value net of old gold (setting) |
| V14 | What the credit covers | **Metal value only**, capped at the invoice lines' fine weight; making, value addition, stones, hallmarking, GST in money (process steps 3 / 4) | Up to the invoice total |
| V15 | Covered value | **Pro rata of the line's own metal value** (locked or board rate) | Board rate only |
| V16 | Invoice event change | **Three optional components added to `SALES_TAX_INVOICE_POSTED` v1** (additive; existing rules stay valid) | Event v2 |
| V17 | Balance scope | **Per company + branch + customer + metal** (as the karigar ledger; branch data scopes) | Company-wide per customer |
| V18 | Sales return of an invoice with old gold | **Refund in money / credit note as today; the metal balance is not restored** | Restore the fine weight |
| V19 | Balance return rate | **Fine rate of the return date**; difference to the carried value → *Old gold exchange gain / loss* | Carried (receipt-date) value – no gain / loss |
| V20 | Cancelling posted documents | **Not allowed**; corrections by a balance return or a stock adjustment (posted documents immutable) | Reversal documents |
| V21 | Order link | **Optional, information and invoice prefill**; the lot is not earmarked (metal is fungible by fine weight) | Lot reserved for the order |
| V22 | Approval | **Workflow type `sales.old-gold`** (kinds Receipt / Return, amount); no rule → automatic | Always automatic |
| V23 | Document date | **Today (company time zone), not editable** (as receipts, N3) | Back-dating with a permission |
| V24 | Template | **`JEWELLERY-RETAIL-IND-AS` v2** beside v1 with the two accounts and the new rules (O-C14-3) | Companies map by hand |
| V25 | Reconciliation | **New check C (customer metal payable ↔ GL)** and the new documents in checks D / stock / stock legs, in C14b | Defer to the backlog |
| V26 | Reports | **Deferred**: old-gold register, dashboard tile, Party screen and statement metal balance → backlog | Include in C14b |
| V27 | Numbers | **`OG/{FY:yy-yy}/{SEQ:4}`** receipts, **`OGR/{FY:yy-yy}/{SEQ:4}`** returns, gapless per company + FY | Per branch |

Open items for the client's accountant (recorded in the register, not blocking G1): **O-C14-1** no GST on the URD purchase; **O-C14-2** GST on
the full invoice value; **O-C14-3** template v2 accounts; **O-C14-4** cash payout limit default.

## 8. Risks

| Risk | Mitigation |
|---|---|
| R1 – Two invoices / returns overdraw one balance | Balance row `FOR UPDATE` at posting, re-check; OG-10 parallel case |
| R2 – Carried value drifts from the GL by rounding | Average carried value per fine g, last release takes the exact rest (OGI-R4, OGR-R5); check C proves it |
| R3 – Closed-suite counts break | E-C14-8 listed in advance; reported at G3 |
| R4 – Reporting refuses tender `OldGold` | Verified at S1; projection change inside E-C14-4 |
| R5 – Tax treatment differs from the accountant's view | V12 / V13 isolated in pricing; O-C14-1 / -2 before G3-C14b |
| R6 – Board rate of the basis purity missing on the day | 422 `rate.missing` as invoices; OG-03 |
| R7 – UTC-midnight date caveat in runtime tests (R-C3-d) | Same note as earlier suites |

## 9. Close-out

At each G3: plan §19 row (results, deviations D-C14-n, closed-suite changes), `Phase4_Overview.md` change log, `OldGoldExchange.md` as-built
(AB-C14a-n / AB-C14b-n), `Phase4_Operational_Services.md`. After G3-C14b: Phase 4 *Closed* in the overview and `NEXORA_Implementation_Plan.md`.

## 10. Results

### 10.1 C14a (code complete 2026-12-26 – awaiting G3-C14a)

| Item | Result |
|---|---|
| Builds | `Nexora.slnx` Release and Debug, non-incremental: 0 warnings, 0 errors |
| Frontend | `tsc -b`, `eslint .`, `npm run build`, `Check-FrontendRules.ps1` (0 violations) |
| `OldGold` | OG-00..OG-08 **9/9** with `-IncludeOutageTests` (OG-1 exact: fine rate 14,476.48, net 19.500, fine 17.862, credited 17.683, value 2,55,987.60) |
| Complete suite | Run 1 (`-IncludeOutageTests`): **782 passed, 25 failed, 807 total** – all 25 from three closed-suite expectations C14a changed (EM-01; SO-00 and its cascade SO-01..SO-12; P4-EX-00 and its cascade P4-EX-01..P4-EX-10), fixed in the tests (table below). Re-runs: `EventMapping` 9/9, `SalesOrders` 13/13 (first re-run 12/13: R-C14a-a), `Phase4Exit` 12/12 → **807/807** across run 1 and the re-runs. No product code changed after run 1 |
| Snapshot | `YOA-pre-P4-C14a-20261226-121722.zip` |

**Deviations**

| Id | Deviation | Reason |
|---|---|---|
| D-C14a-1 | Accounting Engine: consumer `OldGoldReceivedAccountingPostedHandler` (+ `AutoPostingPorts` const) | Every accounting contract needs its Engine consumer; the plan said the Engine needs no code |
| D-C14a-2 | V16 (invoice components added to `SALES_TAX_INVOICE_POSTED` v1) is not possible: the catalogue loader ignores same-version changes | C14b publishes `SALES_TAX_INVOICE_POSTED` **v2** and template invoice rules move to v3 |
| D-C14a-3 | Template v2: separate accounts 4970 *Old gold exchange gain* and 7897 *Old gold exchange loss* | Gain and loss are income and expense; one account cannot be both |
| D-C14a-4 | `RequireDrawerAccessAsync` (customer look-ups of the Sales form) also accepts `sales.oldgold.view` | Old-gold clerks may lack order / invoice rights |
| D-C14a-5 | The Sales reconciliation source reader includes old-gold receipts in C14a (plan: V25 in C14b) | The accounting event row exists from C14a; leaving it out would make the D check miss it |
| D-C14a-6 | Inventory number format `numbering.stock-old-gold.format` (`OGS/…`) | The dedicated type needs its own numbering setting (E-C14-1) |
| D-C14a-7 | Old-gold lots are valued **Average** (pool); the lot keeps no own cost (AB-C14a-1) | As the approved design (average pool of the metal); the spec's example listed "cost" on the lot |
| D-C14a-8 | Dev harness (Sample, Development only): contract `OldGoldReceivedV1` added for OG-07's refusal | Test infrastructure, as for SR-08 |

**Risk observed**

| Id | Risk | Proposal |
|---|---|---|
| R-C14a-a | SO-03 "confirm twice" failed once (12/13) with `concurrency_conflict` instead of `sales.status_invalid`: the asynchronous `SalesJobOrderCreatedV1` answer for WO-1's karigar (C8b) changes the order between the test's read and its second confirm. Pre-existing timing, not C14a code; passed on the next re-run and in every earlier full run | **Closed (G3-C14a hold, item 1):** SO-03 waits until WO-1's job-order status leaves `Pending` before the second confirm (test only); SalesOrders 10/10 runs 13/13 (§10.2) |

**Closed suites changed (reported at G3-C14a)**

| Suite | Change |
|---|---|
| `CustomerReceipts` CR-00, `SalesInvoices` SI-00, `SalesReturns` SR-00 | Catalogue count 19 → 21 (the two old-gold events) |
| `EventMapping` EM-01 | Catalogue count 19 → 21 |
| `SalesOrders` SO-00 | `sales` table list + `customer_metal_balances`, `customer_metal_ledger`, `old_gold_receipt_lines`, `old_gold_receipts` |
| `Phase4Exit` P4-EX-00 | Mapping set applied without a version is v2: company-wide rules 100 → 108 |
| `Phase4Recon` RC-00..RC-05 | Template v2 is the current version: listed / previewed / applied counts 25 / 14 / 100 / 17 → 28 / 17 / 108 / 19; RC-03 conflict plan 13/11/1 · 91/1/8 → 16/11/1 · 99/1/8; `$rcNewCodes` + 21301, 4970, 7897; `$rcSetEvents` + the two old-gold events. The v1 stored-template check is unchanged |

### 10.2 G3-C14a on hold – follow-up (2026-12-26) – **G3-C14a approved 2026-12-26**

User: "G3-C14a: on hold. The changed expected values in closed suites are accepted in principle." Six items; nothing committed, C14b not started.

**1. SO-03 wait fix (test only).** `SalesOrders.Tests.ps1` SO-03 waits until WO-1's job-order status leaves `Pending` before "confirm twice". SalesOrders run 10 times with `-IncludeOutageTests`: **10/10 runs 13/13**, SO-03 passed in every run.

**2. Tests for branch scope, the outbox fix and the duplicate-request fix**

| Area | Existing tests | Added |
|---|---|---|
| Branch scope | P4-EX-09 (X9, every operational OpenAPI operation, B2 user sees no B1 row); PM-10, ST-12, PB-10, JW-10, MS-06, SO-06, SI-07, CR-10, SR-09, OR-08, DB-06, FR-30, EX-09; OG-06 (B1 receipt 404 / not enterable for the B2 user) | **OG-09** old-gold receipts: B2 user enters and posts a B2 receipt; list and balances show no B1 row; a B1 receipt's detail, update, preview, post, cancel and retry stock 404; a B1 balance ledger 404; B1 receipt / B1 form 403 |
| Outbox fix (C13 fix 2, `EfOutboxUnitOfWork`) | **RC-17** (forced reconciliation failure: run Failed, exactly one Failed audit, no differences – it fails without the fix) | – |
| Duplicate-request fix (C13 fix 3, Engine post / reverse) | PE-03 (parallel posts), PE-08 (parallel reverses): behaviour only, the window cannot be hit on demand | **PE-12** forces the window: a deferred trigger holds request A at its commit, a lock session makes request B read the journal only after A committed. With the fix: 200 / 200, same number and reversal. **Proof:** with the post re-check removed PE-12 failed (B 409 `journal.not_approved`); with the reverse re-check removed it failed (B 409 `journal.not_reversible`); source restored byte for byte, Engine rebuilt 0 warnings / 0 errors |

**3. The 25 failures of run 1** – see the table under §10.1 "Complete suite" and the report: EM-01 (1), SO-00..SO-12 (13), P4-EX-00..P4-EX-10 (11).

**4. D-C14a-7 worked example** – `Phase4_C14a_AverageCost_Example.md` (figures from OG-11: bought 5.496 g fine for ₹71,600.67 against a pool average of ₹14,415.38 / g; issued at ₹77,720.44; pool = GL at each step). **OG-11** asserts it in every run. Awaiting the accountant.

**5. Cash payout limit across branches.** `OldGoldRepository.CashPaidOutAsync` sums cash PayOut receipts (Submitted or Posted) of the company for the customer (walk-in: the mobile) on the day with the data scope ignored, so every branch counts. **OG-10** proves it: C3 paid in cash at B1, then at B2 → 422 `sales.old_gold.cash_limit` naming the B1 cash; a walk-in mobile paid at B1 is refused at B2.

**6. Complete suite, one run with `-IncludeOutageTests`:** **811 passed, 0 failed, 811 total** (807 + PE-12 + OG-09..OG-11), every test in the one run, after all the changes above

**Closed suites changed by this follow-up:** `SalesOrders` SO-03 (wait), `Posting` PE-12 (new case).

### 10.3 C14b (code complete 2026-12-27 – **G3-C14b approved 2026-12-27**, follow-up §10.4)

Scope S7–S9 as planned; as-built and deviations in `OldGoldExchange.md` §8 (D-C14b-1, AB-C14b-1..12).

**Tests:** `OldGold.Tests.ps1` OG-12..OG-17 (+ OG-18 with `-IncludeOutageTests`) – the §6 C14b rows renumbered (AB-C14b-1). Suite run: **17/17** without outage tests; **19/19** with `-IncludeOutageTests`. Worked figures: EX-1 tender 2,55,984.30, carried 2,55,987.60, gain 3.30; EX-2 tender 1,98,900.00, carried 1,98,906.84, gain 6.84, rest 3.943 g / 57,080.76; cash return 3.943 g at fine 14,514.51 = 57,230.71, loss 149.95, `OGR/…/0001`; gold return 3.943 g (lot 3.963 g at 99.5 %) `OGR/…/0002`, `CMI/…/0001`, carried 57,080.76, cost at the pool average 56,142.82, gain 937.94; check C carried values = GL 2141.

**Defects found by the runs and fixed:** `SALES_TAX_INVOICE_POSTED` v2 description longer than the catalogue column (1,000) – the loader rolled back the whole file, the old-gold components were unknown; shortened to 934. Return validation codes answered 422 – mapped to 400 on their field (AB-C14b-10).

**Closed suites changed:** `OldGold` OG-00 (table list includes the two return tables); `Phase4Recon` RC-00..RC-03 and RC-05 counts for template v3 (108 → 112, conflict preview 99 → 103 rules to add, kept-rule apply 107 → 111, listed version 2 → 3), RC-12 status list with `C:Matched`, new **RC-08b** (check C matched at zero, a 40.00 drift on 21301 detected, repaired); `Phase4Exit` P4-EX-00 (112 rules, v3) and the X6 run assert (C counter); `SalesOrders` SO-00 (table list includes the two return tables – the same expectation as OG-00).

**Checkpoint (2026-12-26 / 27):** snapshot `YOA-pre-P4-C14b-G3-20261226-222802.zip` (2,170 files). Full non-incremental Release and Debug builds 0 warnings / 0 errors. Frontend: `tsc` clean, `eslint src` clean, `npm run build` ok, `Check-FrontendRules.ps1` 769 files / 0 violations.

| Run | Result |
|---|---|
| Complete suite, run 1 (`-IncludeOutageTests`, 22:31–00:38) | **805 passed, 14 failed, 819 total** – SO-00 (sales table list without the two return tables) and its cascade SO-01..SO-12; OG-18 (test expected a *bank* return to post with the Engine stopped – it is refused 503 by design, as SO-12's advance, because a bank return re-checks its account through the Engine on post) |
| Test fixes (test code only) | SO-00 table list; OG-18 Engine-stopped step follows `OldGoldExchange.md` §6 row b – a **gold** return posts, is issued with accounting *Pending* and is journalled after the restart; the bank return is now proved 503 and still an unnumbered draft, then posted and journalled after the restart |
| Re-runs | `SalesOrders` **13/13**, `OldGold` **19/19** (both with `-IncludeOutageTests`) |
| Complete suite, run 2 (`-IncludeOutageTests`, 00:56–03:04) | **819 passed, 0 failed, 819 total** – every test in one run. No product code changed after run 1 |

### 10.4 G3-C14b follow-up (2026-12-27) – **G3-C14b approved 2026-12-27**

User: "G3-C14b: accepted in principle, final approval after items 1-5." Product code changed (Reporting only); the complete suite ran **without** `-IncludeOutageTests` on the user's instruction ("no need to outage tests"). As built: `OldGoldExchange.md` AB-C14b-13..17.

| Item | Answer | Test |
|---|---|---|
| 1 – gold return posted in Sales, missing / wrong in Inventory | Missing: check **K** (Sales stock leg *Failed* / *Pending*). Wrong value: check **S**, now including `OldGoldStockComponents` (optional slots). Missing journal: check **D** | OG-18 (`legdocs-Sales` lists the Failed return, gone after retry); **RC-08c** |
| 2 – check C when 2141 or its mapping is missing | New difference kind `CustomerMetalMapping` – C is never Matched while an old-gold slot has no active rule (migration `OperationalOldGoldMapping`, label *Old-gold mapping missing*) | **RC-08d** |
| 3 – cash limit adds purchases and cash returns, per customer, all branches | Confirmed (`CashPaidOutAsync`) | **OG-19** |
| 4 – CR-08 across branches; walk-in without mobile | CR-08 extended (test only). Old-gold cash payout to a walk-in without mobile refused 400 `walk_in_details`. Sales-return cash refund to a walk-in is not refused (bounded by that invoice's cash) – open for decision | CR-08; OG-02 |
| 5 – old gold on an invoice made from an order | Added | **OG-20** |

**Closed suites changed:** `Phase4Recon` new RC-08c, RC-08d; `CustomerReceipts` CR-08 extended; `OldGold` OG-18 extended, new OG-19, OG-20.

| Run | Result |
|---|---|
| Builds (non-incremental) | Debug and Release 0 warnings / 0 errors; GrpcProbe ok |
| Frontend (re-run 09:40 on the combined tree) | `tsc`, `eslint src` clean; `npm run build` ok; `Check-FrontendRules.ps1` 769 files / 0 violations |
| Affected suites (`-IncludeOutageTests`) | `Phase4Recon` **23/23**, `CustomerReceipts` **12/12**, `OldGold` **21/21** |
| Complete suite, no outage tests (09:36–11:08) | **766 passed, 0 failed, 766 total** – one run; outage-only tests (e.g. OG-18) not included |

Snapshot `YOA-pre-P4-C14b-G3b-20261227-072634.zip`. Note: another Claude session changed Reporting `ReportForm.cs`, App report screens, `OperationalReports.Tests.ps1` and `docs/sprints/OperationalReports.md` at 07:18–07:20; the snapshot, the builds and the complete run include those changes.

### 10.5 Check C "not applicable" (2026-12-27, after G3-C14b) – awaiting approval

User: a company that does not use old gold must not show Drift. As built: `OldGoldExchange.md` AB-C14b-18. Plan approved with: RC-08d changed (its Drift assertions kept in the new tests), payable account through the mapping rules incl. deactivated ones (gap accepted), reconciliation screen only; conditions a–d (incomplete set-up named, activity incl. paid-at-once and cancelled / reversed documents, existing runs unchanged, restart Sales before Reporting).

**Product changes:** Sales `CustomerMetalLedger.GetBalances` field `optional bool has_activity` (`OldGoldRepository.HasActivityAsync`); Reporting `CustomerMetalCheck` decision, information kind `CustomerMetalNotApplicable`, run flag `customer_metal_applicable`, card status `NotApplicable`, missing activity answer → run Failed `dependency_unavailable`; migration `OperationalCustomerMetalNotApplicable` (kind constraint; column default **true**, so existing runs keep their results); App: neutral *Not applicable* tag (card), "n/a" (runs table C column), drawer, help text. Setup guide: restart Sales before Reporting.

**Closed suite changed:** `Phase4Recon` RC-08d (incomplete set-up, no activity → Not applicable naming the two missing slots; was Drift), new RC-08e (no mapping, no activity → "Old gold is not used by this company."; a 40.00 balance on 21301 → Drift, mapping + value differences; reversed → Not applicable), new RC-18 (one old-gold receipt of C1 paid at once by bank – no ledger row, no balance – with every slot unmapped → Drift naming the four slots).

| Run | Result |
|---|---|
| Builds (non-incremental Debug), GrpcProbe | 0 warnings / 0 errors |
| Frontend | `tsc`, `eslint src` clean; `npm run build` ok; `Check-FrontendRules.ps1` 769 files / 0 violations |
| `Phase4Recon` (`-IncludeOutageTests`, 15:11–15:23) | **25/25** (23 + RC-08e, RC-18) |
| `OperationalReports` (`-IncludeOutageTests`, 15:24–15:34) | **25/25** |
| Complete suite | **Not run – the user's instruction** ("no need" for the complete suite). Expected total with outage tests: 819 + 4 (G3-C14b follow-up) + 2 = 825; the other session added no OperationalReports test |

© 2026 NEXORA · admin@nexroa.com
