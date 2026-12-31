This file defines **Karigar Job Work and the Karigar Metal Account** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C7 (Sprint 20), sub-checkpoints **C7a** (job orders, metal issue / return, job-work receipt, karigar metal ledger) and **C7b** (fine-gold settlement) – `Phase4_C7_Task_Plan.md` J1 |
| Service | **Purchasing** (job orders, karigar metal documents, job-work receipts, metal ledger, settlements); changes in Inventory (karigar stock documents), Accounting Configuration (catalogue), Accounting Engine (event handlers), Identity, Workflow, User Administration; App *Purchasing → Job work*, *Purchasing → Karigar metal*, *Fine gold weight* on the *Supplier payment* modal |
| Depends on | `Phase4_Overview.md` §4, `PartyMaster.md` (karigars = suppliers of type `JobWorker`), `InventoryMasters.md` (categories with default making / wastage, purities with the rate basis, `Karigar` locations), `BoardRates.md` (`RateService`), `StockManagement.md` (lots, pool, pieces, tags, HUID, category lines on accounting events), `SupplierBills.md` (Service lines for job-work charges), `SupplierPayments.md` (the payment modal), `AccountingEventMapping.md`, `ApprovalWorkflow.md` |
| Client screens | `docs/Customer/SuppliersPayment.png` – *Settlement: Money \| Fine gold weight* (*"Settle in money, or in pure fine gold weight for job-work dues"*); `docs/Customer/NewOrder.png` – *Assigned karigar*, making ₹/g, wastage % (the sales order and its link to a job order come with C8) |
| Decisions | P4-Q2 (job work inside Purchasing), P4-Q7 (fine-weight metal ledger per karigar and metal), **P4-Q8** (metal at the karigar = our inventory; metal owed = *Metal payable* at the receipt-date board rate; settlement gain / loss – **approved 2026-12-20**; every account is a mapping), P4-Q23 (`JO/{FY}/{seq}`); C7 decisions J1–J26 in `Phase4_C7_Task_Plan.md` §7 |
| Status | Written 2026-12-20, **approved 2026-12-20 (G1-C7)**. Physical design: `Phase4_Database_Design.md` §16–§17 |
| Not in this file | Job orders created from sales orders and pieces reserved for an order (C8 / C9); melting and metal loss (already built in C4, `StockManagement.md` §1.10); over-settlement (J20); settlement in money of owed metal (a supplier bill); karigar metal balances report and the Party screen's metal balance (C12); reconciliation of the job-work accounts with the GL (C11); cancelling posted job-work documents (J22) |

---

## 1. Karigar Job Work (C7a)

### 1.1 Concepts

| Term | Meaning |
|---|---|
| **Karigar** | A job-work goldsmith: a party of type `Supplier` / `Both` with supplier type **`JobWorker`** (Party). Any other supplier type is refused → 400 `jobwork.karigar_invalid` (field `partyId`) |
| **Job order** | What we ask the karigar to make: lines with category, karat, design, estimated weights, the agreed **wastage allowance %** and **making ₹/g** |
| **Metal issue / metal return** | Our metal (bullion, old gold, scrap lots) sent to the karigar, or unused metal coming back. Physically the metal moves to / from the karigar's **`Karigar` location** in Inventory; it stays **our inventory** (P4-Q8) in the GL account *Stock with job workers* |
| **Job-work receipt** | Finished pieces delivered by the karigar: tagged pieces with weights and HUID; the metal they contain plus the wastage allowance is **consumed** from the karigar's metal |
| **Karigar metal ledger** | Append-only fine-weight ledger per company + branch + karigar + metal. **Debit** = the karigar holds our metal; **credit** = we owe the karigar metal |
| **Metal owed** | A receipt that consumes more fine metal than the karigar holds (the karigar used its own metal). The excess is a liability **Metal payable – job workers**, valued at the board rate of the receipt date (P4-Q8) |
| **Fine-gold settlement** | We pay owed metal in fine gold weight: a bullion lot leaves our stock to the karigar (C7b, §2) |

**Balance rule (exit X7):** for every branch, karigar and metal: *metal issued − metal returned − (net fine received + allowed wastage) + fine settled* = ledger
balance; a **debit** balance always equals the open fine weight of the karigar's lots in Inventory (the metal physically or legally with the karigar,
including any loss above the allowance – it is charged to the karigar, not an expense); a **credit** balance is owed metal with a money value on
*Metal payable*.

### 1.2 Job orders

#### Key Entities
- **Job order:** company, branch, karigar (party snapshot of name and code), order date, promised date, our **number** (assigned when confirmed) and
  draft reference, status, note, lines.
- **Job order line:** line no., category (`Jewellery` kind), karat (purity of the category's metal), design (optional), description, pieces
  ordered (≥ 1), estimated gross / net weight, **wastage allowance %**, **making ₹/g**, stone details, pieces received (from receipts).

#### Workflow / Process
1. *Purchasing → Job work* tab *Job orders*: list, **New job order** drawer (karigar, branch, order date, promised date, lines, note), detail view with
   the order's metal documents, receipts and per-line progress.
2. `POST /api/v1/purchasing/job-orders` (draft), `PUT …/{id}`, `POST …/{id}/cancel`, `POST …/{id}/confirm` (number `JO/26-27/0001`, status `Open`),
   `POST …/{id}/complete` (status `Completed`), `GET …` (list, filters: status, karigar, branch, dates; export), `GET …/{id}`.
3. A line is received when its pieces received ≥ pieces ordered; when every line is received the order becomes `Completed` automatically.

#### Business Rules
- Lifecycle **Draft → Open → Completed**, plus **Cancelled** (a draft, or an open order without receipts). Confirming needs the karigar active and
  allowed for the branch; the number is gapless per company + financial year of the order date (D11); `numbering.job-order.format`
  (`JO/{FY:yy-yy}/{SEQ:4}`).
- Defaults: wastage % and making ₹/g from the category's `default_wastage_percent` / `default_making_per_gram` (Inventory `CategoryLookup`) – values
  per company, never constants. Wastage 0–30 %, making ≥ 0 → 400 `jobwork.line_invalid`. Lines change only while `Draft`; an `Open` order's terms
  are fixed (they decide the karigar's metal credit, J8).
- Promised date not before the order date. 1–50 lines.
- Job orders carry no value and publish no accounting event. Audit `purchasing.job-order.created|updated|cancelled|confirmed|completed`.

### 1.3 Metal issue and metal return

#### Workflow / Process
1. *Job work* tab *Metal issues & returns*, or *Issue metal* / *Return metal* on a job order: drawer with karigar, branch, date, job order
   (optional for an issue, information only), lines, note. The preview shows the fine weights, the karigar's balance before and after, and – with
   `inventory.cost.view` – the value.
2. `POST /api/v1/purchasing/metal-issues` (`kind` `Issue` / `Return`), `PUT`, `…/cancel`, `…/post`, `GET` list / detail / export, `POST …/preview`.
3. **Post** (one transaction + outbox, no Workflow – J11): balance row `FOR UPDATE`, re-check, number (`MI/…` or `MR/…`), ledger row(s), status
   `Posted`, stock status `Pending`, outbox **`JobWorkMetalPostedV1`**, audit.
4. Inventory posts a **`KarigarIssue`** / **`KarigarReturn`** stock document (source = Purchasing document) and answers
   **`JobWorkStockRecordedV1`** (stock document, value per line) or **`JobWorkStockRefusedV1`** (reason). Purchasing stores the value, sets stock
   `Issued` and publishes the accounting event **`JOBWORK_METAL_ISSUED`** (§1.6). A refusal leaves stock `Failed` with the reason and no accounting;
   *Retry stock* (`POST …/{id}/retry-stock`, `purchasing.jobwork.issue`) republishes the event (as returns, C6b).

#### Business Rules
- **Issue lines:** an `Open` lot of a **`Metal`** category in the document's branch (not at a `Karigar`, `InTransit` or `Melting` location), gross
  weight > 0 and ≤ the lot's open gross (checked through `StockService.GetLots` at save and posting → 409 `stock.lot_insufficient`); fine =
  gross × the lot's purity % (3 decimals). Lots of one metal per document → 400 `jobwork.metal_mixed`.
- **Issue while metal is owed:** when the karigar's balance for the branch and metal is a **credit**, an issue is refused → 409
  `jobwork.metal_owed` (*settle the owed metal first*, J9). Mixing a payable and a holding in one balance is not allowed.
- **Return lines:** category (`Metal` kind), karat and measured purity % (> 0, ≤ 100), gross weight > 0, receiving location of the branch (not
  `Karigar` / `InTransit` / `Melting`); Σ fine ≤ the karigar's **debit** balance → 409 `jobwork.metal_exceeds_balance`.
- Dates: not in the future; financial year exists, period open (as bills → 422 `period.not_found` / `period.not_open`).
- Numbers `numbering.metal-issue.format` (`MI/{FY:yy-yy}/{SEQ:4}`), `numbering.metal-return.format` (`MR/{FY:yy-yy}/{SEQ:4}`).
- Ledger: issue → Dr fine; return → Cr fine (one row per document and metal, with the document number).
- Audit `purchasing.metal-issue.created|updated|cancelled|posted|stock-refused|stock-retried` (and `metal-return.*`).

**Inventory (`KarigarIssue` / `KarigarReturn`):**
- The karigar's location is the active `Karigar` location of the karigar in the **source lot's warehouse** (issue) or the receiving location's
  warehouse (return). When none exists, Inventory **creates it** (code `K-{party code}`, name = karigar name from the event, J12).
- Issue: per line the lot weight is issued at its value (Average lot → pool average × fine, the pool goes down; Specific lot → cost share) and a
  **new `Specific` lot** of the same category, metal, purity % and fine weight is created at the karigar location with that value as its cost
  (the carrying value of metal at the karigar is fixed at issue – J13). One movement `JobWorkIssue` per line (from the branch location to the
  karigar location).
- Return: the returned fine weight is consumed from the karigar's lots of the branch and metal, **oldest first** (cost share); a new lot is
  received at the receiving location with that value (a `Metal` category lot is `Average` → its value joins the pool). Movements
  `JobWorkConsume` (karigar lots) and `JobWorkReturn` (new lot).
- No accounting event from Inventory: Purchasing publishes it with Inventory's values (as C6b, J14).

### 1.4 Job-work receipt

#### Workflow / Process
1. *Receive pieces* on an open job order, or *Job work* tab *Receipts*: drawer with job order, receipt date, receiving location, the
   karigar's own bill / challan no. (optional), and a **piece grid**: job order line, description, design, gross weight, stone weight, net
   (computed), stone details, **karigar's stone value**, hallmark charge, HUID. The live summary (server preview) shows per line: net fine,
   wastage allowance, consumption; for the receipt: the karigar's balance before, consumed from the karigar's metal, **metal owed** (fine and
   value at the board rate), balance after, making charges, piece costs (with `inventory.cost.view`).
2. `POST /api/v1/purchasing/job-receipts`, `PUT`, `…/cancel`, `…/post`, `…/preview`, `…/retry-stock`, `GET` list / detail / export.
3. **Post** (one transaction + outbox, no Workflow – J11): order and balance rows `FOR UPDATE`, re-check, number `JR/…`, ledger row, balance,
   pieces received on the order lines, status `Posted`, stock `Pending`, outbox **`JobWorkReceiptPostedV1`**, audit.
4. Inventory posts a **`KarigarReceipt`** document: pieces created `InStock` at the receiving location (tag numbers from `numbering.tag.format`),
   karigar lots consumed; answers `JobWorkStockRecordedV1` (pieces with tag numbers, consumed value per line). Purchasing stores the tags and values,
   stock `Issued`, publishes **`JOBWORK_METAL_RECEIVED`** (§1.6). A refusal → stock `Failed`, *Retry stock*.

#### Business Rules
- Job order `Open`, of the receipt's branch; pieces per line ≤ pieces ordered − received (→ 409 `jobwork.line_complete`); 1–100 pieces.
- Piece: category and karat = the order line's; gross > 0, stone ≥ 0, **net = gross − stone** > 0; HUID 6 upper-case letters / digits, required
  when the category is hallmark-required (IM-D1 flag), unique per company among existing pieces and the receipt (checked through
  `StockService.GetPieces` by HUID → 409 `jobwork.huid_duplicate`); stone value, hallmark charge ≥ 0; description 1–200 characters (default the
  line's).
- **Consumption per piece (J7):** net fine = net × purity % (3 decimals); **allowance = net × wastage % ÷ 100** (3 decimals, the order line's %);
  consumption = net fine + allowance. Weight lost above the allowance is not credited: it stays on the karigar's debit balance (charged to the
  karigar).
- **Metal from the karigar's balance (J8):** available = max(balance, 0) for the branch and metal; consumed from issued metal = min(Σ consumption,
  available); **owed fine = Σ consumption − consumed from issued metal**.
- **Owed value (J10):** owed fine × basis board rate × 100 ÷ basis purity % (2 decimals) – the rate of the metal's rate-basis purity (24K) in force
  at the receipt date (`RateService.GetRate`, end of the receipt date in the company time zone). No rate while metal is owed → 422 `rate.missing`.
  Example: 24K ₹14,462/g at 99.9 % → ₹14,476.48 per fine gram.
- **Piece cost:** `cost_metal` = the piece's share (by consumption) of the consumed karigar-lot value + its share of the owed value (the last piece
  takes the remainder); `cost_making` = making ₹/g × net (2 decimals); `cost_stone` = karigar's stone value; `cost_hallmark` = hallmark charge.
- Ledger: Cr Σ consumption (fine). The balance row keeps `owed_fine` and `owed_value` (the carrying value of the payable; §2).
- Receiving location: active, of the branch, not `Karigar` / `InTransit` / `Melting` → 400 `jobwork.location_invalid`.
- Numbers `numbering.job-receipt.format` (`JR/{FY:yy-yy}/{SEQ:4}`). Audit `purchasing.job-receipt.*`.

**Making charges and karigar stones in money (J15):** the receipt **accrues** them (Cr *Job-work charges accrued* in its journal). The karigar's tax
invoice for making / stones / hallmarking is entered as a **supplier bill** with `Service` / `Stone` lines and GST as today (`SupplierBills.md`);
the company maps those job-work categories to *Job-work charges accrued* (Dr), so the accrual clears and the payable and input GST come from the
bill. Purchasing does not link the bill to the receipt in C7 (the accrual account is reconciled in C11).

### 1.5 Karigar metal ledger and balances

#### Workflow / Process
1. *Purchasing → Karigar metal*: balances per karigar, branch and metal (fine weight with Dr / Cr, owed value with `purchasing.metal.view`),
   filter by branch, karigar, metal; export. Row click → the karigar's ledger (date, document number and type, Dr fine, Cr fine, running
   balance, owed value change) with links to the documents; tab *Settlements* (C7b).
2. `GET /api/v1/purchasing/karigar-metal/balances`, `GET …/karigar-metal/{partyId}/ledger?unitId&metalId&from&to`, exports.

#### Business Rules
- `karigar_metal_ledger` rows are **append-only** (trigger; no UPDATE / DELETE grant). Every posted issue, return, receipt and settlement writes
  exactly one row per metal; corrections only by new documents.
- `karigar_metal_balances` (company, branch, karigar, metal): `fine_balance` (Dr +, Cr −), `owed_fine` (= max(−fine_balance, 0)), `owed_value`;
  locked `FOR UPDATE` by every posting of that karigar and metal (one writer). Σ ledger = balance (JW-08 checks it with SQL).
- Branch scope: balances and ledgers of the user's branches only.

### 1.6 Accounting events (Purchasing → Accounting Engine)

Published by Purchasing **after Inventory's answer** (values from Inventory, J14); source module `Purchasing`; posting policy `AutoPost`;
dimensions `branch`, `partyCategory`, `itemCategory`; **no party control line** (no open item). Every account is a mapping rule (data, P4-Q8 – the
client's accountant confirms the accounts; the test set-up uses fixed-account rules).

| Event | Component | Sides | Lines | Typical mapping |
|---|---|---|---|---|
| **`JOBWORK_METAL_ISSUED` v1** (J16) | `MetalIssued` | Dr, Cr | per item category of the lot | Dr *Stock with job workers*; Cr Inventory – *category* |
| | `MetalReturned` | Dr, Cr | per item category of the new lot | Dr Inventory – *category*; Cr *Stock with job workers* |
| **`JOBWORK_METAL_RECEIVED` v1** | `PieceValue` | Dr | per item category of the pieces | Dr Inventory – *category* (necklaces, chains …) = Σ piece cost |
| | `MetalConsumed` | Cr | per item category of the consumed karigar lots | Cr *Stock with job workers* (consumed carrying value) |
| | `MetalOwed` | Cr | one | Cr *Metal payable – job workers* (owed value) |
| | `JobWorkCharges` | Cr | one | Cr *Job-work charges accrued* (making + stones + hallmarking) |

- `Document`: type `MetalIssue` / `MetalReturn` / `JobReceipt`, id, number, date, branch, party id (karigar, for `partyCategory`); narration
  *"Job-work receipt JR/26-27/0001 – {karigar} – JO/26-27/0001"*. Amounts positive, 2 decimals, zero lines left out; Σ Dr = Σ Cr.
- Answers `AccountingPostingCompletedV1` / `FailedV1` are dispatched to the document (as bills, J21); a missing mapping is a reprocessable posting
  exception and the document shows *Accounting failed*.
- Value-free documents (every line value 0) publish nothing (`NotRequired`).

### 1.7 API, permissions, settings, screens (C7a)

| Endpoint | Permission |
|---|---|
| `GET job-orders`, `/{id}`, `/export`; `GET metal-issues`, `job-receipts` (lists, detail, export); `POST …/preview`; `GET form/karigars?q=`, `form/karigar-lots?unitId&metalId` (branch `Metal` lots), `form/job-order-lines?jobOrderId`, `form/receiving-locations?unitId` | `purchasing.jobwork.view` (exports `purchasing.jobwork.export`) |
| create / update / cancel / confirm / complete job orders | `purchasing.jobwork.create` |
| create / update / cancel / post / retry-stock metal issues and returns | `purchasing.jobwork.issue` |
| create / update / cancel / post / retry-stock job-work receipts | `purchasing.jobwork.receive` |
| `GET karigar-metal/balances`, `karigar-metal/{partyId}/ledger` (+ export) | `purchasing.metal.view` (exports `purchasing.metal.export`) |
| values (lot cost, piece cost) in previews and details | additionally `inventory.cost.view` (forwarded user claim; masked otherwise) |

- Settings: `numbering.job-order.format` (`JO/{FY:yy-yy}/{SEQ:4}`), `numbering.metal-issue.format` (`MI/…`), `numbering.metal-return.format`
  (`MR/…`), `numbering.job-receipt.format` (`JR/…`); Inventory: `numbering.stock-karigar-issue.format` (`KIS/{FY:yy-yy}/{SEQ:4}`),
  `numbering.stock-karigar-return.format` (`KRT/…`), `numbering.stock-karigar-receipt.format` (`KRC/…`).
- Events published: `JobWorkMetalPostedV1`, `JobWorkReceiptPostedV1`, `JobWorkMetalAccountingPostedV1` (`JOBWORK_METAL_ISSUED`),
  `JobWorkReceiptAccountingPostedV1` (`JOBWORK_METAL_RECEIVED`), `AuditRecordedV1`. Consumed: `JobWorkStockRecordedV1` /
  `JobWorkStockRefusedV1`, accounting answers.
- Screens (help per screen; drawers laid out like the C5 / C6 documents; figures from the preview endpoints):

| Route | Screen | Highlights |
|---|---|---|
| `/purchasing/job-work` | Job work | Tabs *Job orders* · *Metal issues & returns* · *Receipts*; job order drawer and detail (progress per line, *Issue metal*, *Return metal*, *Receive pieces*, *Complete*); metal document drawer (lot picker with open fine, fine computed by the server, balance before / after); receipt drawer (piece grid, consumption summary, owed metal with the board rate, tags after posting); stock / accounting status tags, *Retry stock* |
| `/purchasing/karigar-metal` | Karigar metal | Balances (Dr / Cr fine, owed value), ledger drawer with running balance and document links; tab *Settlements* (C7b) |

### 1.8 Acceptance criteria C7a (`JobWork.Tests.ps1`)

Set-up: company with branches B1 (Kerala) and B2, karigars K1 / K2 (`JobWorker`) and a `Trade` supplier, categories (bullion `Metal` GST3,
necklace and chain `Jewellery` with default making 450 / wastage 6 %, hallmark-required necklace), purities 24K 99.9 % (basis) and 22K 91.6 %,
board rate 24K ₹14,462/g, bullion lots received by a C5 supplier bill, mapping rules (fixed accounts *Stock with job workers*, *Metal payable – job
workers*, *Job-work charges accrued*, inventory by category), open periods, users.

| Id | Criterion |
|---|---|
| JW-00 | Schema: tables, checks, indexes, guard triggers (ledger append-only), grants; `purchasing.jobwork.*` / `purchasing.metal.view|export` keys; settings; menu items *Job work*, *Karigar metal*; Inventory types `KarigarIssue` / `KarigarReturn` / `KarigarReceipt`, movement types; catalogue `JOBWORK_METAL_ISSUED`, `JOBWORK_METAL_RECEIVED` |
| JW-01 | Job order: draft with defaults from the category (making 450, wastage 6), update, cancel; confirm → `JO/yy-yy/0001` gapless, `Open`, lines fixed (PUT 409); validation codes with fields (karigar type, karat of another metal, wastage > 30, promised before order); complete; cancel of an open order with a receipt refused |
| JW-02 | Metal issue: 50.050 g of 24K bullion (fine 50.000) to K1 → `MI/…`, ledger Dr 50.000, Inventory `KarigarIssue` with a `Specific` lot of 50.000 fine at K1's karigar location (created on demand, `K-{code}`), pool lowered by the issue value, lot value = issue value; journal Dr *Stock with job workers* / Cr inventory bullion = value; issued more than the lot's open weight 409 |
| JW-03 | Job-work receipt (worked example): necklace 22K gross 40.000, stone 2.000 → net 38.000, fine 34.808, allowance 6 % = 2.280, consumption 37.088; K1 balance 50.000 → 12.912 Dr; piece `InStock` with a tag and HUID; piece cost = consumed share (37.088 ÷ 50.000 of the lot value) + making 450 × 38 = 17,100.00 + stones + hallmark; journal Dr inventory necklace, Cr *Stock with job workers*, Cr *Job-work charges accrued*; no `MetalOwed` |
| JW-04 | Metal return: 10.000 g at 99.9 % → fine 9.990 back to a bullion lot (pool), K1 balance 2.922 Dr = the karigar lot's open fine (loss above the allowance stays on K1); journal Dr inventory bullion / Cr *Stock with job workers*; return above the debit balance 409 `jobwork.metal_exceeds_balance` |
| JW-05 | Metal owed: chain 22K net 20.000 (fine 18.320, allowance 1.200, consumption 19.520) with K1 holding 2.922 → owed 16.598 fine valued at ₹14,476.48 per fine gram (24K rate ÷ 99.9 %) = **₹2,40,280.56**; ledger 2.922 → −16.598 (Cr); balance owed value = 2,40,280.56; journal Cr *Metal payable – job workers*; no board rate on the date → 422 `rate.missing`; an issue to K1 while metal is owed 409 `jobwork.metal_owed` |
| JW-06 | HUID: missing for a hallmark-required category 400; duplicate of an existing piece or within the receipt 409 `jobwork.huid_duplicate`; pieces above the ordered count 409 `jobwork.line_complete`; order completes automatically when every line is received |
| JW-07 | Stock refusal: the karigar lot changed in Inventory after posting (test harness consumes it) → `JobWorkStockRefusedV1`, stock `Failed` with the reason, no accounting event; *Retry stock* after the cause is fixed → `Issued` and the journal; retry audited |
| JW-08 | Ledger and balance rule (X7): Σ ledger rows = balance per karigar, branch and metal; debit balance = Σ open fine of the karigar's lots (SQL across `nexora_purchasing` and `nexora_inventory`); ledger rows immutable for the runtime role (UPDATE / DELETE refused) |
| JW-09 | Accounting: one journal per document even when the event is delivered twice; missing mapping → *Accounting failed* + posting exception, reprocess → *Posted*; document and journal numbers linked |
| JW-10 | Permissions and scope: viewer cannot create / issue / receive (403); costs masked without `inventory.cost.view`; another branch's documents 404 and balances hidden; exports audited; option endpoints under `purchasing.jobwork.view` |
| JW-11 (outage) | Inventory stopped: preview / save of issues and receipts 503 (lots, HUID check), nothing saved; a document posted before the stop gets its stock document and journal after the restart |
| JW-12 (outage) | Accounting Engine stopped: documents post with stock `Issued` and accounting `Pending`; after the restart the journals exist |

Closed suites: **AP-14** (`AutoPosting.Tests.ps1`: `JOBWORK_METAL_ISSUED` and `JOBWORK_METAL_RECEIVED` with category lines and fixed accounts, a
missing rule as a posting exception), `EventMapping` EM-01 (catalogue count), `PurchaseBills` PB-00 (Purchasing table list), `Stock` (document and
movement types).

---

## 2. Fine-gold settlement (C7b)

### 2.1 Settlement document

#### Key Entities
- **Metal settlement:** company, branch, karigar, metal, date, our **number** `MS/…`, status, note, lines (bullion lots given: lot, gross, fine),
  Σ fine, **payable relieved** (carrying value), **inventory cost** (from Inventory), **gain / loss**, approval, stock and accounting status.

#### Workflow / Process
1. *Supplier payment* modal (client screen): *Settlement* **Money | Fine gold weight**. *Fine gold weight* is enabled for karigars with owed metal
   in the branch (the supplier drop-down shows the money balance and, for karigars, the metal balance – *"Ramesh Goldsmith Works · ₹0 · 16.598 g
   owed"*). The modal then shows: metal, **owed fine**, lot grid (branch `Metal` lots of that metal with open gross, purity, fine), gross to give
   per lot, Σ fine, owed after; with `inventory.cost.view` the payable relieved, the inventory cost at the current average and the gain / loss
   (preview). Buttons *Cancel*, *Save draft*, **Post settlement**.
2. `POST /api/v1/purchasing/metal-settlements` (draft), `PUT`, `…/cancel`, `…/post`, `…/preview`, `…/retry-stock`, `GET` list / detail / export;
   listed on *Karigar metal* tab *Settlements* (not in the money payment list, J18).
3. **Post** = save + submit through Workflow type **`purchasing.metal-settlement`** (`ApprovalRequiredWithoutRule = false`: no rule → approved
   automatically; the client adds a rule from 0 to always approve – plan §9.1, J19). The approval answer: balance row `FOR UPDATE`, re-check,
   number, ledger Dr fine, balance (owed fine and owed value reduced), status `Posted`, stock `Pending`, outbox **`MetalSettlementPostedV1`**,
   audit. A failed re-check at the answer → `Rejected` with the reason (as bills).
4. Inventory posts a **`MetalSettlement`** stock document: the lot weight leaves the company (movement `SettlementIssue`, Average lot at the pool
   average, Specific at its cost share) and answers `JobWorkStockRecordedV1` with the inventory cost. Purchasing stores it, stock `Issued`, and
   publishes **`METAL_SETTLEMENT_POSTED`** (§2.2). A refusal → stock `Failed`, *Retry stock*.

#### Business Rules
- Karigar of type `JobWorker`; metal with an owed balance in the branch → else 409 `metal.nothing_owed`; Σ fine ≤ owed fine → else 409
  `metal.settlement_exceeds_owed` (over-settlement is not offered, J20).
- Lots: `Open`, `Metal` category of the settlement metal, of the branch, not at a `Karigar` / `InTransit` / `Melting` location; gross ≤ open gross;
  fine = gross × purity % (3 decimals).
- **Payable relieved (J17):** owed value × settled fine ÷ owed fine (2 decimals); a settlement that clears the owed fine takes the whole owed value
  (no remainder stays on *Metal payable*). **Gain / loss** = payable relieved − inventory cost.
- Date rules as §1.3; numbers `numbering.metal-settlement.format` (`MS/{FY:yy-yy}/{SEQ:4}`); Inventory `numbering.stock-metal-settlement.format`
  (`MST/{FY:yy-yy}/{SEQ:4}`).
- Audit `purchasing.metal-settlement.created|updated|cancelled|submitted|posted|rejected|stock-refused|stock-retried`.

### 2.2 Accounting event `METAL_SETTLEMENT_POSTED` v1

| Component | Sides | Lines | Typical mapping |
|---|---|---|---|
| `PayableSettled` | Dr | one | Dr *Metal payable – job workers* (payable relieved) |
| `InventoryIssued` | Cr | per item category of the lots | Cr Inventory – *category* (inventory cost) |
| `SettlementGain` | Cr | one | Cr *Metal gain / loss* (relieved > cost) |
| `SettlementLoss` | Dr | one | Dr *Metal gain / loss* (relieved < cost) |

Document type `MetalSettlement`, party id = karigar; narration *"Fine-gold settlement MS/26-27/0001 – {karigar} – 10.000 g"*.

### 2.3 API, permissions, settings, screens (C7b)

| Endpoint | Permission |
|---|---|
| `GET metal-settlements` (list, detail, export), `POST …/preview`, `GET form/settlement-lots?unitId&metalId`; metal balance in `form/payment-suppliers` | `purchasing.metal.view` (export `purchasing.metal.export`) |
| create / update / cancel / post / retry-stock | `purchasing.metal.settle` |
| Workflow levels of type `purchasing.metal-settlement` | `purchasing.metal.approve` |

The payment modal shows the *Fine gold weight* option only with `purchasing.metal.settle`; the money path is unchanged (`SupplierPayments.md`).

### 2.4 Acceptance criteria C7b (`MetalSettlement.Tests.ps1`)

| Id | Criterion |
|---|---|
| MS-00 | Schema (settlement tables, checks, guards, grants), keys `purchasing.metal.settle|approve`, settings, Workflow type, Inventory type `MetalSettlement`, catalogue `METAL_SETTLEMENT_POSTED` |
| MS-01 | Draft from the payment modal endpoints: karigar options with metal balance; lots of the branch and metal; validation codes with fields (`metal.nothing_owed`, `metal.settlement_exceeds_owed`, lot of another metal / branch / location type) |
| MS-02 | Partial settlement: K1 owes 16.598 g (₹2,40,280.56); settle 10.010 g of 24K (fine 10.000) → `MS/yy-yy/0001`, payable relieved = 2,40,280.56 × 10.000 ÷ 16.598 = **₹1,44,764.77**, inventory cost from Inventory (pool average), gain / loss = the difference; journal Dr *Metal payable*, Cr inventory bullion, Cr gain or Dr loss; balance −6.598 with owed value 95,515.79 |
| MS-03 | Final settlement clears the owed fine exactly and takes the whole remaining owed value (balance 0.000, owed value 0.00); an issue to K1 is allowed again |
| MS-04 | Approval: an amount rule → `Submitted`, the approver posts it; rejection → `Rejected`, nothing moves; owed metal reduced by another settlement before the answer → `Rejected` `metal.settlement_exceeds_owed` |
| MS-05 | Stock refusal (lot gone after the re-check) → stock `Failed`, no journal; *Retry stock* after a new receipt → posted |
| MS-06 | Permissions: the *Fine gold weight* data and endpoints 403 without `purchasing.metal.settle` / `.view`; costs masked without `inventory.cost.view`; another branch 404 |
| MS-07 (outage) | Inventory stopped: preview / save 503; a settlement posted before the stop gets its stock document and journal after the restart |

Closed suites: **AP-15** (`METAL_SETTLEMENT_POSTED` gain and loss cases), EM-01, PB-00, `SupplierPayments` (supplier options unchanged for money).

---

## As-built

### C7a (Sprint 20 – karigar job work)

| Id | As built | Reason |
|---|---|---|
| AB-C7a-1 | REST under `/api/v1/purchasing/job-orders`, `metal-issues` (issues **and** returns, `kind` = `Issue` / `Return`; list, `export`, get, create, update, `{id}/cancel`, `{id}/post`, `{id}/retry-stock`, `preview`), `job-receipts` (same verbs), `karigar-metal/balances` (+ `export`), `karigar-metal/{partyId}/ledger` (+ `export`) and `job-work/form/options`, `karigars`, `karigar-lots`, `job-order-lines`, `receiving-locations`; the gateway reaches them through the existing `purchasing/{everything}` route (Development only, as D-C2-3) | One controller file `JobWorkController.cs`; metal issue and return share one document type and table |
| AB-C7a-2 | The ledger endpoint needs `unitId` and `metalId` (with optional `from` / `to`); the balances list takes the karigar names from the Party gRPC service at read time | A balance is per company, branch, karigar and metal (§17); names are not copied into `karigar_metal_balances` |
| AB-C7a-3 | A job order has one metal (every line's purity belongs to the same metal, `jobwork.metal_mixed`) and no design / image capture; the stone details are free text (≤ 300) | Fine balances are per metal; design capture is not in the C7a requirements |
| AB-C7a-4 | Extra columns: `job_order_number` on metal documents and receipts, `lot_number` on metal document lines | Lists and exports show them without a join or a cross-service call |
| AB-C7a-5 | The metal issue / return preview shows weights and the balance before and after, **no value** | The value is the lot cost, known only after Inventory moves the metal (stock answer); cost is shown with `inventory.cost.view` on the posted document |
| AB-C7a-6 | Posting saves the re-validated draft lines / pieces first, then posts, in one transaction | The line and piece guard triggers refuse changes once the parent is `Posted` (F-C7a-1) |
| AB-C7a-7 | The Inventory test harness `POST api/v1/inventory/test/karigar-consume` (`Harness:Enabled` **and** Development) consumes fine from a karigar's lots | JW-07 needs a karigar lot changed after posting; no production path does this |
| AB-C7a-8 | Menu items *Job work* (`purchasing.jobwork.view`) and *Karigar metal* (`purchasing.metal.view`) with placeholder permissions seeded by User Administration, as F-C6b-2 | The menu item's permission must exist before the Purchasing catalogue registers |
| AB-C7a-9 | `EventMapping` EM-01 counts **11** definitions; `PurchaseBills` PB-00 lists the 8 new tables; `AutoPosting` AP-14 checks both job-work events (receipt journal 100,000 = 60,000 + 25,000 + 15,000) and an unmapped `MetalReturned` as `mapping.missing` | Closed suites follow the catalogue and the schema |

Test notes: the JW set-up uses stand-in accounts 1141 (*Stock with job workers*), 2141 (*Metal payable – job workers*) and 2121
(*Job-work charges accrued*); JW-08 checks the X7 lot rule for K1 only (K2's lots were changed by the JW-07 harness); JW-09's "delivered
twice" is checked as one journal per document. `MetalReturned` stays unmapped until JW-09.

Fixes found by the runs: **F-C7a-1** posting a metal document or a job-work receipt failed with `record_immutable` – the refreshed draft
lines and the status change went to the database in one save, so the line guard saw a `Posted` parent; the draft is now saved first
inside the posting transaction (AB-C7a-6). **F-C7a-2** JW-00 expected 6 guard triggers; the migration has 7 (metal documents and receipts
share one guard function, each table has its own trigger) – test corrected.

### C7b (Sprint 20 – fine-gold settlement)

| Id | As built | Reason |
|---|---|---|
| AB-C7b-1 | REST under `/api/v1/purchasing/metal-settlements` (list, `export`, get, create, update, `{id}/cancel`, `{id}/post` = submit for approval, `{id}/retry-stock`, `preview`, `form/settlement-lots`); `GET /api/v1/purchasing/form/payment-suppliers` now answers `PaymentSupplierOptionDto` (the old fields + `metalBalances`, filled only with `purchasing.metal.view` and a `unitId`) | The payment modal shows a karigar's owed metal without a second call; users without metal view see the old shape with an empty list |
| AB-C7b-2 | The settlement preview shows owed fine before / after and (with `inventory.cost.view`) the owed value and the payable relieved, **no inventory cost or gain / loss** | As AB-C7a-5: the cost is the lot cost, known only after Inventory issues the metal; cost and gain / loss show on the posted settlement |
| AB-C7b-3 | Submit and the approval answer re-check the saved settlement (owed fine, lots, period) without rewriting its lines; the balance row is locked, the payable relieved is computed and the owed fine / value reduced **at posting** (the approval answer) | The line guard allows line changes in Draft only (F-C7a-1); the owed value must be split at the balance as it stands when the settlement posts |
| AB-C7b-4 | Payable relieved = owed value × fine ÷ owed fine (2 decimals); a settlement of the whole owed fine takes the whole owed value; gain / loss = relieved − Inventory's cost; journal `METAL_SETTLEMENT_POSTED`: `PayableSettled` Dr, `InventoryIssued` Cr per category, `SettlementGain` Cr or `SettlementLoss` Dr | Worked example: 16.598 g worth ₹2,40,280.56; 10.000 g relieves ₹1,44,764.77, leaving 6.598 g worth ₹95,515.79 |
| AB-C7b-5 | Extra column `lot_number` on settlement lines; the settlement number is unique per (company, number); the contract line record is `MetalSettlementLotLine` | Lists and exports without a cross-service call; the name avoids a clash with the domain `MetalSettlementLine` |
| AB-C7b-6 | Inventory document type `MetalSettlement` (`MST/{FY:yy-yy}/{SEQ:4}`), movement `SettlementIssue`, issued from open metal lots of the settlement's metal in the branch, not at a karigar, in-transit or melting location; user-created `MetalSettlement` documents are refused (404) | Only Purchasing creates settlements; Inventory applies the same lot rule as the Purchasing re-check |
| AB-C7b-7 | App: *Money / Fine gold weight* switch on a **new** supplier payment for users with `purchasing.metal.settle` (the settlement editor in the modal, branch and karigar carried over); the karigar's owed metal shows as a tag in the supplier list; *Karigar metal* has tabs *Balances* and *Settlements* (list, export, drawer with *Retry stock*) | The switch does not check whether the chosen karigar owes metal; the editor's metal list shows only owed metals, and the server refuses with `metal.nothing_owed` |
| AB-C7b-8 | Closed suites: `EventMapping` EM-01 counts **12** definitions; `PurchaseBills` PB-00 lists the 2 new tables; `JobWork` JW-00 expects the metal keys with `approve` and `settle`; `AutoPosting` AP-15 checks a gain and a loss journal | Closed suites follow the catalogue, the schema and the permission catalogue |

Test notes: `MetalSettlement.Tests.ps1` continues the JobWork story (the runner loads `JobWork.Tests.ps1` first for
`-Suite MetalSettlement`). K1 starts owing more than the worked example's 16.598 g (JW-06's two necklaces add owed metal), all at
₹14,476.48 a fine gram, so 10.000 g still relieves exactly ₹1,44,764.77; the tests read the starting balance instead of fixing it.
Stand-in accounts of the IFRS chart: 2141, 1131, 4910 *Other income* (gain), 5100 *Cost of goods sold* (loss). Case order differs
from the table above: MS-03 approval, MS-04 refusal, MS-05 final settlement (the owed metal must remain for the first two). MS-04
makes Inventory's refusal deterministic: the processed-event insert of `nexora_inventory_app` is revoked (as `Set-ConsumerFailure`
for the Sample service) until the settlement message is dead-lettered; an adjustment then takes the lot below the settlement weight,
the grant is restored and the dead letter replayed – no product test hook. MS-07 creates new owed metal with a job-work receipt.

Fixes found by the runs: none in the product code; the suite's stand-in accounts (the IFRS chart has no 4940 / 7895), the starting
balance, two Inventory column names and the MS-04 lot weights (an emptied lot closes and takes no adjustment In) were test errors.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, mappings, wastage / making defaults, board rates, number formats, approval levels or limits in business logic; they are mappings, category defaults, board rates, settings and Workflow rules
- Purchasing never writes GL: it publishes accounting events; Inventory never values Purchasing's job-work documents in the GL itself
- Karigar metal ledger rows are append-only; the debit balance must always equal the karigar's open lot fine weight in Inventory
- GSTINs are sensitive (masked in lists, exports and the audit, never logged); stock cost is shown only with `inventory.cost.view`

---

Author: admin@nexroa.com · © 2026 NEXORA. All rights reserved.
