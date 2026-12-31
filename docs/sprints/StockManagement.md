This file defines **Stock Management** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C4 (Sprint 18) |
| Service | **Inventory** – `Api/src/Services/Inventory` (C3), database `nexora_inventory` / schema `inventory`; changes in Accounting Configuration, Accounting Engine, Configuration, BuildingBlocks; App *Inventory* menu |
| Depends on | `Phase4_Overview.md` §4, `InventoryMasters.md` (metals, purities, categories, designs, warehouses / locations), `BoardRates.md`, `AccountingEventMapping.md` (events, mappings, posting exceptions), `ApprovalWorkflow.md`, `FinancialPeriods.md` (`PeriodService`) |
| Decisions | P4-Q5 (specific cost for pieces, weighted average per fine gram for metal), P4-Q17 (HUID; per-category flag IM-D1), P4-Q21 (tag no. = Code 128 barcode, PDF labels, keyboard-wedge input), P4-Q23 (number formats); C4 decisions W1–W20 in `Phase4_C4_Task_Plan.md` §7 |
| Status | Written 2026-12-18 – **awaiting review (G1-C4)**. Physical design: `Phase4_Database_Design.md` §10–§11 |

---

## 1. Stock Management

### 1.1 Stock model
The business holds two kinds of stock:

- **Tagged pieces** – finished jewellery, one row per piece with its own tag number (also its barcode), weights, karat, HUID and
  **specific cost** (P4-Q5).
- **Lots** – stock held by weight: **metal lots** (bullion, old gold, scrap; category kind `Metal`, valued at the company's
  **weighted-average cost per fine gram of the metal**) and **untagged jewellery lots** (finished jewellery bought by weight and
  not yet tagged; category kind `Jewellery`, **specific lot cost** that moves to the pieces when they are tagged).

Every change of stock is a row in the **stock ledger** (`stock_movements`, append-only). Rows are created only by **stock
documents** (receipt, tagging, transfer, adjustment, melt, stock count) and, from C5 / C7 / C9 on, by the events of supplier
bills, job-work receipts and sales invoices. Stones are held as details and value on pieces; separate stone stock is not part of
Phase 4 C4 (W4).

#### Business Rules
- Weights in grams with 3 decimals (`numeric(12,3)`), purity % with 4 decimals, money `numeric(19,4)` (overview §4.2).
- Piece: **net = gross − stone weight** (stone weight ≥ 0, net > 0); **fine = round(net × purity % / 100, 3)**.
- Lot: no stones; **fine = round(gross × purity % / 100, 3)**. A lot carries the purity of its master row and a **purity %**
  that defaults to the master value and may differ for measured (melted / assayed) metal.
- Pieces and lots belong to one branch (unit) and sit in one location of a warehouse of that branch (`IUnitScoped`).
- Nothing is deleted. Corrections are new documents (adjustment, transfer); the ledger is never updated.

### 1.2 Tagged pieces

#### Key Entities
- **Piece:** company, branch, **tag no.** (unique per company), category (`Jewellery`), design (optional), description, metal,
  purity, **gross / stone / net / fine weight**, stone details, stone value, **HUID** and hallmark date (optional), location,
  **status**, cost (metal, making, stones, hallmarking, total), source document and source lot.
- **Status:** `InStock`, `Reserved`, `InTransit`, `Melted`, `WrittenOff` (C4); `OnApproval`, `WithKarigar`, `Sold` (used from C7 /
  C9 on; part of the check constraint from C4). A returned piece goes back to `InStock` (no `Returned` status – deviation SM-D1).

#### Workflow / Process
1. Pieces are created by a posted **opening-stock receipt** (§1.5) or by **tagging** an untagged jewellery lot (§1.6); from C5 / C7
   also by supplier bills and job-work receipts.
2. `GET /api/v1/inventory/pieces` (filters: branch, location, category, purity, status, design, HUID present, text on tag /
   description), `GET …/pieces/{id}`, `GET …/pieces/by-tag/{tag}` (barcode input), `GET …/pieces/{id}/history` (its movements),
   `GET …/pieces/export` (`inventory.stock.view` / `.export`).
3. `PUT …/pieces/{id}/huid` sets or corrects the HUID and hallmark date (`inventory.tag.create`, audited with previous / new value).

#### Business Rules
- Tag numbers come from `numbering.tag.format` (default `{BRANCH}{SEQ:6}`, `{BRANCH}` = branch code) through a per-branch
  sequence taken inside the posting transaction (no gaps when a posting fails). The result must be 1–30 characters of `A–Z`,
  `0–9`, `-` (Code 128 label, keyboard-wedge scanners) → otherwise 409 `stock.tag_format_invalid` and nothing is posted.
- **HUID:** exactly 6 letters / digits, stored in upper case, unique per company over all pieces → 400 `stock.huid_invalid` /
  409 `stock.huid_duplicate`. It may be set at receipt, at tagging or later; it cannot change once the piece is `Sold` or
  `Melted` → 409 `stock.piece_locked`. The rule "HUID before sale" for categories with `huid_required` is enforced by Sales (C9).
- The status changes only through movements and reservations (never through a direct edit). Weights never change after posting;
  a wrong weight is corrected by an adjustment (write-off and re-receipt of the corrected piece).
- Costs are shown only to holders of `inventory.cost.view` (lists, detail, exports, gRPC answers to users); without it the cost
  fields are `null` and the columns are hidden (overview §4.8).

#### Table Design

TableName :stock_pieces

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| unit_id | Branch | uuid | Yes | | organizations (projection) |
| tag_no | Tag number = barcode (unique per company ignoring case) | varchar(30) | Yes | | |
| category_id | Item category (`Jewellery`) | uuid | Yes | | item_categories |
| design_id | Design | uuid | No | | designs |
| description | Description | varchar(200) | Yes | | |
| metal_id, purity_id | Metal and purity | uuid | Yes | | metals, purities |
| purity_percent | Purity % at receipt | numeric(7,4) | Yes | | |
| gross_weight, stone_weight, net_weight, fine_weight | Weights (g) | numeric(12,3) | Yes | stone 0 | |
| stone_details | Stone description | varchar(300) | No | | |
| huid | Hallmark unique id | varchar(6) | No | | |
| hallmarked_on | Hallmark date | date | No | | |
| location_id | Current location | uuid | Yes | | locations |
| status | Piece status (check) | varchar(15) | Yes | `InStock` | |
| cost_metal, cost_making, cost_stone, cost_hallmark, cost_total | Specific cost | numeric(19,4) | Yes | 0 | |
| source_document_id | Creating document | uuid | Yes | | stock_documents |
| source_lot_id | Lot it was tagged from | uuid | No | | stock_lots |
| audit columns, xmin | | | Yes | | |

### 1.3 Lots and valuation

#### Key Entities
- **Lot:** company, branch, **lot no.** (unique per company), category (`Metal` or `Jewellery`), metal, purity, purity %, gross and
  fine weight received, **open gross / open fine weight**, valuation (`Average` for `Metal` categories, `Specific` for untagged
  jewellery), cost received and **open cost** (Specific only), location, status (`Open` / `Closed`), source document.
- **Metal cost pool:** per company and metal – fine weight and value of all `Average` lots; average cost per fine gram = value ÷
  fine weight.

#### Workflow / Process
1. `GET /api/v1/inventory/lots` (filters as pieces), `GET …/lots/{id}`, `GET …/lots/{id}/history`, `GET …/lots/export`.
2. `GET /api/v1/inventory/stock-summary` (by branch / location / category / purity: pieces, gross / net / fine weight, value) and
   `GET …/stock-summary/export` (`inventory.stock.view` / `.export`; value with `inventory.cost.view` only).

#### Business Rules
- Lot numbers come from `numbering.lot.format` (default `L{BRANCH}{SEQ:6}`), same rules as tag numbers.
- **Average lots:** a receipt adds its cost and fine weight to the metal pool; every issue (adjustment out, melt input) is valued
  at the pool's **current average × fine weight issued** (rounded to 2 decimals) and lowers the pool by that value. The pool row
  is locked for the duration of the posting (one writer per company and metal).
- **Specific lots:** an issue takes **open cost × fine issued ÷ open fine** (the last issue takes the remaining open cost, so no
  rounding remainder stays).
- A lot closes when its open fine weight reaches 0. Issuing more than the open weight → 409 `stock.lot_insufficient`.
- Stock value = Σ piece cost of pieces in stock + Σ open cost of Specific lots + Σ pool value. The stock summary and the
  reconciliation with the GL (C11, exit X6) use this figure.

#### Table Design

TableName :stock_lots

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id, unit_id | Company, branch | uuid | Yes | | organizations (projection) |
| lot_no | Lot number (unique per company ignoring case) | varchar(30) | Yes | | |
| category_id | Category (`Metal` / `Jewellery`) | uuid | Yes | | item_categories |
| metal_id, purity_id | Metal, nominal purity | uuid | Yes | | metals, purities |
| purity_percent | Purity % (measured or nominal) | numeric(7,4) | Yes | | |
| valuation | `Average` / `Specific` (check) | varchar(10) | Yes | | |
| gross_weight, fine_weight | Received weights (g) | numeric(12,3) | Yes | | |
| open_gross_weight, open_fine_weight | Remaining weights (g) | numeric(12,3) | Yes | | |
| cost_received, open_cost | Cost (Specific lots; 0 for Average) | numeric(19,4) | Yes | 0 | |
| location_id | Location | uuid | Yes | | locations |
| status | `Open` / `Closed` (check) | varchar(10) | Yes | `Open` | |
| source_document_id | Creating document | uuid | Yes | | stock_documents |
| audit columns, xmin | | | Yes | | |

TableName :metal_cost_pools

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id, metal_id | Primary key | uuid | Yes | | organizations, metals |
| fine_weight | Fine weight in Average lots (g) | numeric(14,3) | Yes | 0 | |
| value | Value of that weight | numeric(19,4) | Yes | 0 | |
| xmin | | | Yes | | |

### 1.4 Stock ledger (movements)

#### Key Entities
- **Movement:** company, branch, document (type, id, number, line), **movement type**, piece **or** lot, from location, to location,
  gross / net / fine weight, pieces (0 or 1), **cost value**, business date, time, source event (for event-driven movements, C5+).
- **Movement types:** `Receipt`, `TagIssue` (lot weight consumed by tagging), `TagReceipt` (piece created by tagging),
  `TransferOut`, `TransferIn`, `Move` (within a branch), `AdjustmentIn`, `AdjustmentOut`, `MeltIssue`, `MeltReceipt`; reserved for
  later checkpoints: `PurchaseReceipt`, `PurchaseReturn`, `SaleIssue`, `SaleReturn`, `JobWorkIssue`, `JobWorkReceipt`,
  `SettlementIssue`.

#### Business Rules
- Stock at a location = Σ movements **to** it − Σ movements **from** it (weights and pieces). The stock summary of §1.3 equals
  this sum at all times.
- Movements are **append-only**: the database refuses UPDATE and DELETE (guard trigger → 409 `record_immutable`), also for
  direct SQL by the runtime role (exit X10).
- Each posted document publishes **`StockMovementRecordedV1`** (document, its movements) for Reporting (C12) and audit.

#### Table Design

TableName :stock_movements

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id, unit_id | Company, branch | uuid | Yes | | organizations (projection) |
| document_id, document_type, document_number, line_no | Source document | uuid / varchar(20) / varchar(40) / int | Yes | | stock_documents |
| movement_type | Type (check) | varchar(20) | Yes | | |
| piece_id / lot_id | Exactly one of them | uuid | | | stock_pieces / stock_lots |
| from_location_id, to_location_id | At least one of them | uuid | | | locations |
| pieces | 1 for a piece, 0 for a lot | smallint | Yes | | |
| gross_weight, net_weight, fine_weight | Weights moved (g, positive) | numeric(12,3) | Yes | | |
| cost_value | Value moved (positive) | numeric(19,4) | Yes | | |
| business_date | Company business date | date | Yes | | |
| source_event_id | Event that caused it (C5+) | uuid | No | | |
| created_at, created_by | | | Yes | | |

Other tables (physical details in `Phase4_Database_Design.md` §10.7): `stock_document_sequences` (gapless document numbers per
company, type, branch scope and financial year), `stock_code_sequences` (tag and lot numbers per branch),
`stock_accounting_events` (accounting events of a document and the Engine's answer).

### 1.5 Stock documents and opening-stock receipts

#### Key Entities
- **Stock document:** company, branch, **type** (`Receipt`, `Tagging`, `Transfer`, `Adjustment`, `Melt`, `Count`), number
  (assigned at posting) and draft reference, document date, status, reason / note, transfer target (branch, warehouse, location),
  approval fields, accounting status, lines.
- **Line:** piece or lot (existing or created by the line), category, design, description, metal, purity, purity %, weights,
  stone details and value, HUID, costs, direction (`In` / `Out`), locations, counted values (counts).

#### Workflow / Process
1. Draft: `POST /api/v1/inventory/receipts` (lines of new pieces and new lots), `PUT …/receipts/{id}`, `POST …/receipts/{id}/cancel`
   (draft only), `POST …/receipts/{id}/post` (`inventory.receipt.create`). Lists, detail and export of every document type
   under `inventory.stock.view` / `.export`.
2. Posting: the financial year of the document date is read from `PeriodService` (Accounting Configuration); the number comes from
   the type's format (gapless per company + type (+ branch when the format holds `{BRANCH}`) + financial year, D11); pieces and
   lots are created with their tag / lot numbers; movements `Receipt`; pool updated; audit `inventory.receipt.posted`;
   `StockMovementRecordedV1`.
3. In C4 the receipt is the **opening-stock receipt** (stock on hand when the company starts using NEXORA). Its value is already
   in the opening-balance journal of the accounts, so it **publishes no accounting event** (accounting status `NotRequired`, W5).
   Receipts from supplier bills (C5), job work (C7) and sales returns (C10) come from their events.

#### Business Rules
- Number formats (NumberingFormat settings): `numbering.stock-receipt.format` `SR/{FY:yy-yy}/{SEQ:4}`,
  `numbering.stock-tagging.format` `TG/{FY:yy-yy}/{SEQ:4}`, `numbering.stock-transfer.format` `ST/{FY:yy-yy}/{SEQ:4}`,
  `numbering.stock-adjustment.format` `SA/{FY:yy-yy}/{SEQ:4}`, `numbering.melt.format` `ML/{FY:yy-yy}/{SEQ:4}`,
  `numbering.stock-count.format` `SC/{FY:yy-yy}/{SEQ:4}`. `{FY:yy-yy}` = the financial year's start and end years (`26-27`).
- No financial year covers the date → 422 `period.not_found`; Accounting Configuration unavailable → **503
  `dependency_unavailable`**, nothing posted. Drafts are saved without calling it.
- Lines: category active and of kind `Jewellery` (pieces, untagged lots) or `Metal` (metal lots); purity active and of the
  category's metal; weights > 0, stone weight < gross; costs ≥ 0; location active, of the document's branch and not `Karigar` /
  `InTransit` → 400 `stock.line_invalid` (field named). A document has 1–500 lines.
- Posted documents are immutable (guard trigger) except the columns the later steps of their own lifecycle change (transfer
  receipt, approval answer, accounting status).

#### Table Design

TableName :stock_documents

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id, unit_id | Company, branch | uuid | Yes | | organizations (projection) |
| document_type | Type (check) | varchar(20) | Yes | | |
| number | Number (set at posting; unique per company and type) | varchar(40) | No | | |
| draft_ref | `DRAFT-…` | varchar(40) | Yes | | |
| document_date | Business date | date | Yes | | |
| status | `Draft` / `Submitted` / `Posted` / `Dispatched` / `Received` / `Rejected` / `Cancelled` / `Open` / `Closed` (check) | varchar(20) | Yes | `Draft` | |
| reason, note | Reason (adjustments, melts) and note | varchar(300) | No | | |
| target_unit_id, target_location_id | Transfer destination | uuid | No | | organizations, locations |
| source_location_id | Transfer source / location counted | uuid | No | | locations |
| source_lot_id | Lot being tagged | uuid | No | | stock_lots |
| source_count_id | Count that created the adjustment | uuid | No | | stock_documents |
| total_value | Value of the document (adjustments, melts) | numeric(19,4) | Yes | 0 | |
| approval_submission_id, approved_by, approved_at, rejection_reason | Approval | uuid / varchar(100) / timestamptz / varchar(300) | No | | |
| accounting_status | `NotRequired` / `Pending` / `Posted` / `Failed` | varchar(15) | Yes | `NotRequired` | |
| posted_at, posted_by, dispatched_at, received_at, received_by | Lifecycle facts | | No | | |
| audit columns, xmin | | | Yes | | |

TableName :stock_document_lines

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| document_id, line_no | Document, line | uuid / int | Yes | | stock_documents |
| direction | `In` / `Out` (check) | varchar(3) | Yes | | |
| piece_id, lot_id | Existing or created piece / lot | uuid | No | | stock_pieces, stock_lots |
| category_id, design_id, metal_id, purity_id | Classification | uuid | | | masters |
| description, stone_details | Texts | varchar(200) / varchar(300) | No | | |
| purity_percent | Purity % | numeric(7,4) | No | | |
| gross_weight, stone_weight, net_weight, fine_weight | Weights (g) | numeric(12,3) | No | | |
| counted_gross_weight, counted_found | Counted values (counts) | numeric(12,3) / boolean | No | | |
| huid | HUID (new pieces) | varchar(6) | No | | |
| cost_metal, cost_making, cost_stone, cost_hallmark, cost_value | Costs / value of the line | numeric(19,4) | No | | |
| location_id | Location of the line | uuid | No | | locations |

### 1.6 Tagging untagged jewellery lots

#### Workflow / Process
1. `POST /api/v1/inventory/taggings` (source lot, new pieces: design, description, gross / stone weight, stone details
   and value, hallmark charge, HUID, location), `PUT`, `…/cancel`, `…/post` (`inventory.tag.create`).
2. Posting: per piece `TagReceipt` (piece created, tag no.) and one `TagIssue` per piece from the lot (net and fine weight, cost
   share). Audit `inventory.tagging.posted`. No accounting event: the value stays in the inventory of the same category (W3).

#### Business Rules
- Source: an `Open` lot of a `Jewellery` category (`Specific`) of the document's branch → else 400 `stock.lot_invalid`. Metal lots
  become pieces only through job work (C7).
- Pieces take the lot's **category**, metal, purity and purity % (a lot is bought per category – e.g. untagged chains – so no
  value moves between category inventory accounts without a journal); the design must belong to that category. Their net weights are consumed from the lot (fine by the lot's purity %);
  Σ net > open gross → 409 `stock.lot_insufficient`.
- Piece cost: `cost_metal` = lot cost share (open cost × piece fine ÷ open fine; the piece that empties the lot takes the rest);
  `cost_stone` = stone value entered; `cost_hallmark` = hallmark charge entered; `cost_making` = 0.
- The lot's remainder stays open; a remainder that is really lost (dust, solder) is written off by an adjustment.

### 1.7 Reservations and `StockService`

#### Workflow / Process
1. gRPC `StockService` (`Protos/inventory/v1/stock_service.proto`):
   - `Reserve(org, ownerType, ownerId, pieceIds | tagNos, expires)` → reserved pieces with their facts (no cost); all or nothing.
   - `Release(org, ownerType, ownerId, pieceIds?)` → releases the owner's reservations (all when no ids).
   - `GetPieces(org, ids | tagNos)`, `GetLots(org, locationId?, metalId?, categoryId?)` → facts of pieces / open lots.
2. A background job releases expired reservations every minute (`inventory.reservation.minutes`, default 30, for owners that
   reserve with `expires = true` – counter invoice drafts; orders reserve without expiry).

#### Business Rules
- A piece can be reserved by one owner at a time: `InStock` → `Reserved`; another owner → `FailedPrecondition`
  `stock.piece_unavailable`; the same owner again → unchanged (idempotent). Release → `InStock`.
- Reserved pieces cannot be transferred, adjusted or melted (409 `stock.piece_unavailable`); the owner's sale (C9) issues them.
- `Reserve` / `Release` require the service permission `inventory.stock.reserve` (**service tokens only**; first holder Sales in
  C9). `GetPieces` / `GetLots` require `inventory.stock.view` (service or user token; branch scope applies to user tokens).
- Reservations are never deleted; a released row keeps `released_at` and the reason (`Owner`, `Expired`, `Issued`).

#### Table Design

TableName :stock_reservations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| piece_id | Piece (one active reservation per piece) | uuid | Yes | | stock_pieces |
| owner_type, owner_id | Owner document | varchar(50) / uuid | Yes | | |
| reserved_at, expires_at | Times | timestamptz | reserved Yes | | |
| released_at, release_reason | Release | timestamptz / varchar(10) | No | | |
| created_by | Caller | varchar(100) | Yes | | |

### 1.8 Transfers

#### Workflow / Process
1. `POST /api/v1/inventory/transfers` (pieces and lot weights, target location), `PUT`, `…/cancel` (draft), `…/dispatch`
   (`inventory.transfer.create`), `…/receive` (`inventory.transfer.receive`).
2. **Within the branch** (target location in the same branch): dispatch posts `Move` movements at once; status `Posted`.
3. **Between branches:** dispatch posts `TransferOut` to the source warehouse's `InTransit` location (pieces `InTransit`); status
   `Dispatched`. A user of the target branch receives: `TransferIn` from `InTransit` to the target location (pieces `InStock`);
   status `Received`. Lot weights move into a new lot at the target (same purity %, cost share for `Specific` lots; `Average`
   lots keep the company pool).
4. Audit `inventory.transfer.dispatched`, `.received`. No accounting event: stock stays in the same company at the same cost (W3).

#### Business Rules
- Only `InStock` pieces and open lot weight (≤ open) can be sent → 409 `stock.piece_unavailable` / `stock.lot_insufficient`.
- Target location active, not `Karigar` / `InTransit` / the source location → 400 `stock.location_invalid`.
- Branch scope: users of the source branch create and dispatch; users of the target branch see the transfer once dispatched and
  receive it. Received transfers are final; a wrong transfer is sent back by a new transfer.

### 1.9 Adjustments (with approval)

#### Workflow / Process
1. `POST /api/v1/inventory/adjustments` (reason, lines: pieces out (write-off), new pieces in (found), lot weight out / in), `PUT`,
   `…/cancel` (`inventory.adjustment.create`), `…/post` (`inventory.adjustment.post`).
2. `post` values the lines (§1.3), sets `total_value` and status `Submitted`, and publishes `ApprovalRequestedV1` (type
   `inventory.adjustment`, amount = total value, `ApprovalRequiredWithoutRule = false`). Without a matching Workflow rule the
   adjustment is approved automatically; thresholds (value, branch) are **Workflow rules – data, not code**. Rules name approvers
   through `inventory.adjustment.approve`.
3. `ApprovalCompletedV1` → posted: number, movements (`AdjustmentOut` / `AdjustmentIn`), pieces `WrittenOff` / new pieces, pool,
   audit `inventory.adjustment.posted`, `StockMovementRecordedV1`, accounting event **`STOCK_ADJUSTMENT_POSTED`** (§1.12),
   accounting status `Pending`. `ApprovalRejectedV1` → `Rejected` (final; nothing moves; the pieces are free again).
4. While `Submitted` the lines' pieces are held (status unchanged, but transfers / melts / other adjustments refuse them, 409
   `stock.piece_unavailable`).

#### Business Rules
- Reason required (10–300 characters) → 400 `stock.reason_required`.
- Out: `InStock` pieces of the branch, lot weight ≤ open. In: new pieces (as receipt lines, cost entered ≥ 0) or weight into an
  existing open lot (value: `Average` → current average, `Specific` → lot cost per fine gram).
- The posting re-checks every line at approval time (state may have changed); a line that no longer holds → the adjustment
  becomes `Rejected` with `stock.line_changed` and an audit entry (nothing partial).
- Independent approval (`RequireIndependentApprover`) is honoured as in Phase 2A: the submitter cannot approve.

### 1.10 Melting

#### Workflow / Process
1. `POST /api/v1/inventory/melts` (inputs: pieces and lot weights of one metal; output: category (`Metal`), purity, measured
   **purity %**, gross weight, location), `PUT`, `…/cancel` (`inventory.melt.create`), `…/post` (`inventory.melt.post`).
2. Approval as adjustments (type `inventory.melt`, amount = input value, rules through `inventory.melt.approve`).
3. Approved → `MeltIssue` per input (pieces `Melted`), `MeltReceipt` of a new lot (`Average` when the output category is `Metal`),
   audit `inventory.melt.posted`, accounting event **`METAL_LOSS_POSTED`** (§1.12).

#### Business Rules
- Inputs of one metal, `InStock` pieces / open lot weight of the branch; output purity of the same metal; output fine weight ≤
  input fine weight + 0.010 g (assay tolerance, setting `inventory.melt.gain-tolerance-grams`, default 0.010) → 400
  `stock.melt_invalid`.
- **Values:** input value = Σ piece cost + lot issue values (§1.3). Loss fine = input fine − output fine (≥ 0). **Loss value =
  input value × loss fine ÷ input fine** (2 decimals); **output value = input value − loss value**. A measured gain within the
  tolerance is not valued (output value = input value) – cost basis, no unrealised gain.
- The output lot enters the metal pool with the output value.

### 1.11 Stock count

#### Workflow / Process
1. `POST /api/v1/inventory/counts` (location) opens a count (status `Open`); `POST …/counts/{id}/scan` (tag no. – keyboard-wedge
   input) marks a piece found; `PUT …/counts/{id}/lots/{lotId}` records a counted gross weight; `POST …/counts/{id}/close`;
   `…/cancel` (`inventory.count.manage`).
2. `close` compares with the stock **at the moment of closing** (movements during the count are allowed): expected pieces not
   scanned → out lines; scanned pieces of the company that sit at another location → listed as *misplaced* (moved by a transfer,
   not adjusted); unknown tags → listed; counted lot weight ≠ open weight → in / out lines. The variance lines become a **draft
   adjustment** linked to the count (reason "Stock count SC/…"), which follows §1.9. Status `Closed`, number assigned.

#### Business Rules
- One open count per location → 409 `stock.count_open`. Scans of a piece twice are idempotent.
- A count with no variance closes without an adjustment.

### 1.12 Accounting events (Inventory → Accounting Engine)

#### Workflow / Process
1. Two new event definitions in the catalogue of Accounting Configuration (`Events/accounting-events.json`), source module
   `Inventory`, posting policy `AutoPost`, dimensions `branch` and **`itemCategory`**:

| Event | Components (sides needed) | Typical mapping (data, per company) |
|---|---|---|
| `STOCK_ADJUSTMENT_POSTED` v1 | `Increase` (Dr, Cr), `Decrease` (Dr, Cr) – one line per item category | Increase: Dr Inventory – *category*, Cr Stock adjustment; Decrease: Dr Stock adjustment, Cr Inventory – *category* |
| `METAL_LOSS_POSTED` v1 | `InputCost` (Cr), `OutputCost` (Dr), `MeltLoss` (Dr) – input / output lines per item category | Cr Inventory – input categories; Dr Inventory – output category; Dr Melting loss |

2. **Item category on component lines (W2):** an event may carry several lines of the same component, each with an item category
   code. Mapping rules gain an optional **item-category** condition (code, like party category); the most specific matching rule
   wins per line (item category weighs 8, branch 4, party category 2, payment method 1 – stored specificities of existing rules
   do not change). The Engine builds one journal for the event (exit X4).
3. Inventory stores the event id per document and consumes `AccountingPostingCompletedV1` / `FailedV1` (by source event id): the
   document shows `Posted` with the journal number, or `Failed` with the reason and a link to the posting exception; a reprocessed
   exception later sends `Completed` and the status follows.

#### Business Rules
- `Document`: `SourceModule = Inventory`, document type `StockAdjustment` / `Melt`, document id and number, document date =
  posting business date, branch; no party, no bank account.
- Amounts positive, 2 decimals; lines with zero value are left out; an adjustment or melt with zero value publishes nothing
  (accounting status `NotRequired`).
- Opening receipts, tagging and transfers publish no accounting event (W3, W5): they never change the value per company and item
  category.

### 1.13 API, events, permissions, settings, screens

#### Workflow / Process
- REST (gateway `/api/v1/inventory/{everything}`): `pieces`, `lots`, `stock-summary`, `receipts`, `taggings`, `transfers`,
  `adjustments`, `melts`, `counts`, `pieces/labels` (label data), `form/*` options; shared list conventions and exports.
- gRPC `StockService` (§1.7).
- Events published: `StockMovementRecordedV1`, `STOCK_ADJUSTMENT_POSTED`, `METAL_LOSS_POSTED`, `ApprovalRequestedV1`,
  `AuditRecordedV1`. Consumed: `ApprovalCompletedV1` / `ApprovalRejectedV1` (types `inventory.adjustment`, `inventory.melt`),
  `AccountingPostingCompletedV1` / `FailedV1`.
- Screens (menu *Inventory*; help per screen):

| Route | Screen | Highlights |
|---|---|---|
| `/inventory/stock` | Stock | Tabs *Pieces*, *Lots*, *Summary*; filters by branch / location / category / karat / status; tag input (barcode); *Print labels*; cost columns only with `inventory.cost.view` |
| `/inventory/pieces/:tag` | Piece | Facts, HUID edit, history (movements), source document |
| `/inventory/receipts` | Opening stock | Receipt drawer with piece and lot lines, weights computed by the server preview |
| `/inventory/taggings` | Tagging | From an untagged lot: piece grid, remaining lot weight, generated tag numbers after posting |
| `/inventory/transfers` | Transfers | Dispatch / receive, *In transit* filter for the receiving branch |
| `/inventory/adjustments` | Adjustments | Reason, lines, value, approval and accounting status with journal link |
| `/inventory/melting` | Melting | Inputs, output purity / weight, loss shown before posting (server preview) |
| `/inventory/counts` | Stock counts | Scan field, found / missing / misplaced lists, close → adjustment |

- **Tag labels (P4-Q21):** the App renders a Code 128 barcode of the tag no. with category, karat, gross / net weight and HUID as a
  PDF (`createPdf`, label layout in `pdf-settings.json`). Code 128 is encoded in the App (no new library, W14).

#### Business Rules
- Permissions (plan §9.2 + C4): `inventory.stock.view|export`, `inventory.receipt.create`, `inventory.tag.create|print`,
  `inventory.transfer.create|receive`, `inventory.adjustment.create|post|approve`, `inventory.melt.create|post|approve`,
  `inventory.count.manage`, `inventory.cost.view`, `inventory.stock.reserve` (service tokens only).
- Settings: the six document formats and `numbering.tag.format`, `numbering.lot.format` (§1.2, §1.3, §1.5),
  `inventory.reservation.minutes` (Integer, 30, 1–1440), `inventory.melt.gain-tolerance-grams` (Decimal, 0.010, 0–1).
- All figures shown before posting (weights, fine, values, loss) come from server preview endpoints
  (`POST …/{type}/preview`); the browser never computes them.
- Every post, dispatch, receipt, approval answer, HUID change and count close is audited (`Transaction` category, previous / new
  values; cost values only in the audit's protected values).

### 1.14 Changes to the masters (from `InventoryMasters.md`)
- `inventory.purity_in_use` also counts pieces and lots of the purity; `inventory.category_in_use` also counts pieces in stock and
  open lots; `inventory.location_in_use` refuses deactivating a location that holds stock (pieces not `Sold` / `Melted` /
  `WrittenOff`, open lots) or open counts.
- **G3-C3 follow-up R-C3-a:** the basis purity may be deactivated when it is the metal's **last active purity** (then the metal can
  be deactivated); otherwise 409 `inventory.basis_required` as before.

### 1.15 Acceptance criteria (`Stock.Tests.ps1`)

| Id | Criterion |
|---|---|
| ST-00 | Schema: stock tables, checks, indexes, guard triggers; `inventory.stock.*` and the other C4 keys and settings registered; template applied; users, warehouses and locations in two branches; mapping rules for the two events |
| ST-01 | Opening receipt: pieces and lots with computed net / fine weights, tag and lot numbers from the formats, number `SR/26-27/0001` then `0002` (gapless, also after a failed posting), movements, pool average, no accounting event, audit; no financial year → 422; validation codes |
| ST-02 | Tagging: pieces from an untagged lot with cost shares (the last piece takes the rest), lot open weights and closing; over-consumption 409; metal lot refused |
| ST-03 | HUID: format and case, unique per company (409), set later and audited, locked once melted |
| ST-04 | Ledger: UPDATE / DELETE on `stock_movements` and posted documents refused by the database (direct SQL as the runtime role); stock summary = Σ movements per location; `StockMovementRecordedV1` published |
| ST-05 | Reservations: `Reserve` / `Release` through the Development harness (service path) and gRPC with a user token (PermissionDenied); a second owner refused; idempotent re-reserve; expiry job releases; reserved pieces refused by transfer / adjustment / melt; `GetPieces` / `GetLots` |
| ST-06 | Transfers: within a branch (one step) and between branches (dispatch → `InTransit` → receive), lot split with cost share, branch-scoped users see their side only, target validation |
| ST-07 | Adjustments: no Workflow rule → approved and posted automatically; a value rule → pending, approval posts, rejection posts nothing; independent approver; values (piece cost, pool average, specific lot); line changed before approval → `Rejected` `stock.line_changed` |
| ST-08 | Accounting: `STOCK_ADJUSTMENT_POSTED` with two categories → one journal with category-specific inventory accounts; document shows `Posted` + journal no.; missing mapping → `Failed` + posting exception, reprocess → `Posted` |
| ST-09 | Melting: pieces + lot → new lot with measured purity; loss value and output value; `METAL_LOSS_POSTED` journal (input categories Cr, output Dr, loss Dr); gain beyond tolerance 400; pieces `Melted` |
| ST-10 | Stock count: scan (idempotent), missing / misplaced / unknown, lot weight variance → draft adjustment; one open count per location |
| ST-11 | Valuation and visibility: pool average after two receipts at different costs; issue at average; cost fields `null` / hidden in list, detail, export and gRPC without `inventory.cost.view`; master usage checks (location / category / purity in use); R-C3-a basis rule |
| ST-12 | Permissions on every endpoint and RPC (403 / PermissionDenied audited), branch scope (404 for another branch's piece), audit of every posting |
| ST-13 | Labels: `pieces/labels` returns tag, category, karat, weights and HUID for the requested pieces; `inventory.tag.print` required |
| ST-14 (outage) | Accounting Engine stopped: an adjustment posts in Inventory with accounting status `Pending`; after the restart the journal exists and the status is `Posted` |
| ST-15 (outage) | Accounting Configuration stopped: posting a document answers 503 and nothing is numbered or moved; drafts still save; after the restart the posting succeeds with the next number |
| ST-16 (outage) | Inventory stopped after posting an adjustment: the Engine's `AccountingPostingCompletedV1` waits in the queue; after the restart the document shows `Posted`; Inventory endpoints answer 503 through the gateway while it is down |

Mapping and posting of category lines are also covered in the closed suites: **EM-08** (`EventMapping.Tests.ps1`: item-category
condition, specificity, simulate) and **AP-10** (`AutoPosting.Tests.ps1`: an event with category lines posts one balanced journal;
an existing event without categories posts as before).

## As-built (C4, 2026-12-18)

Implemented as planned in `docs/implementation/Phase4_C4_Task_Plan.md` (W1–W20, E-C4-1..11 approved at G1-C4). Points where the build
differs from or adds to the plan:

| # | As built | Reason |
|---|---|---|
| AB-1 | REST routes live under `/api/v1/inventory/stock/…` (`stock/pieces`, `stock/lots`, `stock/summary`, `stock/receipts`, `stock/taggings`, `stock/transfers`, `stock/adjustments`, `stock/melts`, `stock/counts`, `stock/pieces/labels` (POST), `stock/form/*`) | One controller prefix next to the masters; the gateway route `/api/v1/inventory/{everything}` is unchanged |
| AB-2 | Extra endpoint `GET stock/form/units` (`inventory.stock.view`): the company and the branches the user may work in | Branch filter and document branch picker for users without `inventory.master.view` |
| AB-3 | The piece screen is a drawer on Inventory → Stock (tag input or row click), not a `/inventory/pieces/:tag` route | Menu routes only; one place for pieces, lots and the summary |
| AB-4 | Drafts check that every piece, lot, category, design, karat and location they name exists in the company (pieces and lots also in the user's branches) → 400 `stock.line_invalid` with the line field; an unknown transfer target → 400 `stock.location_invalid`; an unknown source lot → 400 `stock.lot_invalid` | A draft never fails on a foreign key (500); whether the items may move is still checked by preview and posting |
| AB-5 | Domain rule errors name their field: `stock.reason_required` → `reason`, `stock.huid_invalid` → `huid`, the others → `lines` | The App shows the message next to the field |
| AB-6 | Approval-time posting failures answer `stock.line_changed: <message>` (a missing financial year keeps `period.not_found`); a document number collision maps to `stock.status_invalid`; a tag / lot number unique violation maps to `stock.tag_format_invalid` | One reason code per cause for the document and the audit |
| AB-7 | `STOCK_ADJUSTMENT_POSTED` / `METAL_LOSS_POSTED` journals keep one line per component line (item category); two categories on the same account give two lines in the one journal | §1.12 "one line per item category"; the Engine does not merge lines |
| AB-8 | Stock approval answers (`ApprovalCompletedV1` / `ApprovalRejectedV1`, types `inventory.adjustment`, `inventory.melt`) are dispatched by the existing board-rate approval consumers by transaction type | One consumer per message type in the service |
| AB-9 | The lot guard trigger also lets `gross_weight`, `fine_weight` and `cost_received` grow (weight into an existing lot); `DELETE` on `stock_document_lines` is granted for Draft documents only (lines are replaced when a draft changes); line values fixed at posting are flushed before the status change | Adjustment "in to a lot" and draft edits; the guard checks the old status |
| AB-10 | Lot weight moved by a transfer goes into a split lot (within the branch) or a new lot at the target (between branches) with the cost share of `Specific` lots | §1.8 step 3 |
| AB-11 | The stock summary is computed from the current piece and lot rows; ST-04 checks that it equals the sum of the ledger movements | Same figures, no extra table |
| AB-12 | Unknown tags of a count are answered at scan time (`Unknown`) and not stored; the close result lists missing and misplaced pieces and the number of lot variances | Unknown tags have no piece to store on a line |
| AB-13 | Cost values are not written to the audit at all (not even as protected values) | "Cost is sensitive, never logged" |
| AB-14 | The `PeriodService` call of the posting always uses the Inventory service token; the target branch of a transfer is derived from the target location when the draft is saved | Approval answers have no user; the receiving branch must see the transfer once dispatched |
| AB-15 | Development harness `POST /api/v1/inventory/test/reservations` (Harness:Enabled + Development, `inventory.stock.view`) reserves / releases through the service path; the expiry job interval is the host setting `Inventory:Stock:ReservationExpiryIntervalSeconds` (minimum 5; the reservation time itself is the setting `inventory.reservation.minutes`) | ST-05 before Sales (C9) exists |
| AB-16 | Engine posting exceptions carry `UnresolvedSide.item_category = 3` for a component line whose item category has no rule | Posting exception detail |
| AB-17 | Screens: Inventory → Stock, Opening stock, Tagging, Transfers, Adjustments, Melting, Stock counts (menu icons `InboxOutlined`, `ImportOutlined`, `TagsOutlined`, `SwapOutlined`, `DiffOutlined`, `FireOutlined`, `ScanOutlined`), one document drawer for every type with the server preview; tag labels as a PDF (export key `inventory.tag-labels`, Code 128 in `App/src/shared/barcode/code128.ts`) | §1.13 screens, W14 (no new npm package) |
| AB-18 | Runtime tests ST-00..ST-16 (`tests/runtime/Stock.Tests.ps1`), GrpcProbe command `stock`; ST-00 opens every period of the test year (stock documents default to today) | No unit tests (CLAUDE.md §8) |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, mappings, number formats, approval thresholds, tolerances or reservation times in business logic; they are mappings, Workflow rules and settings
- Inventory never writes GL: it publishes accounting events and the Accounting Engine posts them
- Cost and margin are sensitive: shown only with `inventory.cost.view`, never logged
