# Phase 4 – Checkpoint C7 Execution Task Plan: Karigar Job Work and Fine-Gold Settlement

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 20, **C7** – sub-checkpoints **C7a** (job work and the karigar metal ledger) and **C7b** (fine-gold settlement), J1 |
| Status | **G1-C7 approved 2026-12-20** (user: "approved all recommendations, start C7a implementation"). Gates: **G1-C7** (this plan with decisions J1–J26 and cross-service changes E-C7-1..11 in §3.2 / §7, **and** the sprint file `KarigarJobWork.md` and `Phase4_Database_Design.md` §16–§17 written with it) → C7a implementation → **G3-C7a** → C7b implementation → **G3-C7b** |
| Specification | `docs/sprints/KarigarJobWork.md` (new), `Phase4_Database_Design.md` §16–§17, `StockManagement.md` (lots, pool, pieces, tagging), `SupplierBills.md`, `SupplierPayments.md`, `AccountingEventMapping.md`, plan §6.3 |
| Depends on | C4 (lots, pool, pieces, `Karigar` locations), C5 (Purchasing, `PurchaseBillPostedV1`, `Service` lines), C6 (payment modal, stock-answer pattern of returns, shared answer dispatchers; G3-C6b approved 2026-12-20); C3 (`RateService`, category defaults) |
| Scope | **C7a:** job orders, metal issue / return to karigars, job-work receipt → tagged pieces with wastage allowance and making, karigar metal ledger and balances, metal owed at the board rate, Inventory `KarigarIssue` / `KarigarReturn` / `KarigarReceipt` documents, `JOBWORK_METAL_ISSUED`, `JOBWORK_METAL_RECEIVED`; screens *Job work*, *Karigar metal*. **C7b:** fine-gold settlement (`MetalSettlement`, Workflow, Inventory `MetalSettlement` document, `METAL_SETTLEMENT_POSTED`), *Fine gold weight* on the *Supplier payment* modal. **Not in C7:** melting / metal loss (built in C4 – plan §13 lists them under C7, J2), job orders from sales orders (C8), over-settlement (J20), metal balance on the Party screen and the karigar report (C12), reconciliation (C11), Docker / IIS (J26) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-20, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Inventory `LocationTypes` has `Karigar`; `Location.PartyId` with `ck_locations_party` and `ux_locations_karigar` (one active karigar location per warehouse and party); `LocationUseCases.CheckKarigarAsync` requires a `JobWorker` party; locations are created only through the API | Inventory creates the karigar location on demand from the Purchasing event (J12) – no schema change |
| F2 | The stock engine refuses `Karigar` / `InTransit` as transfer targets and in `RequireLocation`; `Melting` has no special handling | Karigar lots move only through the new job-work documents |
| F3 | `MovementTypes` already holds `JobWorkIssue`, `JobWorkReceipt`, `SettlementIssue` (unused); `PieceStatuses.WithKarigar` exists, never set; `ck_stock_movements_type` / `ck_stock_documents_type` are built from `.All`; `ck_stock_documents_status` is a literal | New document types and movement types `JobWorkReturn`, `JobWorkConsume` need migrations; piece status `WithKarigar` stays unused (pieces are never sent to karigars in C7) |
| F4 | **Melting exists end to end** (C4: `/stock/melts`, `inventory.melt` approval, `MeltAsync`, `METAL_LOSS_POSTED`) | Plan §13's "melting / metal loss" for C7 is already done (J2) |
| F5 | Transfers keep Average lots in the company pool (no value change) and publish no accounting event; no `STOCK_TRANSFERRED_BETWEEN_ROLES` anywhere; mapping dimensions are branch, partyCategory, itemCategory, paymentMethod – **no location dimension** | The move to *Stock with job workers* needs its own event with a value (J13, J16) |
| F6 | Valuation: `metal_cost_pools` (raw SQL `FOR UPDATE`), `StockMath.PoolIssue` / `Share`; `IssueAsync` values Average lots at the pool and Specific lots at their cost share; `NewItemAsync` creates pieces with `CostMetal / CostMaking / CostStone / CostHallmark` and lots with a cost; tagging creates pieces with `sourceLotId` | Reused by the karigar engine methods |
| F7 | Purchasing consumers in Inventory: `PurchaseBillPostedHandler` → `PurchaseReceipts`, `PurchaseReturnPostedHandler` → `PurchaseReturnIssues` (answers `StockReturnRecordedV1` / `StockReturnRefusedV1` on `DomainException`); `ux_stock_documents_source` (source module + id) makes them idempotent | Same pattern for job work, one handler per message type (F-C4-1) |
| F8 | Inventory publishes accounting events only for adjustments and melts (`AccountingComponentLine(Component, Amount, ItemCategory)`) | Job-work events come from Purchasing (J14) |
| F9 | `StockService.GetPieces(piece_ids, tag_nos)`, `GetLots(location_id, metal_id, category_id, lot_ids)` – no HUID filter, no cost; `RateService.GetRate(purity_id, at)` | Additive `huids` filter (E-C7-1); the basis rate through `GetRate` |
| F10 | Purchasing: `DocumentTypes` `PurchaseBill` / `SupplierPayment` / `PurchaseReturn` with a literal `ck_document_sequences_type`; `PurchasingApprovalTypes` with `Is…Type` helpers; dispatchers `BillApprovalCompleted/RejectedHandler` (if-chains) and `BillAccountingPostingCompleted/FailedHandler` (owner of the `purchase_accounting_events` row); answer consumers lock the document row (F-C6b-3) | Migrations extend the checks; the dispatchers gain the new owners / types (J21) |
| F11 | No job-work, ledger or settlement code; `SupplierOptionDto.IsKarigar` (`SupplierType == "JobWorker"`); payments have no settlement field | All new; the payment modal gains the toggle (C7b) |
| F12 | Party `SupplierTypes`: `Trade`, `BullionDealer`, `JobWorker`, `Service`; no metal balance anywhere | Karigar = `JobWorker` (J4); metal balances live in Purchasing (J25) |
| F13 | Catalogue `accounting-events.json` has 9 codes; `AccountRoles` only `PartyControl`, `BankAccount`; the Engine needs a contract, a `From` overload and a handler per event (`AutoPostingHandlers.cs`) | Three new codes, no new role (J5) |
| F14 | Test prefixes `JW-` and `MS-` are free; `PB-00` asserts the exact Purchasing table list (C6b lesson) | New suites; PB-00 updated with each migration |

## 1. Deliverables

**C7a**
1. Contracts: Purchasing job-work events, Inventory answers, accounting source events (E-C7-1).
2. Inventory: `KarigarIssue` / `KarigarReturn` / `KarigarReceipt` documents, on-demand karigar location, karigar `Specific` lots, FIFO consumption,
   pieces from receipts, answers, `GetPieces` by HUID, migration `KarigarStock`, numbering settings (E-C7-2).
3. Accounting: catalogue `JOBWORK_METAL_ISSUED`, `JOBWORK_METAL_RECEIVED` (E-C7-3); Engine payloads and handlers (E-C7-4).
4. Purchasing: job orders, metal issues / returns, job-work receipts, ledger and balances, previews, posting, stock and accounting answers,
   *Retry stock*, option endpoints, exports, migration `JobWork`.
5. App: *Purchasing → Job work* (three tabs, drawers, detail), *Purchasing → Karigar metal* (balances, ledger), help, routes.
6. Tests: `JobWork.Tests.ps1` JW-00..JW-12, AP-14, closed-suite updates.

**C7b**
7. Inventory `MetalSettlement` document (`SettlementIssue`), migration `SettlementStock`.
8. Accounting: `METAL_SETTLEMENT_POSTED` catalogue entry and Engine handler.
9. Purchasing: metal settlements (drafts, preview, Workflow `purchasing.metal-settlement`, numbering, posting, answers), migration `MetalSettlements`;
   metal balance on the payment supplier options.
10. App: *Money | Fine gold weight* toggle on the *Supplier payment* modal, *Settlements* tab on *Karigar metal*.
11. Tests: `MetalSettlement.Tests.ps1` MS-00..MS-07, AP-15, closed suites.
12. Docs (each sub-checkpoint): as-built notes in `KarigarJobWork.md`, overview change log, plan §19.

## 2. Design

### 2.1 Metal issue / return (C7a)

```
Save / Preview (user token): karigar (PartyLookup: JobWorker, active, branch) → lots via StockService.GetLots(lot_ids) (Metal, branch,
  open gross) → fine = gross × purity % → balance (karigar_metal_balances) → issue refused when owed (J9); return ≤ debit balance
Post (one transaction): balance row FOR UPDATE → re-check → number MI/… | MR/… (document_sequences FOR UPDATE) → ledger Dr | Cr fine →
  balance → status Posted, stock Pending → outbox JobWorkMetalPostedV1 + audit
Inventory (consumer inventory.jobwork-metal-posted, idempotent by source):
  Issue:  karigar location of the lot's warehouse (create K-{code} if missing) → per line IssueAsync(lot) at pool / share value →
          new Specific lot at the karigar location, cost = value → movement JobWorkIssue (from → to)
  Return: consume karigar lots of the branch + metal oldest first (cost share) → new lot at the receiving location with that value
          (Average → pool) → movements JobWorkConsume + JobWorkReturn
  → JobWorkStockRecordedV1 {source, stock document, value per line, lots} | JobWorkStockRefusedV1 {reason}
Purchasing (row lock): stock Issued + values → outbox JobWorkMetalAccountingPostedV1 (JOBWORK_METAL_ISSUED: MetalIssued | MetalReturned
  lines per item category) | stock Failed (reason) → Retry stock republishes the operational event
```

### 2.2 Job-work receipt (C7a)

```
Preview / Save: order Open (branch) → pieces: category / karat of the line, net = gross − stone, fine, allowance = net × wastage % (J7),
  consumption; HUID unique (StockService.GetPieces huids + within the receipt) → balance: from_balance = min(Σ consumption, max(balance,0)),
  owed = rest (J8) → owed > 0: RateService.GetRate(basis purity, end of receipt date) → owed value = owed × rate × 100 ÷ basis purity % (J10)
  → making = rate/g × net; stone value, hallmark; piece owed shares
Post: order + balance FOR UPDATE → re-check → number JR/… → ledger Cr Σ consumption; balance (fine, owed fine, owed value) → pieces_received
  on the order lines (order Completed when all received) → outbox JobWorkReceiptPostedV1 (pieces, from_balance fine, owed value shares)
Inventory: consume karigar lots (from_balance fine, oldest first, cost share) → pieces at the receiving location: cost_metal = consumed
  share + owed share, cost_making, cost_stone, cost_hallmark; tags; movements JobWorkConsume + JobWorkReceipt → JobWorkStockRecordedV1
  {pieces → piece id, tag, cost; consumed value per category} | Refused
Purchasing: stock Issued → JobWorkReceiptAccountingPostedV1 (JOBWORK_METAL_RECEIVED: PieceValue Dr per piece category; MetalConsumed Cr
  per karigar-lot category; MetalOwed Cr; JobWorkCharges Cr)
```

### 2.3 Fine-gold settlement (C7b)

```
Payment modal toggle → /metal-settlements: karigar + metal with owed fine (branch) → lots (Metal, branch) → Σ fine ≤ owed fine
Post = save + submit → ApprovalRequestedV1(purchasing.metal-settlement, amount = payable relieved) → answer (system actor, row lock):
  re-check → number MS/… → ledger Dr fine; balance: owed value − relieved (pro rata, all when cleared – J17) → Posted, stock Pending
  → outbox MetalSettlementPostedV1
Inventory MetalSettlement: SettlementIssue per lot (pool / share value, out of the company) → JobWorkStockRecordedV1 {inventory cost}
Purchasing: gain_loss = relieved − cost → MetalSettlementAccountingPostedV1 (METAL_SETTLEMENT_POSTED: PayableSettled Dr, InventoryIssued Cr
  per category, SettlementGain Cr | SettlementLoss Dr)
```

### 2.4 Permissions and gRPC

| Endpoint / RPC | Permission |
|---|---|
| Job work lists / detail / preview, `form/karigars`, `form/karigar-lots`, `form/job-order-lines`, `form/receiving-locations` | `purchasing.jobwork.view` (exports `.export`) |
| Job orders: create / update / cancel / confirm / complete | `purchasing.jobwork.create` |
| Metal issues and returns: create … post, retry-stock | `purchasing.jobwork.issue` |
| Job-work receipts: create … post, retry-stock | `purchasing.jobwork.receive` |
| Karigar metal balances, ledger, settlements list / detail / preview, `form/settlement-lots` | `purchasing.metal.view` (exports `.export`) |
| Settlements: create … post, retry-stock / Workflow levels | `purchasing.metal.settle` / `purchasing.metal.approve` |
| Costs in previews and details | additionally `inventory.cost.view` (user claim; masked otherwise) |
| Inventory `StockService.GetLots` / `GetPieces` (+ `huids`), `RateService.GetRate`, `CategoryLookup` | Purchasing service token (existing keys: `inventory.stock.view`, rate and category view from C5) |

Documents are `IUnitScoped`; answers run under the system actor with `IgnoreDataScope` and the row locks of F-C6b-3.

### 2.5 Frontend

`domains/purchasing/components/jobwork/*`: `JobWorkPage` (tabs), `JobOrderDrawer` / `JobOrderView` (progress, actions), `MetalDocumentDrawer`
(issue / return, lot picker with open fine), `JobReceiptDrawer` (piece grid, consumption summary with balance before / after, owed metal and the
board rate), `KarigarMetalPage` (balances, ledger drawer, *Settlements* tab in C7b); `SupplierPaymentModal` gains the *Settlement* segmented
control (C7b) that swaps the allocation grid for `SettlementEditor`. Figures from the preview endpoints; reuse `KarigarSelect` (Inventory) and the
C6 drawer / status-tag components (no copies); help per screen; permission-driven actions; 403 / 404 / 409 / 422 / 503 handling.

## 3. Code affected

### 3.1 Within C7
`Api/src/Services/Purchasing/*` (job orders, metal documents, receipts, ledger, settlements, dispatchers, migrations), `App/src/domains/purchasing/*`,
help content, new test suites.

### 3.2 Changes outside C7 scope – **each needs its own approval** (§7)

| Item | Where | Change | Sub |
|---|---|---|---|
| **E-C7-1** | Contracts | `Purchasing/PurchasingEvents.cs`: `JobWorkMetalPostedV1` (kind, lines), `JobWorkReceiptPostedV1` (pieces, from-balance fine, owed shares), `MetalSettlementPostedV1`; `Inventory/InventoryEvents.cs`: `JobWorkStockRecordedV1`, `JobWorkStockRefusedV1` (source document type + id); `AccountingSourceEvents.cs`: `JobWorkMetalAccountingPostedV1`, `JobWorkReceiptAccountingPostedV1`, `MetalSettlementAccountingPostedV1`; `inventory/v1/stock_service.proto`: `GetPiecesRequest.huids` (additive; `StockPiece.huid` if absent) | a / b |
| **E-C7-2** | Inventory | Document types `KarigarIssue`, `KarigarReturn`, `KarigarReceipt` (a), `MetalSettlement` (b); movement types `JobWorkReturn`, `JobWorkConsume`; settings `numbering.stock-karigar-issue|stock-karigar-return|stock-karigar-receipt.format` (a), `numbering.stock-metal-settlement.format` (b); on-demand karigar location (J12); karigar `Specific` lots (J13); FIFO consumption; pieces from receipts; handlers `JobWorkMetalPostedHandler`, `JobWorkReceiptPostedHandler`, `MetalSettlementPostedHandler`; `GetPieces` by HUID; migrations `KarigarStock`, `SettlementStock`; Development harness `POST stock/test/karigar-consume` (JW-07 / MS-05 refusals, `Harness:Enabled` + Development only) | a / b |
| **E-C7-3** | Accounting Configuration (data) | `accounting-events.json`: `JOBWORK_METAL_ISSUED` v1 (`MetalIssued` Dr / Cr, `MetalReturned` Dr / Cr), `JOBWORK_METAL_RECEIVED` v1 (`PieceValue` Dr, `MetalConsumed` Cr, `MetalOwed` Cr, `JobWorkCharges` Cr) (a); `METAL_SETTLEMENT_POSTED` v1 (`PayableSettled` Dr, `InventoryIssued` Cr, `SettlementGain` Cr, `SettlementLoss` Dr) (b); dimensions branch, partyCategory, itemCategory; no roles | a / b |
| **E-C7-4** | Engine – events | Codes and `From(...)` for the three events; handlers `JobWorkMetalAccountingPostedHandler`, `JobWorkReceiptAccountingPostedHandler` (a), `MetalSettlementAccountingPostedHandler` (b); no posting-rule change (no party control line → no open item) | a / b |
| **E-C7-5** | Identity (configuration) | None expected (`nexora-purchasing` has `inventory.stock.view` and the C5 rate / category keys; `nexora-inventory` needs no Party call – the event carries the karigar code and name); verified in S1 | – |
| **E-C7-6** | User Administration | Menu items `purchasing.job-work` (*Job work*, `ToolOutlined`, 40) and `purchasing.karigar-metal` (*Karigar metal*, `GoldOutlined`, 50) under *Purchasing*; **placeholder permissions** `purchasing.jobwork.view`, `purchasing.metal.view` seeded with the menu (AB-C6b-9 lesson); no role carry-over | a |
| **E-C7-7** | Workflow (configuration) | `Workflow:TransactionTypes`: `"purchasing.metal-settlement": "Fine-gold settlement"` | b |
| **E-C7-8** | Purchasing – existing code | `DocumentTypes` + `ck_document_sequences_type`; `purchase_accounting_events` owner columns; dispatchers (J21); `form/payment-suppliers` adds the metal balance (b); `SupplierPaymentModal` toggle (b) | a / b |
| **E-C7-9** | App (outside `domains/purchasing`) | Both `routes.json`, route config, menu icons, help registry | a / b |
| **E-C7-10** | Closed suites | `AutoPosting` **AP-14** (a) / **AP-15** (b); `EventMapping` EM-01 (9 → 11 → 12 definitions); `PurchaseBills` PB-00 (Purchasing table list); `Stock` (document / movement type checks if counted); `SupplierPayments` (supplier options shape); suites counting menu items or permission keys | a / b |
| **E-C7-11** | Wiring | Runner: suites `JobWork`, `MetalSettlement` with outage cases; Sample harness (Development) publishes the three accounting events for AP-14 / AP-15; `Phase4_Overview.md` C7 row (C7a / C7b) | a / b |

**No user action expected** (no new database, port or secret). Identity, User Administration and Workflow pick up configuration changes at restart
(the runner restarts them).

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C7a-*`; baseline build 0 / 0; complete-suite baseline from G3-C6b | – |
| S1 | Contracts (E-C7-1, C7a part); Inventory karigar documents, location on demand, karigar lots, FIFO consumption, receipt pieces, answers, HUID filter, migration `KarigarStock`, settings, harness (E-C7-2); `Stock`, `PurchaseBills`, `PurchaseReturns` green | – |
| S2 | Catalogue entries and Engine handlers for `JOBWORK_METAL_ISSUED` / `JOBWORK_METAL_RECEIVED` (E-C7-3/4); AP-14; `AutoPosting`, `EventMapping` green | – |
| S3 | Purchasing: migration `JobWork`, domain, job orders, metal documents, receipts, ledger / balances, previews, posting, answers, retry, option endpoints, exports (E-C7-8 C7a part) | – |
| S4 | Menu (E-C7-6), App *Job work* and *Karigar metal* screens (E-C7-9) | – |
| S5 | `JobWork.Tests.ps1`, closed suites (E-C7-10/11); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C7a** |
| S6 | Snapshot `YOA-pre-P4-C7b-*`; Inventory `MetalSettlement` document, migration `SettlementStock`; catalogue + Engine `METAL_SETTLEMENT_POSTED`; AP-15 | – |
| S7 | Purchasing settlements: migration `MetalSettlements`, domain, preview, Workflow (E-C7-7), numbering, posting, answers; payment supplier options | – |
| S8 | App toggle and *Settlements* tab; `MetalSettlement.Tests.ps1`, closed suites; builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C7b** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `JobWork.Tests.ps1` | JW-00..JW-12 (`KarigarJobWork.md` §1.8; JW-11 Inventory stopped, JW-12 Engine stopped) – worked example: 50.000 g issued, necklace consumption 37.088 g, return 9.990 g, chain owed 16.598 g = ₹2,40,280.56 |
| `MetalSettlement.Tests.ps1` | MS-00..MS-07 (`KarigarJobWork.md` §2.4; MS-07 Inventory stopped) – partial settlement 10.000 g relieves ₹1,44,764.77 |
| `AutoPosting.Tests.ps1` | **AP-14:** `JOBWORK_METAL_ISSUED` / `JOBWORK_METAL_RECEIVED` – category lines, fixed accounts, balanced journal, missing rule → posting exception; **AP-15:** `METAL_SETTLEMENT_POSTED` gain and loss cases |
| closed suites | E-C7-10 |
| complete suite | every suite with `-IncludeOutageTests` at G3-C7a and G3-C7b |

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`; the suites above;
complete suite with outage tests (all green or each failure explained) at each G3. No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| J1 | Checkpoint size | **Two sub-checkpoints in one plan: C7a job work + ledger, C7b fine-gold settlement**, each with its own G3; one G1 | One checkpoint C7 |
| J2 | Melting / metal loss (plan §13 C7) | **Already built in C4 – nothing in C7** | Re-scope melting into job work (karigar melts) |
| J3 | Job orders and sales orders | **Job orders are created by hand in C7; C8 adds the link (`SalesOrderConfirmedV1` → job order) with its own migration** | Reserve nullable sales-order columns now |
| J4 | Who is a karigar | **Party supplier type `JobWorker`** (as the Inventory karigar location rule) | A separate party flag |
| J5 | Account for owed metal | **No new account role: fixed-account mapping rules** (*Stock with job workers*, *Metal payable – job workers*, *Job-work charges accrued*, *Metal gain / loss*) – data per company, as *Discount received* (Z3) | New roles `MetalPayable`, `StockWithJobWorkers` resolved by the Engine (plan §8.2) |
| J6 | Ledger granularity | **Per company + branch + karigar + metal** (matches branch-scoped stock and the branch dimension); screens show totals across branches | Per company + karigar + metal (cross-branch consumption) |
| J7 | Wastage allowance | **Allowance (fine g) = net weight × wastage % ÷ 100** – consumption = net × (purity % + wastage %) ÷ 100 (trade "touch + wastage") | Wastage % of the fine weight |
| J8 | Metal consumed by a receipt | **From the karigar's debit balance first; the excess is owed metal (credit)**; loss above the allowance stays on the karigar's debit (charged to the karigar, plan §6.3) | Each job order keeps its own metal balance |
| J9 | Issue while metal is owed | **Refused (409 `jobwork.metal_owed`): settle first** – the payable and the holding never net silently | The issue settles the owed metal first (automatic settlement with gain / loss) |
| J10 | Owed metal valuation | **Basis (24K) board rate of the receipt date per fine gram: rate × 100 ÷ basis purity %** (₹14,462 → ₹14,476.48) | Basis rate as is (treat 24K as fine) |
| J11 | Approval | **Issues, returns and receipts post directly (permission, no Workflow); settlements through Workflow** (plan §9.1 "settlement in fine gold weight") | Workflow for every job-work document |
| J12 | Karigar location | **Created by Inventory on demand in the source lot's (return / receipt: receiving location's) warehouse, `K-{party code}`, karigar name** | Users must create karigar locations first (issue refused otherwise) |
| J13 | Carrying value at the karigar | **Issued metal becomes a `Specific` lot at the karigar location with the issue value (pool average or cost share); consumption and returns take cost shares, oldest lot first** | Keep Average lots at the karigar in the company pool (GL *Stock with job workers* drifts from Inventory) |
| J14 | Who publishes the job-work accounting events | **Purchasing, after Inventory's answer with the values** (C6b Z14 pattern); Inventory publishes none for these documents | Inventory publishes the transfer / receipt events itself |
| J15 | Making charges and karigar stones | **Accrued by the receipt (Cr *Job-work charges accrued*, part of the piece cost); the karigar's invoice is a supplier bill whose job-work `Service` / `Stone` categories map to the accrual (Dr)**; GST stays on the bill | The receipt is the karigar's bill (GST and payable at receipt; second tax path) |
| J16 | Issue / return event | **New code `JOBWORK_METAL_ISSUED` v1 (`MetalIssued`, `MetalReturned`)** | Inventory `STOCK_TRANSFERRED_BETWEEN_ROLES` (plan §8.2; needs a location dimension) |
| J17 | Payable relieved by a settlement | **Pro rata of the owed value (weighted average carrying value); a settlement clearing the owed fine takes the rest**; difference to inventory cost = gain / loss | FIFO by receipt; revalue at the settlement-date board rate |
| J18 | Settlement document | **Own document `MetalSettlement` (`MS/…`) started from the payment modal's *Fine gold weight* option; listed on *Karigar metal*** | A supplier payment with settlement type `FineGold` (mixed money / metal fields on one table) |
| J19 | Settlement approval | **Workflow type `purchasing.metal-settlement`, `ApprovalRequiredWithoutRule = false` (no rule → automatic); "always approve" is a rule from 0** | Required without a rule |
| J20 | Over-settlement (`purchasing.metal.over-settle`) | **Not in C7 (key not registered): settle ≤ owed** | Allow with the key; the excess becomes an issue to the karigar |
| J21 | Answer handlers | **Extend the existing dispatchers: approval by type, accounting by row owner; one new consumer per Inventory answer type (`JobWorkStockRecordedV1` / `RefusedV1`) dispatching by source document type; every answer locks the document row (F-C6b-3)** | One handler class per document (several handlers per message – not allowed, F-C4-1) |
| J22 | Correcting posted job-work documents | **Not in C7: corrections by a new document (return, receipt, adjustment, settlement)**; no cancel of posted documents | Reversal documents with reversing events |
| J23 | Numbers | **`JO/`, `MI/`, `MR/`, `JR/`, `MS/` `{FY:yy-yy}/{SEQ:4}` in Purchasing; Inventory `KIS/`, `KRT/`, `KRC/`, `MST/`**; job order numbered at confirm | One `JW/` sequence for every job-work document |
| J24 | Permission keys | **`purchasing.jobwork.view|create|issue|receive|export`, `purchasing.metal.view|settle|approve|export`** (plan §9.2 plus `export` / `approve`) | Plan keys only |
| J25 | Metal balance outside Purchasing | **Shown in Purchasing (supplier options of the payment modal, *Karigar metal*); Party screen and the karigar report come with C12 (`MetalAccount.GetBalance`)** | `MetalAccount` gRPC and Party screen now |
| J26 | Deployment wiring | **Local Development only** (as Y23 / Z24) | Docker and production gateway now |

**Accountant confirmation (P4-Q8, overview §6):** the GL treatment above (J5, J10, J13, J15, J17) is the plan's proposed default. Every account is a
mapping rule, so the client's accountant can change it without code; the confirmation is recorded before **G3-C7b**. **Approved 2026-12-20** (user: "P4-Q8 approved"): J5, J10, J13, J15 and J17 as proposed; the accounts themselves stay mapping data per company.

## 8. Risks

| Risk | Mitigation |
|---|---|
| Ledger and Inventory karigar lots drift (refusal after posting, manual stock changes) | One writer per balance row; stock answers with *Retry stock*; JW-08 checks the X7 rule with SQL; C11 reconciliation; karigar lots move only through job-work documents (F2) |
| An approval answer arrives during an Inventory outage (R-C6b-a) – settlement re-check needs lots | Same behaviour as bills (retry, then dead letter); listed again for the later sprint that adds a retry action |
| HUID taken between save and Inventory's receipt | Re-check at posting; refusal → *Retry stock* after the HUID is corrected by a new receipt (J22) – reported |
| Board rate missing on the receipt date while metal is owed | 422 `rate.missing` at save / post; nothing numbered |
| Wastage / valuation rules differ from the client's practice | J7, J10, J17 are rules in one place; accounts are mappings; accountant confirmation before G3-C7b |
| Job-work charges accrual not cleared (bill mapped to expense) | Mapping guidance in help and the sprint file; C11 reconciliation of the accrual account |
| Large checkpoint | J1 split with two G3 gates |

## 9. Close-out

Stop for **G3-C7a** after S5 and for **G3-C7b** after S8 with results, deviations and remaining risks. C8 is not started without the user's
go-ahead.

---

© 2026 NEXORA. All rights reserved.
