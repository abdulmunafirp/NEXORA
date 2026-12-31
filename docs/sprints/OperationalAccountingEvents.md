This file defines the **Operational Accounting Events, the seeded mapping set "Jewellery retail (Ind AS)" and the operational reconciliation** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C11 (Sprint 23), sub-checkpoints **C11a** (seeded mapping set "Jewellery retail (Ind AS)", apply in one step) and **C11b** (operational reconciliation: documents ↔ journals, stock ↔ GL, karigar metal payable ↔ GL, open items ↔ control accounts, stock legs, job-work accrual) – `Phase4_C11_Task_Plan.md` O1 |
| Services | **Accounting Configuration** (mapping-set templates, apply, `MappingResolver.ListTargets`), **Reporting** (operational reconciliation runs, screen), **Accounting Engine** (`LedgerFeed` read RPCs), **Sales**, **Purchasing**, **Inventory** (read-only reconciliation RPCs); configuration changes in Identity (service-client keys) and User Administration (menu) |
| Depends on | `Phase4_Overview.md` §4, `AccountingEventMapping.md` (catalogue, rules, specificity, simulate), `ChartOfAccounts.md` §1.5 (templates, `STANDARD-IND-AS`, chart profile), `PostingEngine.md`, `ReportingProjections.md` (reconciliation runs, grace, outage rule), `StockManagement.md` (valuation, average pools, karigar locations), `KarigarJobWork.md` (owed metal value), `ReceivablesPayables.md` (open items), the sprint files of C5–C10 (event components) |
| Client screens | None. The *Apply mapping set* modal sits on the existing *Event mappings* screen; the reconciliation screen follows the Phase 3 *Reporting status → Reconciliation runs* layout |
| Decisions | P4-Q8 (metal payable), P4-Q12 / P4-Q13 (one invoice event, components to one revenue account), plan §8.2 / §8.3 item 5 / §14 X4, X6; C11 decisions O1–O32 in `Phase4_C11_Task_Plan.md` §7 |
| Status | **Written 2026-12-24, approved at G1-C11 (2026-12-24).** Physical design: `Phase4_Database_Design.md` §24–§25 |
| Not in this file | Dashboard tiles (moved to C12 with the operational projections – O25, alternative in §5); operational reports and registers (C12, `OperationalReports.md`); new accounting events (none – the catalogue of 19 is complete for Phase 4); Docker / IIS wiring (O30) |

---

## 1. Concepts and the catalogue as built

### 1.1 Concepts

| Term | Meaning |
|---|---|
| **Mapping-set template** | A versioned, file-defined set of accounts and mapping rules for a chart standard, loaded at start-up (as the chart templates). Read-only data; never edited per company |
| **Apply a mapping set** | One atomic step that creates the template's missing ledger accounts in the company's chart and the template's rules for every event slot the company has not mapped yet. Afterwards the rules are ordinary rules (edit, deactivate, add conditions) |
| **Event slot** | (event code, component, side) of a company-wide rule – no branch, party-category, payment-method or item-category condition |
| **Operational reconciliation run** | A Reporting run per company that compares what the operational services hold with what the Accounting Engine posted, in six checks (§3.1 – D, S, M, O and K with a drift verdict, J as information), and stores the differences |
| **Accounting source event** | One row of `sales_accounting_events`, `purchase_accounting_events` or `stock_accounting_events` – one accounting event sent to the Engine, keyed by its `event_id` (= the Engine's `SourceEventId`) |

### 1.2 Accounting events (catalogue `accounting-events.json`, unchanged in C11)

Nineteen definitions, all v1, posting policy `AutoPost`. C11 adds none and changes none (O3). The two Phase 2B events are not in the mapping set.

| Event | Publisher | Built in | In the set |
|---|---|---|---|
| `CUSTOMER_ADVANCE_RECEIVED`, `SUPPLIER_ADVANCE_PAID` | Sales, Purchasing | 2B / C8 / C6 | yes |
| `SALES_INVOICE_POSTED`, `PURCHASE_INVOICE_POSTED` (Phase 2B documents) | Sample harness | 2B | **no** (O4) |
| `STOCK_ADJUSTMENT_POSTED`, `METAL_LOSS_POSTED` | Inventory | C4 | yes |
| `PURCHASE_BILL_POSTED`, `SUPPLIER_PAYMENT_MADE`, `PURCHASE_RETURN_POSTED` | Purchasing | C5 / C6 | yes |
| `JOBWORK_METAL_ISSUED`, `JOBWORK_METAL_RECEIVED`, `METAL_SETTLEMENT_POSTED` | Purchasing | C7 | yes |
| `SALES_ORDER_CANCELLED`, `SALES_TAX_INVOICE_POSTED`, `CUSTOMER_RECEIPT_RECEIVED`, `CUSTOMER_REFUND_PAID`, `SALES_RETURN_POSTED` | Sales | C8–C10 | yes |
| `STOCK_ISSUED_FOR_SALE`, `STOCK_RETURNED_FROM_SALE` | Inventory | C9 / C10 | yes |

Account roles stay `PartyControl` and `BankAccount` (plan §8.2 roles `InventoryByCategory`, `CardClearing`, `UpiClearing`, `MetalPayable` were replaced by the item-category condition (IM-D2), tender bank / cash accounts (M12) and fixed-account rules (KJ-D4); O5).

## 2. Seeded mapping set "Jewellery retail (Ind AS)" (C11a)

### 2.1 Template

| Item | Value |
|---|---|
| Code / version | `JEWELLERY-RETAIL-IND-AS` v1 |
| Name | Jewellery retail (Ind AS) |
| Chart standard | `STANDARD-IND-AS` (the company's chart profile must name it – O7) |
| File | `Nexora.AccountingConfig.Api/Templates/mapping-jewellery-retail-ind-as.json`, listed in `MappingSets:TemplateFiles`; same-or-lower version skipped, higher version added beside the older one (O8) |
| Content | 25 accounts (11 from `STANDARD-IND-AS`, 14 new – §2.2) and **100 company-wide rules** over 17 events (§2.3) |

All account choices are **proposals to be confirmed by the client's accountant before G3-C11a** (O9); they are data in the file, never code.

### 2.2 Accounts

Existing `STANDARD-IND-AS` accounts used by the set: 1114 Stock-in-trade, 1161 / 1162 / 1163 GST input credit CGST / SGST / IGST,
2117 Accrued expenses, 2131 / 2132 / 2133 GST output CGST / SGST / IGST, 4100 Sale of products, 4200 Sale of services, 4300 Other operating revenue.

New accounts (created when the code is free):

| Code | Name | Group (template code) | Used for |
|---|---|---|---|
| 1116 | Stock with job workers | 1110 Inventories | metal at karigars (P4-Q8) |
| 1166 | GST input credit - UTGST | 1160 Other current assets | purchase UTGST |
| 1167 | GST input credit - cess | 1160 | purchase cess |
| 2137 | GST output - UTGST | 2130 Other current liabilities | sales UTGST |
| 2138 | GST output - cess | 2130 | sales cess |
| 2139 | Metal payable - job workers | 2130 | owed metal at the receipt-date rate (P4-Q8) |
| 4950 | Metal settlement gain | 4900 Other income | fine-gold settlement gain |
| 4960 | Discount received | 4900 | supplier early-payment discount |
| 5310 | Cost of goods sold | 5000 Cost of materials and goods | COGS of sold pieces (perpetual inventory) |
| 7891 | Discount allowed | 7800 Other expenses | settlement discount on customer receipts |
| 7892 | Rounding off | 7800 | round-off on invoices, returns, bills |
| 7893 | Melting loss and stock adjustments | 7800 | melt loss, stock count differences |
| 7894 | Metal settlement loss | 7800 | fine-gold settlement loss |
| 7896 | Purchase price variance | 7800 | debit-note price variance |

Every new account: posting allowed, active, no control kind, currency = base currency, created by the applying user (audited as a normal
account creation and published as `LedgerAccountCreatedV1`).

### 2.3 Rules (all company-wide, `Fixed` unless a role is named)

| Event | Component → side → account |
|---|---|
| `CUSTOMER_ADVANCE_RECEIVED` | Amount Dr *BankAccount*; Amount Cr *PartyControl* |
| `SUPPLIER_ADVANCE_PAID` | Amount Dr *PartyControl*; Amount Cr *BankAccount* |
| `STOCK_ADJUSTMENT_POSTED` | Increase Dr 1114, Cr 7893; Decrease Dr 7893, Cr 1114 |
| `METAL_LOSS_POSTED` | InputCost Cr 1114; OutputCost Dr 1114; MeltLoss Dr 7893 |
| `PURCHASE_BILL_POSTED` | MetalValue, JewelleryValue, StoneValue Dr 1114; ServiceCharges Dr 2117 (clears the job-work accrual, KJ-D3); CGST Dr 1161; SGST Dr 1162; UTGST Dr 1166; IGST Dr 1163; Cess Dr 1167; RoundOffDebit Dr 7892; RoundOffCredit Cr 7892; Gross Cr *PartyControl* |
| `SUPPLIER_PAYMENT_MADE` | Paid Dr *PartyControl*, Cr *BankAccount*; EarlyDiscount Dr *PartyControl*, Cr 4960 |
| `PURCHASE_RETURN_POSTED` | Gross Dr *PartyControl*; MetalValue, JewelleryValue, StoneValue Cr 1114; ServiceCharges Cr 2117; PriceVarianceDebit Dr 7896; PriceVarianceCredit Cr 7896; CGST Cr 1161; SGST Cr 1162; UTGST Cr 1166; IGST Cr 1163; Cess Cr 1167; RoundOffDebit Dr 7892; RoundOffCredit Cr 7892 |
| `JOBWORK_METAL_ISSUED` | MetalIssued Dr 1116, Cr 1114; MetalReturned Dr 1114, Cr 1116 |
| `JOBWORK_METAL_RECEIVED` | PieceValue Dr 1114; MetalConsumed Cr 1116; MetalOwed Cr 2139; JobWorkCharges Cr 2117 |
| `METAL_SETTLEMENT_POSTED` | PayableSettled Dr 2139; InventoryIssued Cr 1114; SettlementGain Cr 4950; SettlementLoss Dr 7894 |
| `SALES_ORDER_CANCELLED` | AdvanceRefunded Dr *PartyControl*, Cr *BankAccount*; AdvanceForfeited Dr *PartyControl*, Cr 4300 |
| `SALES_TAX_INVOICE_POSTED` | MetalValue, ValueAddition, MakingCharges, StoneValue, HallmarkCharges Cr 4100 (P4-Q13); ServiceCharges Cr 4200; Discount Dr 4100 (trade discount reduces revenue, Ind AS 115); CGST Cr 2131; SGST Cr 2132; UTGST Cr 2137; IGST Cr 2133; Cess Cr 2138; RoundOffDebit Dr 7892; RoundOffCredit Cr 7892; Gross Dr *PartyControl*; Tendered Dr *BankAccount*, Cr *PartyControl* |
| `STOCK_ISSUED_FOR_SALE` | CostOfSales Dr 5310; InventoryIssued Cr 1114 |
| `CUSTOMER_RECEIPT_RECEIVED` | Received Dr *BankAccount*, Cr *PartyControl*; Discount Dr 7891, Cr *PartyControl* |
| `CUSTOMER_REFUND_PAID` | Refunded Dr *PartyControl*, Cr *BankAccount* |
| `SALES_RETURN_POSTED` | MetalValue, ValueAddition, MakingCharges, StoneValue, HallmarkCharges Dr 4100; Discount Cr 4100; CGST Dr 2131; SGST Dr 2132; UTGST Dr 2137; IGST Dr 2133; Cess Dr 2138; RoundOffDebit Dr 7892; RoundOffCredit Cr 7892; Gross Cr *PartyControl*; Refunded Dr *PartyControl*, Cr *BankAccount* |
| `STOCK_RETURNED_FROM_SALE` | InventoryReturned Dr 1114; CostOfSalesReversed Cr 5310 |

Rule count per event: 2, 2, 4, 3, 12, 4, 14, 4, 4, 4, 4, 17, 2, 4, 2, 16, 2 = **100** (corrected in C11a from 101: the `SALES_TAX_INVOICE_POSTED` count was mis-added as 18). Every required component of the 17 events gets a
company-wide rule, so each event is *Complete* after the apply (gaps 0). Item categories stay on one inventory account (1114); a company that
keeps bullion or stones apart adds item-category rules afterwards (O10).

### 2.4 Business rules

| # | Rule |
|---|---|
| MS-R1 | The company's chart profile must be `STANDARD-IND-AS` (any version); otherwise 409 `mapping_set.chart_mismatch`. An empty chart → 409 `mapping_set.chart_missing` (apply the chart template first) |
| MS-R2 | An existing account with a template code is **used** when it is a posting account, active, and of the template line's account type; otherwise it is a **conflict** (`account_type_differs`, `account_inactive`, `not_posting`, `is_group`). A missing code is **created** under the template group; a missing group is a conflict (`group_missing`) |
| MS-R3 | A template rule is **added** when the company has no active company-wide rule for its slot; it is **kept** (skipped) when one exists, whatever its target. Conditional rules are never touched or counted. A rule whose target would be refused by the normal rule validation (`EnsureValidAsync`) is a conflict |
| MS-R4 | Any conflict → 409 `mapping_set.conflicts` with the list; nothing is created. The user fixes the chart or rules and previews again |
| MS-R5 | Apply is **atomic** (one transaction + outbox): accounts, rules, the application record and one audit `accounts.mapping-set.applied` (template, version, accounts created, rules added, rules kept); each created account publishes `LedgerAccountCreatedV1` and each added rule `AccountingMappingChangedV1` as today |
| MS-R6 | Apply is **idempotent**: applying again adds what is missing and reports the rest as kept / used (a second apply of an unchanged company adds nothing and is still recorded and audited) |
| MS-R7 | Concurrency: one apply per company at a time (row lock on the company's chart profile); a concurrent apply waits and then finds the slots taken |
| MS-R8 | The preview (`GET …/preview`) runs the same checks without writing and returns accounts to create / used / conflicts and rules to add / kept / conflicts |
| MS-R9 | Party control accounts and Engine bank / cash accounts are **not** created by the set: parties must carry control accounts (1131 / 2121 / 2122 in `STANDARD-IND-AS`) and each bank / cash account must point at its ledger (1141 / 1142); the preview lists this as information, not as a conflict |

## 3. Operational reconciliation (C11b)

### 3.1 Checks

| Check | Compares | Difference kinds |
|---|---|---|
| **D – documents ↔ journals** | every accounting source event of Sales, Purchasing and Inventory whose document date is in the run window, with the Engine's processed events and automatic journals of those source modules | `EventMissing` (a posted document needing accounting has no source event), `JournalMissing` (source event older than the pending age, Engine has no processed row), `AnswerMissing` (Engine Posted, source still Pending), `StatusMismatch` (both answered but journal id or outcome differ), `JournalWithoutDocument` (Engine automatic journal of a Sales / Purchasing / Inventory module whose `SourceEventId` the module does not know), `DuplicateJournal` (more than one posted automatic journal for one module + document type + document id + event code) |
| **S – stock ↔ GL** | Inventory's current total stock value (pieces at cost, specific lots at open cost, average lots at the metal pool's value – every location, including karigar, in-transit and melting locations) with Σ current GL balance of the **stock accounts** | `StockValue` (one row: expected, GL, difference) + information rows per stock account and per location type |
| **M – metal payable ↔ GL** | Purchasing's Σ `karigar_metal_balances.owed_value` with Σ current GL balance of the **metal payable accounts** | `MetalPayable` |
| **O – open items ↔ control accounts** | per account with party lines: GL balance of party lines = Σ signed open amount of open items; party-less lines on control accounts | `OpenItems` (per account) |
| **K – stock legs** | posted Sales / Purchasing documents whose stock leg (Inventory answer) is `Pending` for longer than the pending age or `Failed`: sales invoices, sales returns, supplier bills (*Stock receipt pending*, `SupplierBills.md` §1), purchase returns (`SupplierBills.md` §2), metal issues / returns, job receipts, metal settlements | `StockPending`, `StockFailed` (document, status, reason) |
| **J – job-work accrual** (information) | Purchasing's Σ job-work charges accrued by posted job receipts − Σ service charges of posted supplier bills of the same karigars, per karigar and in total, beside Σ current GL balance of the **accrual accounts** (`KarigarJobWork.md` §1.4: *"the accrual account is reconciled in C11"*) | information rows `JobWorkAccrual` (total, GL) and `UnbilledJobWork` per karigar |

**Stock accounts** = the distinct fixed ledger accounts of the company's rules (active **and** inactive – history counts) for the configured stock
components; **metal payable accounts** likewise for the configured payable components (O15). Defaults in
`Reporting:OperationalReconciliation:StockComponents` / `MetalPayableComponents`:

| Kind | (event, component, side) |
|---|---|
| Stock | `STOCK_ISSUED_FOR_SALE` InventoryIssued Cr · `STOCK_RETURNED_FROM_SALE` InventoryReturned Dr · `PURCHASE_BILL_POSTED` MetalValue / JewelleryValue / StoneValue Dr · `PURCHASE_RETURN_POSTED` MetalValue / JewelleryValue / StoneValue Cr · `JOBWORK_METAL_ISSUED` MetalIssued Dr and Cr, MetalReturned Dr and Cr · `JOBWORK_METAL_RECEIVED` PieceValue Dr, MetalConsumed Cr · `METAL_SETTLEMENT_POSTED` InventoryIssued Cr · `STOCK_ADJUSTMENT_POSTED` Increase Dr, Decrease Cr · `METAL_LOSS_POSTED` InputCost Cr, OutputCost Dr |
| Metal payable | `JOBWORK_METAL_RECEIVED` MetalOwed Cr · `METAL_SETTLEMENT_POSTED` PayableSettled Dr |
| Job-work accrual (`AccrualComponents`) | `JOBWORK_METAL_RECEIVED` JobWorkCharges Cr |

The accrual account also holds other accrued expenses (2117 *Accrued expenses* in the set, plus manual accruals), and supplier bills are not
linked to job receipts (C7). Check J is therefore **information only** (O32): it shows Purchasing's unbilled job work per karigar and in
total beside the GL balance of the accrual accounts, and never makes a run *Drift* on its own.

An account in two of the stock / payable sets, or a stock / payable component with no fixed rule at all, makes the run **Failed** with the reason
(`reconciliation.accounts_ambiguous`, `reconciliation.accounts_missing`) – no drift is claimed on a configuration the run cannot read.

### 3.2 Business rules

| # | Rule |
|---|---|
| OR-R1 | Stock and metal payable are compared **as one company total each** (O17). The average metal pool is company-wide and revalues lots in every location and category, so per-account or per-category splits are shown as information only; per-branch splits are not compared (stock transfers between branches post no journal) |
| OR-R2 | Balances are **current** (every posted GL row, every date; Inventory and Purchasing now). The document check uses the run window on document date (manual: from / to, default first day of the current financial year → today; scheduled: the last `LookbackDays`) |
| OR-R3 | **In-flight work is not drift:** source events younger than `PendingAgeSeconds` are ignored; the run compares twice, `GraceSeconds` apart, and keeps only differences present in both passes (same rule as Phase 3, `ReportingProjections.md`) |
| OR-R4 | **Failed on both sides is not drift:** a source event `Failed` with an Open Engine posting exception is counted in the run's `open_exceptions` (with a link to *Posting exceptions*); its amounts explain stock / payable differences, which are still listed |
| OR-R5 | Any source unavailable (Engine, Accounting Configuration, Inventory, Purchasing, Sales) → run **Failed** with the reason, no differences stored, company status unchanged (as RB-08) |
| OR-R6 | Outcomes: `Running` → `Matched` / `Drift` / `Failed`; one Running run per company (`409 reconciliation.running`); at most `MaxDifferences` rows (the run records that it was cut short) |
| OR-R7 | Audit `reports.operational-reconciliation.completed` on every manual run and on any Drift or Failed scheduled run (counts per check, outcome); a Matched scheduled run is not audited |
| OR-R8 | Company-wide only: the user's data scope must cover every branch of the company, otherwise 403 `data_scope.denied` (stock and GL totals are company figures) |
| OR-R9 | Reporting **reads only**: it never changes a document, journal, open item, stock row or ledger row, and it never repairs (no automatic re-sync – differences need an accountant) |
| OR-R11 | Drift verdict: differences of checks D, S, M, O and stock-leg rows of K make the run *Drift*; J rows and the S information rows (`StockAccount`, `StockLocation`) never do |
| OR-R10 | Amounts in differences are totals per document / account; **no piece cost** is returned. Stock totals are GL figures, so `reports.reconciliation.view` is enough (O20) |

### 3.3 Run flow

1. Claim the run (`Running`, unique per company); read the configuration (§3.1) and the stock / payable account sets from Accounting
   Configuration (`MappingResolver.ListTargets`).
2. Pass 1: D (source events from the three services, Engine source events), S (Inventory valuation total, Engine balances), M (Purchasing
   owed value, Engine balances), O (Engine open-item verification), K (stock legs from Sales and Purchasing), J (Purchasing job-work balances,
   Engine balances).
3. Wait `GraceSeconds`; pass 2; keep differences present in both passes (key: check + kind + event id / account id).
4. Store the differences, counts per check, `open_exceptions`, `pending_events`; outcome; audit (OR-R7).

### 3.4 Configuration (`Reporting:OperationalReconciliation`, validated at start-up)

| Key | Default | Runtime harness |
|---|---|---|
| `IntervalMinutes` (0 = scheduled runs off) | 1440 | 0 |
| `CompaniesPerPass` | 1 | 1 |
| `LookbackDays` | 35 | 35 |
| `PendingAgeSeconds` | 900 | 30 |
| `GraceSeconds` | 60 | 3 |
| `MaxDifferences` | 500 | 500 |
| `RunRetentionDays` | 90 | 90 |
| `StockComponents`, `MetalPayableComponents`, `AccrualComponents` | §3.1 | §3.1 |

## 4. API, permissions, screens

### 4.1 Accounting Configuration (`/api/v1/accounts/events/…`, existing gateway route)

| Method / route | Permission | Purpose |
|---|---|---|
| GET `mapping-sets` | `accounts.event.view` | templates (code, version, name, chart standard, counts) + the company's applications |
| GET `mapping-sets/{code}/preview?version=` | `accounts.event.view` | MS-R8 |
| POST `mapping-sets/{code}/apply` `{ version }` | **`accounts.event.apply-template`** (new) | MS-R1..R7; 200 with the summary |
| gRPC `MappingResolver.ListTargets(org, slots[])` | `accounts.event.resolve` (service token; a user keeps the rules of `Resolve`, AB-C11b-15) | distinct fixed ledger accounts (active and inactive rules) per slot |

### 4.2 Reporting (`/api/v1/reports/operational-reconciliation/…`)

| Method / route | Permission | Purpose |
|---|---|---|
| POST `runs` `{ from?, to? }` | **`reports.reconciliation.run`** (new) | 202 with the run id (OR-R6, OR-R8) |
| GET `runs?page&outcome` | **`reports.reconciliation.view`** (new) | runs of the company |
| GET `runs/{id}?check&page` | `reports.reconciliation.view` | run with counts and paged differences |
| GET `status` | `reports.reconciliation.view` | last run per check, open exceptions, pending events |

### 4.3 Read RPCs for the run (service tokens; new service-only keys held by `nexora-reporting`)

| Service | RPC | Key |
|---|---|---|
| Sales, Purchasing, Inventory | `AccountingSourceLedger.ListEvents(org, from, to, page)` – source events (event id, code, document type / id / number / date, unit, status, journal id / number, reason) and posted documents that need accounting but have no source event; `AccountingSourceLedger.ListStockLegs(org, older_than)` – posted documents with stock leg `Pending` / `Failed` (Sales, Purchasing; Inventory answers empty) | `sales.accounting.reconcile`, `purchasing.accounting.reconcile`, `inventory.accounting.reconcile` |
| Inventory | `StockValuation.GetTotals(org)` – total value per location type and per item category (average pools allocated by fine weight, the last row taking the remainder, so the rows add up to Σ pools exactly) | `inventory.accounting.reconcile` |
| Purchasing | `JobWorkLedger.GetBalances(org)` – Σ owed metal value (per branch and metal) and, per karigar, job-work charges accrued by job receipts and service charges billed | `purchasing.accounting.reconcile` |
| Engine | `LedgerFeed.GetSourceEvents(org, modules, from, to, page)`, `LedgerFeed.GetAccountBalances(org, account_ids)`, `LedgerFeed.VerifyOpenItems(org)` | `accounts.ledger.feed` (held) |

### 4.4 Screens

- **Event mappings** (existing): *Apply mapping set* button (with `accounts.event.apply-template`) → modal: template, version, preview tables
  (*Accounts* – create / use / conflict; *Rules* – add / keep / conflict; information on party control and bank accounts), *Apply*; the
  company's applications under the table. After the apply the event list shows every event *Complete*.
- **Reports → Operational reconciliation** (`/reports/operational-reconciliation`, menu item in group *Reports*, icon
  `ReconciliationOutlined`): status cards per check (Matched / Drift / not run, last run time), open exceptions and pending events with links,
  runs table (outcome, trigger, window, counts, requested by), *Run now* (window modal), run drawer with differences grouped by check (document
  number with link to its screen where one exists, journal link, account, expected, GL, difference, message). Help content for both.

## 5. Dashboard tiles – moved to C12 (O25)

Plan §11 lists the tiles today's sales (value, weight), today's board rate, overdue orders, stock by karat and metal with karigars. The
management dashboard rule (`ManagementDashboard.md` §2) is that every figure comes from Reporting projections and equals the report it
summarises; the operational projections and registers arrive in C12, and `SalesOrders.md` / `Phase4_C8_Task_Plan.md` already place the
overdue-orders tile in C12. The tiles are therefore specified and built in C12 (`OperationalReports.md`).
**Alternative (if O25 is not accepted):** C11b adds read endpoints `GET /sales/summary/today`, `GET /sales/orders/overdue-count`,
`GET /inventory/stock/by-purity`, and the App builds the five tiles from them plus `board-rates/today` and `karigar-metal/balances`, each
hidden without its permission (pattern of the *Needs attention* card) – a recorded deviation from `ManagementDashboard.md` §2 until C12.

## 6. Acceptance criteria – `Phase4Recon.Tests.ps1`

| Id | Sub | Case |
|---|---|---|
| RC-00 | a / b | Schema, guards and catalogues: Accounting Configuration tables §24; Reporting tables §25; permission keys `accounts.event.apply-template`, `reports.reconciliation.view`, `reports.reconciliation.run` and the three service-only keys registered; template `JEWELLERY-RETAIL-IND-AS` v1 listed with 25 accounts / 100 rules; menu item (b) |
| RC-01 | a | Preview on a new company with `STANDARD-IND-AS`: 14 accounts to create, 11 used, 100 rules to add, 0 conflicts; IFRS chart → 409 `mapping_set.chart_mismatch`; empty chart → 409 `mapping_set.chart_missing`; viewer without `accounts.event.apply-template` cannot apply (403) |
| RC-02 | a | Apply: accounts and rules created, all 17 events *Complete*, application record, one audit, `LedgerAccountCreatedV1` reached Reporting; second apply adds 0 (all kept / used) and is recorded; a company with its own company-wide rule for one slot keeps it (listed as kept) |
| RC-03 | a | Conflicts are atomic: code 7892 taken by an account of another type → 409 `mapping_set.conflicts` naming it; no account, rule, application or audit written; after the fix the apply succeeds |
| RC-04 | a | Simulate on the applied company: the SI-1 invoice (client example) gives Dr party 1,83,664.66 / Cr 4100 / Cr 2131 2,674.73 / Cr 2132 2,674.73 and the card tender line; balanced |
| RC-05 | a / b | End-to-end on a company mapped **only** by the set: supplier bill, supplier payment with early discount, metal issue, job receipt with owed metal, fine-gold settlement, stock adjustment, order advance, invoice with two tenders, customer receipt, sales return – every document accounting `Posted`, no posting exception; (b) a reconciliation run is **Matched** (D, S, M, O, no K rows) with stock value = Σ 1114 + 1116 and owed value = 2139 (exit X6 evidence) |
| RC-06 | b | D: a source event set back to `Pending` by test SQL → `AnswerMissing`; a fabricated `Pending` source event older than the pending age with no Engine row → `JournalMissing`; an automatic journal of module `Sales` with an unknown event (Sample harness) → `JournalWithoutDocument`; restored → Matched |
| RC-07 | b | S: a manual journal Dr 1114 / Cr 3230 ₹100.00 → `StockValue` difference 100.00 (expected, GL); its reversal → Matched |
| RC-08 | b | M: a manual journal to 2139 ₹50.00 → `MetalPayable` difference; reversal → Matched |
| RC-09 | b | O: an open item's open amount changed by test SQL in the Engine → `OpenItems` difference on 1131; restored → Matched |
| RC-10 | b | Failed on both sides: an unmapped event (rule deactivated) → posting exception; run counts `open_exceptions = 1`, no D difference for it, the stock difference listed; mapping restored + reprocess → Matched |
| RC-11 | b | In flight: Engine stopped, an invoice posted, run immediately → no `JournalMissing` (younger than the pending age); configuration errors (`reconciliation.accounts_missing`) → Failed with the reason (as built: in-flight event simulated by test SQL, AB-C11b-14) |
| RC-12 | b | Permissions and scope: view without `reports.reconciliation.view` 403; run without `reports.reconciliation.run` 403; branch-restricted user 403 `data_scope.denied`; second run while one is Running 409 `reconciliation.running`; audit on the manual run |
| RC-13 | b | Scheduled run: Reporting restarted with `IntervalMinutes = 1` picks the company, a Matched scheduled run is not audited, a Drift one is; restored (as built: `IntervalMinutes = 60` with placeholder runs for the other companies, AB-C11b-14) |
| RC-14 | b | **Outage:** Inventory stopped during a run → run Failed with `dependency_unavailable` naming Inventory, no differences, audited; after the restart a run is Matched |
| RC-15 | b | K: a purchase return whose stock leg fails (pieces sold meanwhile, as PR outage case) → `StockFailed` naming the debit note and the reason; a sales invoice whose stock answer is held back (Inventory consumer revoked, as SR-08) older than the pending age → `StockPending`; after *Retry stock* → no K rows; K rows make the run *Drift* (as built: stock answers written and restored by test SQL, AB-C11b-14) |
| RC-16 | b | J (information): a job receipt with ₹1,200.00 charges, then a supplier bill of the karigar with ₹1,000.00 service charges → `UnbilledJobWork` ₹200.00 for the karigar, `JobWorkAccrual` beside the GL balance of 2117; the run outcome is not changed by J |

## 7. As-built notes

### 7.1 C11a (mapping set) – 2026-12-24

| # | Note |
|---|---|
| AB-1 | **Rule count 100, not 101.** The §2.3 table lists 17 rules for `SALES_TAX_INVOICE_POSTED`; the count line had mis-added it as 18. The file holds the table exactly (100 rules) and every component side of the 17 events is covered, so each event is *Complete* after the apply (RC-02). §2.1, §2.3, RC-00, RC-01 and the task plan were corrected to 100 |
| AB-2 | **Chart check by standard.** MS-R1 is checked against the company's recorded accounting standard (`company_chart_profiles.accounting_standard` = the set's `IND_AS`), not the chart template code. A company that declared Ind AS and built its chart by hand can therefore apply the set when the groups and codes exist; anything missing shows as a conflict (`group_missing`, `account_type_differs`, ...). No profile or an empty chart → `mapping_set.chart_missing` |
| AB-3 | **Event codes checked at preview, not at load.** The set loader can run before the event catalogue loader has finished, so the loader checks only the file's structure (codes, sides, sources, unique slots, accounts named by the rules). Unknown events, components, sides or roles show as rule conflicts (`event_unknown`, `component_unknown`, `side_invalid`, `role_invalid`) in the preview and refuse the apply |
| AB-4 | **Lock.** The apply holds the chart's advisory lock (`acctcfg.coa:<company>`, the lock of chart writes and template applies) instead of a row lock on `company_chart_profiles` (MS-R7). Manual rule creation does not take that lock (as before C11); a rule created meanwhile is caught by the unique slot check of the existing rule validation |
| AB-5 | **Conflict answer.** `409 mapping_set.conflicts` carries one error whose message lists up to 20 conflicts (code and problem); the structured list is the preview's `accounts` / `rules` with action `Conflict` |
| AB-6 | **History user.** The applications list shows the user's display name (as the other accounting screens do), resolved from the audit column `created_by` |
| AB-7 | **Events.** Each created account publishes `LedgerAccountCreatedV1` and is audited `accounts.coa.account-created`; each added rule publishes `AccountingMappingChangedV1` (Created). The set itself is audited once per apply as `accounts.mapping-set.applied` (entity `MappingSetApplication`) – a second apply that adds nothing is still recorded and audited (MS-R6) |
| AB-8 | **Screen.** *Apply mapping set* is a button on *Accounts → Accounting event mappings* (shown to every user of the page; *Apply* needs `accounts.event.apply-template` and a company that can hold accounts). The modal shows the summary, the notes, tabs *Accounts*, *Rules* (conflicts first) and *History*; after an apply the catalogue reloads. Help content of the page extended (permission, feature, task, insight, tip). No new route or menu item in C11a |
| AB-9 | **Client confirmation (O9) open.** The account choices of §2 still need the client accountant's confirmation (CLAUDE note below); the set is a data file, so a change is a new file version, not code |

### 7.2 C11b (reconciliation) – 2026-12-25

| # | Note |
|---|---|
| AB-C11b-1 | **Check D by event id.** The run reads each module's source events in the window, then asks the Engine for exactly those event ids (chunks of 5 000). Engine events of the three modules in the window that the module does not know are asked of the module again by id (an event can lie outside the module's window when its document date differs); only those still unknown, **Posted with a journal and not reversed**, become `JournalWithoutDocument`. `ledger_feed.proto` `ProcessedSourceEvent` gained `journal_reversed = 13` (additive) so that a reversed automatic journal (AP-07) is not drift |
| AB-C11b-2 | **EventMissing waits for the stock leg.** A posted document whose stock leg is `Pending` / `Failed` publishes its accounting event only after the Inventory answer, so it is not `EventMissing` (it shows in K instead) |
| AB-C11b-3 | **Shared frame.** The `AccountingSourceLedger` gRPC base, the service-only frame (`ServiceOnlyGrpc`) and the shared SQL helpers (`ReconciliationSql`) live in the building blocks; each service maps a sealed subclass naming its own `*.accounting.reconcile` key and its own reader SQL |
| AB-C11b-4 | **`claimed_at`.** The run table has a `claimed_at` column (DB design §25.1 as built) for the Phase 3 claim pattern; a claimed `Running` run found at start-up is failed |
| AB-C11b-5 | **Pending events** = the number of source events still `Pending` in the window (younger than the pending age included); shown on the status cards |
| AB-C11b-6 | **Unassigned balance.** A non-zero party-less balance on a control account is an `OpenItems` difference of that account (OR-R11) |
| AB-C11b-7 | **Configuration errors.** A stock or metal-payable component without any fixed rule → run Failed `reconciliation.accounts_missing: …`; an account in both sets → `reconciliation.accounts_ambiguous: …`. The accrual set may be empty (J shows Purchasing's figures without GL) |
| AB-C11b-8 | **Optional addresses.** `Reporting:SalesAddress`, `PurchasingAddress`, `InventoryAddress` are optional (empty in `appsettings.json`, set in Development); a run with a missing address fails as `dependency_unavailable` naming the service (OR-R5) |
| AB-C11b-9 | **No grants in the migration** (DB design §25 as built): the default privileges of schema `reporting` cover the runtime role |
| AB-C11b-10 | **Component lists in configuration.** `StockComponents` (19 slots), `MetalPayableComponents` (2), `AccrualComponents` (1) are in `appsettings.json` under `Reporting:OperationalReconciliation`, each checked against the event catalogue |
| AB-C11b-11 | **Manual window.** Without dates a manual run covers the financial year containing *to* (from its start date); when the company has no such year, the last `LookbackDays`. A window ending before it starts → 400 `reconciliation.window_invalid` |
| AB-C11b-12 | **Status endpoint.** Per-check status (Matched / Drift / NotRun) comes from the latest **finished** run; the latest run (possibly Running) is returned beside it |
| AB-C11b-13 | **Opening stock in RC-05b.** Opening stock receipts publish no accounting event (`StockManagement.md` §206, W5) – their value belongs in the opening-balance journal – so RC-05b books the chain's opening receipt (₹20,000.00) by a manual journal Dr 1114 / Cr 3230 before the run is Matched |
| AB-C11b-14 | **Test simulations (transparent).** RC-11 *in flight*: instead of stopping the Engine (which OR-R5 turns into a Failed run), an answered Sales source event is set back to `Pending` with a fresh `published_at` by test SQL and restored. RC-15: the stock answer of a posted purchase return (`Failed` + message) and of a posted sales invoice (`Pending`) are written by test SQL – the posted-document guards allow exactly these answer columns – and restored by SQL instead of *Retry stock*. RC-13: Reporting is restarted with `IntervalMinutes` **60** (not 1); placeholder Matched runs are inserted for every other live company (about 1 090 in the shared test database) and the chain company's runs are moved back two hours so that it alone is due; the placeholders are deleted and the harness settings restored in `finally`. The harness `PendingAgeSeconds` is 30 (§3.4) so that RC-11's fresh event stays in flight while the run starts |
| AB-C11b-15 | **ListTargets is not service-only.** It is a `MappingResolver` RPC under the existing `accounts.event.resolve` (plan §4) and uses the frame of `Resolve`: a service client needs the key in its token; a user caller keeps the Phase 2A rules (own organisation, data scope). Only the O26 read RPCs (`AccountingSourceLedger`, `StockValuation`, `JobWorkLedger`) refuse user tokens; RC-00b asserts both |
| AB-C11b-16 | **Identity restart.** `nexora-reporting` gained `accounts.event.resolve` and the three `*.accounting.reconcile` keys in Identity's service-client configuration; Identity must be restarted after pulling (`Local_Development_Setup.md`) |
| AB-C11b-17 | **Screen.** *Reports → Operational reconciliation*: status cards per check, open exceptions and pending events, runs table, *Run now* (optional window), run drawer with tabs per check; document numbers link to the document's list screen, journal numbers open the journal drawer. Help content added. Run history is limited to 100 rows per page (paging maximum) |
| AB-C11b-18 | **Test-only fixes found by the runs (no production change).** RC-00b expected `PermissionDenied` from `ListTargets` for a user token (corrected per AB-C11b-15); the run poll asked for 200 rows (paging maximum 100); RC-09 must raise `change_version` with the open amount (the Engine guard `guard_open_items`, kept); RC-16 gives JOBWORK the service tax code GST5 (a Service category needs a service code); RC-06 ages the reverted event's `published_at` (in the complete suite the chain's receipt could still be younger than the 30-s pending age); RC-06, RC-07, RC-08 and RC-10 restore their journals / rule in `finally` so one failure cannot spread to later cases (the first complete run showed RC-07..RC-16 failing only because of RC-06's leftover journal) |

## CLAUDE **Important**
- Show the execution task plan (`Phase4_C11_Task_Plan.md`) before changing existing code; changes outside C11 need their own approval (E-C11-1..12)
- Never hardcode accounts or mappings in business logic: the mapping set is a data file; the reconciliation's component lists are configuration
- Reporting reads only; it never writes GL, documents, stock or open items (OR-R9)
- No unit tests (CLAUDE.md §8); runtime suite `Phase4Recon.Tests.ps1` RC-.. including outage cases
- Account choices in §2 are confirmed by the client's accountant before G3-C11a (O9)

---

© 2026 NEXORA. All rights reserved.
