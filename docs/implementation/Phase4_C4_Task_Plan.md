# Phase 4 – Checkpoint C4 Execution Task Plan: Stock Management

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 18, **C4** |
| Status | **G1-C4 approved 2026-12-18** (snapshot `YOA-pre-P4-C4-20261218-205814.zip`). Gates: **G1-C4** (this plan with decisions W1–W20 and cross-service changes E-C4-1..11 in §7, **and** the sprint file `StockManagement.md` and `Phase4_Database_Design.md` §10–§11 written with it) → implementation → **G3-C4** (results review) |
| Specification | `docs/sprints/StockManagement.md` (written 2026-12-18, awaiting review), `Phase4_Database_Design.md` §10–§11, `Phase4_Overview.md` §4, `AccountingEventMapping.md` |
| Depends on | C3 (G3-C3 approved 2026-12-18): Inventory service, metals, purities, categories, designs, warehouses / locations, `Harness:Enabled` pattern; Workflow approvals (2A); accounting events, mappings, posting exceptions (2B); `PeriodService` (2A); Configuration settings; Audit |
| Scope | Stock pieces and lots, append-only stock ledger, opening-stock receipts, tagging, HUID, valuation (specific cost / metal pool), reservations and `StockService` gRPC, transfers, adjustments and melting with Workflow approval and accounting events, stock counts, stock screens and tag labels; item category on accounting-event component lines (Accounting Configuration + Engine); shared document-number formatter with `{FY:yy-yy}`; the G3-C3 follow-ups R-C3-a / R-C3-b / R-C3-e. **Not in C4:** receipts from supplier bills (C5), job work and karigar locations in use (C7), sales issue / return and the HUID-before-sale rule (C9 / C10), Reporting projections (C12), mapping seed set and stock ↔ GL reconciliation (C11), Docker / IIS (D7) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-18, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | Inventory (C3) has masters, board rates, rate locks, `RateService`, `CategoryLookup`, Workflow consumers filtered by `InventoryApprovalTypes.IsInventoryType`, and the use-case pattern `FlushAsync` + one outbox save (F-C3-1) | Stock is added to the same service; approvals extend the type filter; multi-step postings use `FlushAsync` and one final save |
| F2 | Accounting-event catalogue `AccountingConfig.Api/Events/accounting-events.json` has 4 events; mapping rules have the conditions branch / party category / payment method only (`AccountingEventMapping`, specificity 4 / 2 / 1); `MappingResolver.Resolve` takes one amount per component (`EventAmount{code, amount}`) | An inventory account **per item category** needs a new condition; one adjustment or melt touches several categories → category per component line (W2, E-C4-2 / E-C4-3) |
| F3 | Engine `AccountingEventPayload.Components` is a dictionary keyed by component code; the pipeline is generic (party / bank only when a line needs them; one Auto journal per event; `AccountingPostingCompletedV1(SourceEventId, SourceDocumentId, JournalId, JournalNumber)` / `FailedV1`) | Payload gains category lines; existing events and stored exception payloads keep working (AP-10) |
| F4 | Approval contract `ApprovalRequestedV1(… ApprovalRequiredWithoutRule …)`: `false` = approve automatically when no rule applies | Adjustments and melts always go through Workflow; thresholds are rules (W11) |
| F5 | Document numbers: only the Engine renders `{FY}` / `{BRANCH}` (`AccountingNumber.Format`, year **code**); the Configuration validator `NumberingFormat` knows `{TYPE} {FY} {YYYY} {MM} {BRANCH} {SEQ:n}`; `{FY:yy-yy}` exists nowhere; BuildingBlocks `CodeFormat` renders `{BRANCH}` empty | Shared formatter + new token + validator (W6, E-C4-4 / E-C4-5); tag numbers need the branch code (W7) |
| F6 | `PeriodService` (Accounting Configuration) answers period and year id / code, not the year's dates; it requires `accounts.year.view`; `nexora-inventory` holds `accounts.tax.resolve`, `admin.organization.view`, `config.setting.view`, `parties.party.lookup` | Reply gains the year's start / end dates (additive); client gains `accounts.year.view` (E-C4-2, E-C4-6) |
| F7 | App PDF: `pdfmake` 0.3 (`shared/pdf/pdfDocument.ts`); no barcode library | Code 128 encoded in the App (W14) |
| F8 | Workflow `TransactionTypes` holds `inventory.board-rate` | Add `inventory.adjustment`, `inventory.melt` (configuration) |
| F9 | Closed suites with ids: `EventMapping` EM-00..07, `AutoPosting` AP-00..09, `InventoryMasters` IM-00..08 | New cases EM-08, AP-10; IM-02 / IM-03 / IM-04 follow W18 |
| F10 | Runner starts Inventory with `Inventory__TaxCatalogCacheSeconds = 0` (D-C3-4); `Invoke-Api` decodes curl output with the console code page (R-C3-e) | Both changed in S0 (W18) |

## 1. Deliverables

1. **Stock in Inventory** (`StockManagement.md`): migration `Stock` (database design §10), domain (pieces, lots, documents,
   movements, reservations, pool), use cases for receipts, tagging, HUID, transfers, adjustments, melts, counts, previews, lists,
   exports, stock summary, labels; catalogues (16 permission keys, 10 settings); `StockMovementRecordedV1`; master usage checks.
2. **gRPC `StockService`** (`Protos/inventory/v1/stock_service.proto`): `Reserve`, `Release`, `GetPieces`, `GetLots`; expiry job;
   Development harness endpoint for the service-only path (as C3 V10).
3. **Approvals and accounting**: `inventory.adjustment` / `inventory.melt` through Workflow; `STOCK_ADJUSTMENT_POSTED` and
   `METAL_LOSS_POSTED` with category lines; consumption of the Engine's answers.
4. **Accounting Configuration / Engine**: item-category condition on mapping rules, category lines in `MappingResolver` and the
   posting pipeline, two catalogue events, `PeriodService` year dates, `HsnCodeChangedV1`.
5. **Shared numbering**: BuildingBlocks document-number formatter with `{FY:yy-yy}` and `{BRANCH}`; Engine delegates to it;
   Configuration validator accepts the token; `CodeFormat` takes a branch code.
6. **G3-C3 follow-ups** (W18): R-C3-a basis rule, R-C3-b cache eviction, R-C3-e UTF-8 in the test kit.
7. **App**: eight Inventory pages (Stock, Opening stock, Tagging, Transfers, Adjustments, Melting, Stock counts – one menu item
   each – and the Piece page opened from a tag), tag-label PDF with Code 128, item-category field on mapping rules; help; both `routes.json`.
8. **Tests**: `Stock.Tests.ps1` ST-00..ST-16, EM-08, AP-10, closed-suite updates; GrpcProbe command `stock`.
9. **Docs**: as-built notes, database design deviations (if any), overview change log, `Local_Development_Setup.md`, plan §19.

## 2. Design

### 2.1 Service layers (Inventory)

| Layer | Content |
|---|---|
| Domain | `StockPiece` (status machine), `StockLot` (open weights, specific cost), `StockDocument` + lines (lifecycle per type), `StockMovement` (factory per type), `StockReservation`, `MetalCostPool`; pure `StockWeights` (net / fine rounding), `StockValuation` (pool issue, specific share, melt loss), error codes |
| Application | Commands per document type (create / update / cancel / post / preview / dispatch / receive / scan / close), `StockPosting` (one transaction: re-check lines → number → rows → movements → pool → outbox: audit, `StockMovementRecordedV1`, accounting event), approval answer handlers, accounting answer handlers, reservation commands and expiry job, queries (pieces, lots, documents, history, summary, labels, exports), validators; ports `IFinancialYears` (→ `PeriodService`), `IStockRepository`, `IStockSequences` |
| Infrastructure | EF mappings (§10), repositories, sequence allocators and pool lock by raw SQL `FOR UPDATE` (C1 F4), guard-trigger migration, `PeriodService` client with the service token (and the user token in requests), expiry job (hosted, interval from configuration), Wolverine routing |
| Api | `StockController` (pieces, lots, summary, labels), `StockDocumentsController` (receipts, taggings, transfers, adjustments, melts, counts), `StockGrpcService`, harness endpoint `POST /api/v1/inventory/test/reservations` (Development + `Harness:Enabled`) |

### 2.2 Posting (one transaction + outbox)

```
Post(document)                                         (request: user token; approval answer: service identity, SystemActor)
 1. load document FOR UPDATE; status must allow posting                  → 409 stock.status_invalid
 2. year = PeriodService.GetPeriodForDate(org, date)  (before the transaction; 503 / 422 → nothing changes)
 3. re-check every line against current rows (piece status, lot open weight, location active, branch) → 409 / Rejected (W12)
 4. number = DocumentNumber.Format(format, yearStart, yearEnd, yearCode, date, branchCode, next(type, scope, year))   FOR UPDATE
 5. create pieces / lots (tag / lot numbers from stock_code_sequences FOR UPDATE), value lines (pool FOR UPDATE / specific share)
 6. movements; piece status / location; lot open weights / status; pool fine and value
 7. FlushAsync; outbox: AuditRecordedV1, StockMovementRecordedV1, accounting event (adjustment / melt with value > 0,
    stock_accounting_events row Pending)
 8. SaveChangesAsync once (commits)
```

Values are computed once at posting; the preview endpoints run steps 3 and 5 read-only and return weights, values and loss
without numbers.

### 2.3 Approvals (W11)

`post` of an adjustment or melt: re-check, value, status `Submitted`, `ApprovalRequestedV1(type, TransactionId = document id,
Amount = total value, ApprovalRequiredWithoutRule = false, Summary "SA draft – 3 lines – ₹12,450.00")`. `ApprovalCompletedV1` →
§2.2 with `approved_by` (the last approver, or `system:workflow` when auto-approved – the C3 F-C3-2 rule for audit user and
organisation); `ApprovalRejectedV1` → `Rejected` with the reason, audit. Consumers filter `inventory.adjustment` /
`inventory.melt`; the board-rate consumer keeps its own type.

### 2.4 Accounting events with category lines (W2)

```
StockAdjustmentPostedV1(Document, Lines: [ { Component: "Decrease", Amount: 9500.00, ItemCategory: "NECKLACE" },
                                           { Component: "Increase", Amount: 1200.00, ItemCategory: "BULLION" } ])
 → Engine: payload.Lines (component, amount, itemCategory); Components = sums per component (for existing checks)
 → MappingResolver.Resolve: EventAmount { code, amount, item_category }  (one entry per line)
 → resolver: per line and side, rules of the component whose conditions match (item category 8, branch 4, party category 2,
   payment method 1) – most specific wins; missing side → mapping.missing (posting exception, reprocessable)
 → one Auto journal, one GL line per resolved line; description "Decrease NECKLACE SA/26-27/0001"
```

Events without lines (the four existing ones) build lines from their components with no category – the resolver behaves exactly
as today (AP-10 checks a 2B event after the change). Stored exception payloads without `Lines` are read the same way.

### 2.5 Numbering (W6, W7)

`Nexora.BuildingBlocks.Application.Numbering.DocumentNumber.Format(format, DocumentNumberContext)` with tokens `{TYPE}`, `{FY}`
(year code), **`{FY:yy-yy}`** (start / end years of the financial year, e.g. `26-27`), `{YYYY}`, `{MM}`, `{BRANCH}`, `{SEQ:n}`.
The Engine's `AccountingNumber.Format` calls it (same output for every existing format). `CodeFormat.Render` gains an optional
branch code (`{BRANCH}` keeps rendering empty when none is given – party and design codes unchanged). Configuration's
`NumberingFormat` accepts `{FY:yy-yy}`; its example renders `26-27`.

### 2.6 Permissions and gRPC

| Endpoint / RPC | Permission |
|---|---|
| Pieces, lots, documents (read), history, summary, `form/*`, previews | `inventory.stock.view` |
| Exports | `inventory.stock.export` |
| Receipts (create / edit / cancel / post) | `inventory.receipt.create` |
| Tagging, HUID | `inventory.tag.create` |
| Labels | `inventory.tag.print` |
| Transfers create / edit / cancel / dispatch; receive | `inventory.transfer.create`; `inventory.transfer.receive` |
| Adjustments create / edit / cancel; post | `inventory.adjustment.create`; `inventory.adjustment.post` |
| Melts create / edit / cancel; post | `inventory.melt.create`; `inventory.melt.post` |
| Counts | `inventory.count.manage` |
| Cost fields in any answer | `inventory.cost.view` (without it: `null`) |
| `StockService.GetPieces / GetLots` | `inventory.stock.view` (service or user token) |
| `StockService.Reserve / Release` | `inventory.stock.reserve` (**service token only**; no holder until C9, W9) |
| Workflow rules for the two types | `inventory.adjustment.approve`, `inventory.melt.approve` |

Pieces, lots and documents are `IUnitScoped`; a dispatched transfer is also visible to its target branch. Service callers run with
`IgnoreDataScope`; for user tokens the organisation in the request must be the token's.

### 2.7 Frontend

`domains/inventory`: `StockPage` (tabs Pieces / Lots / Summary, tag input, label print), `PiecePage`, `ReceiptsPage`,
`TaggingsPage`, `TransfersPage`, `AdjustmentsPage`, `MeltsPage`, `CountsPage`; drawers with line grids whose weights, values and
loss come from the preview endpoints; status tags (approval, accounting with journal link to `/accounts/journals/{id}`);
`shared/barcode/code128.ts` (Code 128 B / C encoder → SVG for pdfmake) and a `tagLabel` layout in `pdf-settings.json`.
`domains/accounts` mapping drawer, columns and simulate panel gain the *Item category* condition (free code, like party category,
with a picker from `CategoryLookup` when the user holds `inventory.master.view`). Shared `DataTable`, names instead of ids, 403 /
404 / 409 / 422 / 503 handling, help per screen, permission-driven actions; cost columns only with `inventory.cost.view`.

## 3. Code affected

### 3.1 Within C4

`Api/src/Services/Inventory/*`, `Api/src/Contracts/*` (new files and the additive changes of E-C4-1), `App/src/domains/inventory/*`,
`App/src/shared/barcode/*` (new), help content, `tests/runtime/Stock.Tests.ps1`, GrpcProbe command `stock`.

### 3.2 Changes outside C4 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C4-1** | Contracts | `Inventory/InventoryEvents.cs`: `StockMovementRecordedV1`; `Accounting/AccountingSourceEvents.cs`: `AccountingComponentLine(Component, Amount, ItemCategory?)`, `StockAdjustmentPostedV1`, `MetalLossPostedV1`; `Accounting/TaxEvents.cs`: `HsnCodeChangedV1(HsnCodeId, Code, Change, Active)`; protos: new `inventory/v1/stock_service.proto`; `mapping_resolver.proto` `EventAmount.item_category = 3`, `ResolvedLine.item_category = 12`; `period_service.proto` `PeriodReply.year_start_date = 10`, `year_end_date = 11` (all additive, field numbers new) |
| **E-C4-2** | Accounting Configuration | Catalogue entries `STOCK_ADJUSTMENT_POSTED` v1, `METAL_LOSS_POSTED` v1 (dimension `itemCategory`); `AccountingEventMapping.ItemCategory` (domain, validation ≤ 30, specificity + 8, `SameSlot` / `Matches`), migration `MappingItemCategory`, REST DTOs / export / simulate; resolver per line; `PeriodService` year dates; `HsnCodeChangedV1` published by HSN create / update / status (R-C3-b) |
| **E-C4-3** | Accounting Engine | `AccountingEventPayload.Lines`; handlers for the two events; resolver client sends lines with categories; journal lines per resolved line; exception payload read with or without `Lines`; reprocess unchanged otherwise |
| **E-C4-4** | BuildingBlocks + Engine | `Numbering/DocumentNumber.cs` (new shared formatter); Engine `AccountingNumber.Format` delegates (behaviour unchanged); `CodeFormat.Render(format, sequence, at, branchCode = null)` |
| **E-C4-5** | Configuration | `NumberingFormat` accepts `{FY:yy-yy}`; example text |
| **E-C4-6** | Identity (configuration) | `nexora-inventory` gains `accounts.year.view` |
| **E-C4-7** | Workflow (configuration) | `Workflow:TransactionTypes`: `"inventory.adjustment": "Stock adjustment"`, `"inventory.melt": "Melting"` |
| **E-C4-8** | User Administration | Menu items under `inventory`: `inventory.stock` (Stock), `inventory.receipts` (Opening stock), `inventory.taggings` (Tagging), `inventory.transfers`, `inventory.adjustments`, `inventory.melting`, `inventory.counts` (seven rows; icons from `@ant-design/icons`); no role carry-over, no seed roles (W19) |
| **E-C4-9** | App (outside `domains/inventory`) | Both `routes.json`, route config, menu icons; `domains/accounts` mapping drawer / columns / simulate (item category); `pdf-settings.json` (`tagLabel`); `shared/barcode` |
| **E-C4-10** | Runtime harness and wiring | Runner: drop `Inventory__TaxCatalogCacheSeconds = 0` (D-C3-4 reverted, W18), add the `Stock` suite and its outage cases; `RuntimeTestKit.ps1` `Invoke-Api` reads curl output as UTF-8 (R-C3-e); GrpcProbe `stock`; `Local_Development_Setup.md` |
| **E-C4-11** | Closed suites | `EventMapping.Tests.ps1` EM-08; `AutoPosting.Tests.ps1` AP-10; `InventoryMasters.Tests.ps1` IM-02 (R-C3-a), IM-03 / IM-04 (category save right after an HSN change now relies on the eviction event, not the zero cache); any menu / catalogue count that the new items change |

**No user action is expected** (no new database, role or secret). If Identity runs outside the runner, restart it after S1 so the
`nexora-inventory` client gets `accounts.year.view`.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C4-*`; baseline build 0 / 0; G3-C3 follow-ups (W18): R-C3-a, R-C3-b (`HsnCodeChangedV1` + eviction, harness override removed), R-C3-e; `InventoryMasters`, `TaxConfiguration`, `PartyMaster` suites green | – |
| S1 | Shared numbering (E-C4-4, E-C4-5), `PeriodService` year dates, Identity permission (E-C4-6); `Posting`, `Journals`, `Vouchers`, `Configuration` suites green | – |
| S2 | Category lines in Accounting Configuration and the Engine (E-C4-1 accounting part, E-C4-2, E-C4-3); EM-08, AP-10; `EventMapping`, `AutoPosting`, `Allocations` suites green | – |
| S3 | Inventory stock core: migration `Stock`, catalogues, receipts, tagging, HUID, movements, valuation, numbering, queries, summary, exports, labels, master usage checks | – |
| S4 | Reservations, `StockService`, expiry job, harness endpoint; transfers | – |
| S5 | Adjustments, melts, counts; approvals (E-C4-7); accounting events and answers | – |
| S6 | Menu (E-C4-8); App pages, labels, mapping field, help, routes (E-C4-9) | – |
| S7 | `Stock.Tests.ps1`, GrpcProbe `stock`, closed-suite updates (E-C4-10, E-C4-11) | – |
| S8 | Builds (Release + Debug, non-incremental), frontend typecheck / lint / build / rule check, complete suite with outage tests, docs; stop | **G3-C4** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `Stock.Tests.ps1` | ST-00..ST-16 as in `StockManagement.md` §1.15 (ST-14 Engine stopped, ST-15 Accounting Configuration stopped, ST-16 Inventory stopped) |
| `EventMapping.Tests.ps1` | **EM-08:** a rule with item category `NECKLACE` beats the rule without; a line of another category takes the general rule; same slot with the same category 409; simulate with category lines shows the accounts |
| `AutoPosting.Tests.ps1` | **AP-10:** an event with category lines (through the Inventory adjustment) posts one balanced journal with one GL line per resolved line; a 2B `SUPPLIER_ADVANCE_PAID` posts exactly as before; a stored exception from before the change reprocesses |
| `InventoryMasters.Tests.ps1` | IM-02 gains the R-C3-a case; IM-03 / IM-04 run without the zero cache |
| complete suite | every suite with `-IncludeOutageTests`, started from PowerShell or Bash (R-C3-e) |

`Reserve` / `Release` positive cases (ST-05) need a service token holding `inventory.stock.reserve`. No client holds it in C4
(W9), so GrpcProbe calls `Reserve` with a **user token** (PermissionDenied expected) and the positive cases run through the
Development-only harness endpoint, which calls the same application command. Sales (C9) adds the real caller and repeats them
through gRPC. The Code 128 encoder follows the published symbol table and check-character rule; there is no automated check of the
App code (no frontend unit tests, CLAUDE.md §8) – a test print scanned with a real keyboard-wedge scanner is an optional check
for the user at G3-C4.

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`;
`Stock`, `EventMapping`, `AutoPosting`, `InventoryMasters`, `Posting`, `Configuration` suites; complete suite with outage tests (all
green or each failure explained). No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| W1 | Size of the checkpoint | **One checkpoint C4** as planned (steps S0–S8, suites green after each step) | Split into C4a (stock core, reservations, transfers, screens) and C4b (adjustments, melting, counts, accounting changes) with a G3 in between |
| W2 | Inventory account per item category | **Item category on component lines of an event** (mapping condition `item_category`, weight 8; resolver per line; one journal per event). Needed again by COGS (C9) and supplier bills (C5) | Event-level category: one category per adjustment, melts only within one category (no reclass to the output category) |
| W3 | Which stock documents post to GL in C4 | **Adjustments (`STOCK_ADJUSTMENT_POSTED`) and melts (`METAL_LOSS_POSTED`, with input / output category lines)**; tagging keeps the lot's category; transfers post nothing (same company, same cost). Branch-level inventory accounts are not supported for transfers until C7 (`STOCK_TRANSFERRED_BETWEEN_ROLES`) | Post transfers between branches already in C4 |
| W4 | Valuation details (P4-Q5) | **Metal lots: weighted average per fine gram per company + metal (pool table); untagged jewellery lots: specific lot cost, shared to pieces by fine weight at tagging; stones only as details / value on pieces** | Average pools per category; separate stone stock |
| W5 | Opening-stock receipt and GL | **No accounting event** – its value is in the opening-balance journal (`NotRequired`); the C11 reconciliation compares stock with GL | Publish an `OPENING_STOCK` event (Dr Inventory, Cr Opening balance) – risks double counting with the 2A opening balances |
| W6 | Document numbers | **Gapless per company + type (+ branch) + financial year in Inventory (`stock_document_sequences`), shared formatter in BuildingBlocks with `{FY:yy-yy}` (Engine delegates, unchanged output), validator accepts the token, `PeriodService` returns the year dates** – C5–C9 reuse it | Calendar-year formats in C4 (`SA-{YYYY}-{SEQ:5}`), `{FY:yy-yy}` with C5 |
| W7 | Tag and lot numbers | **Per-branch sequences taken inside the posting transaction** (`{BRANCH}{SEQ:6}`, `L{BRANCH}{SEQ:6}`); result limited to `A–Z 0–9 -` for Code 128 and scanners | One company-wide sequence |
| W8 | HUID | **6 letters / digits, upper case, unique per company over all pieces; set at receipt / tagging / later; frozen once Sold or Melted; audited** (the sale rule follows in C9) | HUID only at receipt |
| W9 | `inventory.stock.reserve` holders in C4 | **None**; positive cases through the Development harness (as C3 V10) | Grant it to a test client (refused – no test-only grants) |
| W10 | Branch transfer path | **Two steps through the source warehouse's `InTransit` location** (dispatch → receive by the target branch; pieces `InTransit`) | One step with no receipt confirmation |
| W11 | Adjustment / melt approval | **Always through Workflow with `ApprovalRequiredWithoutRule = false`**: no rule → approved automatically; thresholds (value, branch) are Workflow rules | A setting `inventory.adjustment.approval-required` as for board rates (fail-closed, D-C3-2) |
| W12 | A line changed between submission and approval | **The document becomes `Rejected` (`stock.line_changed`), nothing partial** | Post the lines that still hold |
| W13 | Stock count | **No freeze**; compare at close; variance → draft adjustment that follows the approval path | Freeze the location while the count is open |
| W14 | Code 128 barcodes | **Encoder in the App (`shared/barcode`), rendered as SVG into pdfmake; no new npm package** (`package.json` stays untouched) | Add `jsbarcode` to `App/package.json` |
| W15 | Cost visibility | **Cost fields `null` and hidden without `inventory.cost.view`** in REST, exports and gRPC answers to user tokens; previews show values only with the key | Show values to every stock viewer |
| W16 | Melt gain | **Not valued** (output value = input value) within the tolerance `inventory.melt.gain-tolerance-grams` (0.010 g); beyond it 400 | Value gains at the pool average |
| W17 | Piece statuses | **`InStock`, `Reserved`, `InTransit`, `OnApproval`, `WithKarigar`, `Sold`, `Melted`, `WrittenOff`**; a returned piece goes back to `InStock` (deviation SM-D1: no `Returned`) | Plan list (with `Returned`, without `InTransit` / `WrittenOff`) |
| W18 | G3-C3 follow-ups (approved) | **S0:** R-C3-a (basis purity may be deactivated when it is the last active purity); R-C3-b (`HsnCodeChangedV1` published, Inventory drops the company's catalogue entry on it and on `TaxCodeChangedV1`; harness override D-C3-4 removed; the 30 s lifetime stays as the backstop when several instances run); R-C3-e (`Invoke-Api` reads curl output as UTF-8) | Lower the cache default to 5 s instead of the event |
| W19 | Menu and roles | **Seven items under *Inventory*; no carry-over, no seed roles** (as C3 V15) | Create *Inventory Controller* now |
| W20 | Engine answers in Inventory | **`stock_accounting_events` keyed by the event id; Inventory consumes `AccountingPostingCompletedV1` / `FailedV1` and ignores ids it does not own** (the document's status follows a later reprocess) | Poll the Engine |

## 8. Risks

| Risk | Mitigation |
|---|---|
| The mapping / Engine change alters existing postings | Lines without category behave exactly as today; AP-10 posts a 2B event and reprocesses an old exception; `AutoPosting`, `Allocations`, `EventMapping`, `Posting` and the complete suite after S2 |
| Moving the number formatter changes Engine numbers | Same output for every existing token; `Posting` / `Journals` / `Vouchers` / `YearEnd` suites after S1 |
| Valuation rounding drifts (pool, specific shares) | Last issue takes the remainder; pool value never negative (check); ST-11 compares summary value with Σ costs; C11 reconciles with GL |
| Concurrent postings double-use a piece or lot | Row locks (`FOR UPDATE`) on pieces, lots, pool and sequences in id order; partial unique index on active reservations; ST-05 / ST-07 race cases |
| Large counts or summaries are slow | Indexes per location / status; summary from current rows (not the ledger); ledger equality checked in ST-04 only |
| A barcode that scanners cannot read | Encoder from the published Code 128 table; tag numbers limited to `A–Z 0–9 -`; optional real-scanner check by the user at G3-C4 |
| Approval answers arrive after the stock changed | Re-check at approval (W12), audited rejection |
| Accounting Configuration down blocks posting | Drafts still save; 503 with nothing changed (ST-15); numbers stay gapless |

## 9. Close-out

Stop for **G3-C4** with results, deviations and remaining risks. C5 is not started without the user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
