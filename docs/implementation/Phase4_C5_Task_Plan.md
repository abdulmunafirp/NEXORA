# Phase 4 – Checkpoint C5 Execution Task Plan: Purchasing Service and Supplier Bills

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 19, **C5** |
| Status | **G1-C5 approved 2026-12-19** (snapshot `YOA-pre-P4-C5-20261219-090040.zip`). Gates: **G1-C5** (this plan with decisions Y1–Y23 and cross-service changes E-C5-1..11 in §7, **and** the sprint file `SupplierBills.md` and `Phase4_Database_Design.md` §12–§13 written with it) → implementation → **G3-C5** (results review) |
| Specification | `docs/sprints/SupplierBills.md` (written 2026-12-19, awaiting review), `Phase4_Database_Design.md` §12–§13, `Phase4_Overview.md` §4, `AccountingEventMapping.md`, `DocumentManagement.md` |
| Depends on | C1 (Party, `PartyLookup`), C2 (`TaxService`), C3 (categories, purities, locations, `CategoryLookup`, `RateService`), C4 (G3-C4 approved 2026-12-19: receipts, lots, pool, category lines on accounting events, shared `DocumentNumber`, `PeriodService` year dates); Workflow approvals (2A); accounting events, mappings, posting exceptions, open items (2B); Document service (3) |
| Scope | New **Purchasing** service (skeleton, wiring, client `nexora-purchasing`); supplier bills with Metal / Jewellery / Stone / Service lines, fine weights, board-rate help, tax by `TaxService.Resolve`, round-off, scanned-bill attachment, approval, gapless numbering, posting; `PURCHASE_BILL_POSTED` accounting event with category lines; Inventory receipt from the posted bill; *Purchasing → Supplier bills* screen with the client's *New supplier bill* drawer. **Not in C5:** purchase returns and supplier payments (C6, Y2), job work and the karigar metal account (C7), purchase register / GST summary (C12), Docker / IIS wiring (Y23) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-19, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | No Purchasing code or wiring: `Nexora.slnx`, `tools/local-dev/*`, gateway `ocelot*.json`, Identity `ServiceTokens:Clients` and the runner have no `purchasing` entry | Service built from the Inventory layout; wiring as C3 E-C3-7; one user action (database, secret) |
| F2 | The event catalogue keeps **one active version per code** (`AccountingEventDefinition.Retire`); `EventResolver` always uses the active definition and mapping rules are keyed by **event code** only | Loading `PURCHASE_INVOICE_POSTED` v2 would retire v1 and change its components under existing rules → new code `PURCHASE_BILL_POSTED` v1 (Y3) |
| F3 | Engine: `AccountingEventPayload.WithLines` builds category lines (C4); role `PartyControl` takes the party's payable account for non-customer events; a payable credit becomes an `Invoice` open item, due date = the line's `DueDate` or party credit days; Wolverine discovers only classes named `*Handler` (F-C4-1) | One payload factory and one handler; open item needs no Engine change |
| F4 | `TaxService.Resolve` takes direction `Inward`, the seller unit, counterparty state and registration type; returns components per line and `rate_version_ids`. Only `nexora-inventory` holds `accounts.tax.resolve` (R-C2-b: no real caller yet) | Purchasing is the first caller of `Resolve` (closes R-C2-b) |
| F5 | `PartyLookup.Get / Search` return party / supplier / registration type, state, GSTIN, `terms.credit_days`, `default_payable_account_id`, `branch_unit_ids`, billing address | Supplier rules, due date and snapshot without a party projection (Y16) |
| F6 | Inventory gRPC: `CategoryLookup.GetCategories` (kind, metal, purity, HSN, tax code; `inventory.master.view`), `RateService.GetRates` (`inventory.rate.view`); **no RPC for purities or locations** | Two additive RPCs (Y18, E-C5-1 / E-C5-4) |
| F7 | Category kinds `Jewellery`, `Metal`, `Stone`, `Service`; location types include `Karigar`, `InTransit`, `Melting` | Line kind from the category kind (Y5); receiving-location rule |
| F8 | Inventory `StockPostingCore.PostAsync` already posts under `SystemActor` (approval answers); `stock_documents` has no source columns | Receipt from the bill reuses it; migration `StockSource` (§13 of the database design) |
| F9 | The Document service sends **every** `CheckAccess` to the Accounting Engine (`GrpcDocumentOwner`); the Engine refuses owner types other than `accounts.journal`; `DocumentAttachedV1` / `DocumentRemovedV1` are published | Owner routing by owner-type prefix (Y15, E-C5-5) |
| F10 | Workflow rules match **amount range and branch** only (`ApprovalRule`) | "Tax code overridden" cannot be a rule condition → own approval type (Y12) |
| F11 | Party registration types `Registered`, `Composition`, `Unregistered`, `Consumer`, `Overseas`; supplier types `Trade`, `BullionDealer`, `JobWorker`, `Service` | No-GST rule for suppliers that do not charge GST (Y10) |
| F12 | `Phase4_Overview.md` §2 lists purchase returns under C5; plan §13 places them in C6 | Y2 |
| F13 | `PeriodService.GetPeriodForDate` returns the period status and the year dates (C4) | Numbering and the period check need no change |

## 1. Deliverables

1. **Purchasing service** (`Api/src/Services/Purchasing`, 4 projects): migration `Initial` (database design §12), organisation projection,
   catalogues (6 permission keys, 3 settings), health, OpenAPI, gRPC clients (Party, Accounting Configuration, Inventory, User
   Administration, Configuration) with deadlines, gRPC server `DocumentOwner`.
2. **Supplier bills** (`SupplierBills.md`): drafts, preview, tax, board-rate help, validation, lists, exports, option endpoints, posting
   checks, approval, numbering, party snapshot, `PurchaseBillPostedV1`, `PURCHASE_BILL_POSTED`, accounting and stock answers, attachment count.
3. **Accounting**: catalogue entry `PURCHASE_BILL_POSTED` v1; Engine payload and handler.
4. **Inventory**: receipt from the posted bill (`StockSource` migration, consumer, `StockReceiptRecordedV1`), `CategoryLookup.GetPurities` /
   `GetLocations`.
5. **Document**: owner routing by owner-type prefix.
6. **App**: *Purchasing* menu, *Supplier bills* page, *New supplier bill* drawer (client screen), detail drawer, help, both `routes.json`.
7. **Tests**: `PurchaseBills.Tests.ps1` PB-00..PB-14, AP-11, closed-suite updates; GrpcProbe command `purchasing`.
8. **Docs**: as-built notes, overview change log (and the C5 / C6 row per Y2), `Local_Development_Setup.md`, plan §19.

## 2. Design

### 2.1 Service layers (Purchasing)

| Layer | Content |
|---|---|
| Domain | `PurchaseBill` (status machine Draft → Submitted → Posted / Rejected, Cancelled from Draft), `PurchaseBillLine` (kind from category kind, weights), pure `BillWeights` (net / fine rounding – same rule as Inventory `StockWeights`), `BillTotals`, error codes `purchasing.*` |
| Application | Commands create / update / cancel / preview / post; `BillPosting` (one transaction: re-check → number → snapshot → outbox); approval answer handlers; accounting answer handler; stock answer handler; attachment count handlers; queries (list, detail, export, options); validators; ports `IPartyDirectory`, `ITaxResolver`, `IFinancialYears`, `IInventoryCatalogue` (categories, purities, locations, rates), `IBillRepository`, `IBillSequences` |
| Infrastructure | EF mappings (§12), repositories, sequence allocator by raw SQL `FOR UPDATE` (column names in snake_case – F-C4-2), guard-trigger migration, gRPC clients with the service token (user token forwarded where the callee checks the user), Wolverine routing |
| Api | `SupplierBillsController`, `PurchasingFormController`, `DocumentOwnerGrpcService` |

### 2.2 Save and preview

```
Save / Preview(bill input)                                           (user token)
 1. PartyLookup.Get(supplier)            → type, state, registration type, payable account, credit days, branches
 2. CategoryLookup.GetCategories / GetPurities / GetLocations        → kinds, metals, purities, HSN, default tax code, location type
 3. PeriodService.GetPeriodForDate(bill date)                        → year id (supplier-bill-no rule), 422 period.not_found
 4. weights: net = gross − stone; fine = round(net × % / 100, 3)
 5. tax: supplier Registered → TaxService.Resolve(Inward, branch, state, type, lines(tax code, HSN, amount))
         Composition / Unregistered / Overseas → NotCharged (no call)
 6. totals: taxable + tax + round-off; board-rate hint: RateService.GetRates(org, bill date) → basis purity of each line's metal
 7. preview returns everything; save stores it (rate version ids included)
```

Any dependency unavailable → 503 `dependency_unavailable`, nothing saved. Calls run in parallel where independent and use the
deadlines from configuration.

### 2.3 Posting (one transaction + outbox)

```
Post(bill)                                    (request: user token → Submitted; approval answer: system actor → Posted)
 1. re-check (SupplierBills.md §1.7) outside the transaction (gRPC), period status Open, attachment rule
 2. request: status Submitted, ApprovalRequestedV1(type purchasing.bill | purchasing.bill.tax-override, ApprovalRequiredWithoutRule = false)
 3. answer ApprovalCompletedV1: bill FOR UPDATE (Submitted) → re-check again; failure → Rejected (reason = code), audit
 4. number = DocumentNumber.Format(format, year dates, year code, date, branch code, next(org, scope, year))   FOR UPDATE
 5. party snapshot; status Posted; accounting Pending; stock Pending / NotRequired
 6. outbox: AuditRecordedV1, PurchaseBillPostedV1 (stock lines), PurchaseBillAccountingPostedV1 (PURCHASE_BILL_POSTED, lines
    per category + tax + round-off + Gross, DueDate, PartyId), purchase_accounting_events row
 7. SaveChangesAsync once (commits)
```

### 2.4 Accounting event (Y3, Y4)

```
PurchaseBillAccountingPostedV1(Document{ Purchasing, SupplierBill, id, PB/26-27/0001, bill date, party, due date, branch },
  Lines: [ { MetalValue 144620.00 BULLION }, { JewelleryValue 98000.00 NECKLACE }, { ServiceCharges 2500.00 JOBWORK },
           { CGST 3672.30 }, { SGST 3672.30 }, { RoundOffDebit 0.40 }, { Gross 252465.00 } ])
 → Engine: AccountingEventPayload.WithLines → MappingResolver per line (item category 8, branch 4, party category 2)
 → one Auto journal: Dr Inventory – bullion / necklace, Dr Job-work charges, Dr Input CGST / SGST, Dr Round-off, Cr supplier payable
 → open item Invoice, ref PB/26-27/0001, due date from the event
```

### 2.5 Stock receipt (Y17)

```
PurchaseBillPostedV1 ─▶ Inventory consumer (inbox, idempotent; unique source on stock_documents)
   receipt document (Receipt, source Purchasing / bill id / PB no.), lines In: metal lots (pool), untagged jewellery lots
   StockPostingCore.PostAsync(system actor)  → SR/26-27/nnnn, movements, StockMovementRecordedV1, audit, no accounting event
   outbox: StockReceiptRecordedV1(source, stock document id / number, [source line id → lot id / lot number])
                                              ─▶ Purchasing: bill stock_status Received, lot per line
```

### 2.6 Attachments (Y15)

`Document:OwnerServices` maps owner-type prefixes to gRPC addresses (`accounts.` → Engine, `purchasing.` → Purchasing); the
Document service keeps one `DocumentOwner` client per address and picks it by prefix (an unknown prefix is answered 404, as an unknown
owner type is today). Purchasing's `DocumentOwnerGrpcService` follows the Engine's: user tokens only, bill read in the caller's
scope, permission by action and status (`SupplierBills.md` §1.6). `DocumentAttachedV1` / `DocumentRemovedV1` with owner type
`purchasing.bill` update `attachment_count` (inbox, idempotent; never below 0).

### 2.7 Permissions and gRPC

| Endpoint / RPC | Permission |
|---|---|
| Bills list / detail / preview, `form/*` | `purchasing.bill.view` (preview also with `purchasing.bill.create`) |
| Create / update / cancel draft | `purchasing.bill.create` |
| Post | `purchasing.bill.post` |
| Export | `purchasing.bill.export` |
| Tax code different from the default | `purchasing.bill.override-tax` |
| Workflow rule levels (types `purchasing.bill`, `purchasing.bill.tax-override`) | `purchasing.bill.approve` |
| `DocumentOwner.CheckAccess` (user token only) | by action (§1.6) |
| Inventory `CategoryLookup.GetPurities / GetLocations` | `inventory.master.view` (service or user token, as `GetCategories`) |

Bills are `IUnitScoped`. Service-token consumers (answers) run with `IgnoreDataScope`. Supplier GSTIN masked without
`parties.taxid.reveal`.

### 2.8 Frontend

`domains/purchasing`: `SupplierBillsPage` (shared `DataTable`, filters, status / accounting / stock tags, export), `SupplierBillDrawer`
laid out as the client screen (row 1: *Supplier / karigar* search select with type and state, *Supplier bill no.*, *Bill date*; row 2:
*GST %* with the hint *Default by category — confirm with accountant* (editable only with `purchasing.bill.override-tax`), *Scanned
bill* attach area; line grid *Description · Category · Gross g · Purity % · Fine g · Amount ₹* (Jewellery adds *Stone g · Net g*),
*+ Add line*, board-rate hint *24K board rate today ₹14,462/g* with *Use board rate*; *Receive into* location, due date, round-off and
note in a collapsible *More* section; footer *Bill total ₹… (GST 3 %: ₹…)*, *Cancel*, *Save draft*, **Post bill**), `SupplierBillView`
(detail: lines with lots, tax components, attachments, approval, journal link `/accounts/journals/{id}`, stock receipt). All figures
from `POST …/bills/preview` (debounced). Attachments reuse the shared attachment component of the journal drawer (Phase 3 C9).
Names instead of ids, 403 / 404 / 409 / 422 / 503 handling, help per screen, permission-driven actions.

## 3. Code affected

### 3.1 Within C5

`Api/src/Services/Purchasing/*` (new), `Api/src/Contracts/*` (new files and the additive changes of E-C5-1), `App/src/domains/purchasing/*`
(new), help content, `tests/runtime/PurchaseBills.Tests.ps1` (new), GrpcProbe command `purchasing`.

### 3.2 Changes outside C5 – **each needs its own approval** (§7)

| Item | Where | Change |
|---|---|---|
| **E-C5-1** | Contracts | `Purchasing/PurchasingEvents.cs` (new): `PurchaseBillPostedV1(BillId, Number, UnitId, LocationId, BillDate, PartyId, Lines[LineId, LineNo, Kind, CategoryId, MetalId, PurityId, PurityPercent, Gross, Stone, Net, Fine, Amount, Description])`; `Inventory/InventoryEvents.cs`: `StockReceiptRecordedV1(SourceModule, SourceDocumentId, StockDocumentId, StockDocumentNumber, Lots[SourceLineId, LotId, LotNumber])`; `Accounting/AccountingSourceEvents.cs`: `PurchaseBillAccountingPostedV1(Document, Lines)`; `inventory/v1/category_lookup.proto`: `GetPurities`, `GetLocations` RPCs and messages (additive) |
| **E-C5-2** | Accounting Configuration (data) | `accounting-events.json`: `PURCHASE_BILL_POSTED` v1 (components `MetalValue`, `JewelleryValue`, `StoneValue`, `ServiceCharges`, `CGST`, `SGST`, `UTGST`, `IGST`, `Cess`, `RoundOffDebit` (Dr), `RoundOffCredit` (Cr), `Gross` (Cr); dimensions `branch`, `partyCategory`, `itemCategory`; role `PartyControl`) |
| **E-C5-3** | Accounting Engine | `AccountingEventPayload.PurchaseBill` code + `From(PurchaseBillAccountingPostedV1)` (`WithLines`); `PurchaseBillAccountingPostedHandler` |
| **E-C5-4** | Inventory | Migration `StockSource` (source columns, unique source index, `source_line_id`); `PurchaseBillPostedHandler` → receipt through `StockPostingCore`; `StockReceiptRecordedV1`; `CategoryLookupGrpcService.GetPurities / GetLocations`; stock document detail shows the source |
| **E-C5-5** | Document | `Document:OwnerServices` (prefix → address, configuration), owner client picked by prefix; Development / Docker settings for `accounts.` (unchanged address) and `purchasing.` |
| **E-C5-6** | Identity (configuration) | Client `nexora-purchasing`: `parties.party.lookup`, `accounts.tax.resolve`, `accounts.year.view`, `admin.organization.view`, `config.setting.view`, `inventory.master.view`, `inventory.rate.view` |
| **E-C5-7** | Workflow (configuration) | `Workflow:TransactionTypes`: `"purchasing.bill": "Supplier bill"`, `"purchasing.bill.tax-override": "Supplier bill (tax override)"` |
| **E-C5-8** | User Administration | Menu group `purchasing` (*Purchasing*, `ShoppingCartOutlined`, after *Inventory*) with `purchasing.bills` (*Supplier bills*, `FileTextOutlined`); no role carry-over, no seed roles (Y20) |
| **E-C5-9** | Wiring | `Nexora.slnx`; `ocelot.Development.json` route `/api/v1/purchasing/{everything}` (GET, POST, PUT) + Swagger; `common.ps1` (`nexora_purchasing`, `nexora_purchasing_app`), `setup-postgres.ps1`, `configure-secrets.ps1` (connection strings, runtime password, `PurchasingServiceClientSecret`), `start-all.bat` / `stop-all.bat`; runner (start, health, suite `PurchaseBills`, outage cases); GrpcProbe `purchasing`; `Local_Development_Setup.md` |
| **E-C5-10** | App (outside `domains/purchasing`) | Both `routes.json`, route config, menu icons, help registry |
| **E-C5-11** | Closed suites and docs | `AutoPosting.Tests.ps1` **AP-11**; `Documents.Tests.ps1` (journal owner through the new routing; unknown prefix); suites that count menu groups, permission keys or catalogue events; `Phase4_Overview.md` §2 C5 / C6 rows (Y2) |

**User action before S1 completes:** `tools/local-dev/setup-postgres.ps1` (creates `nexora_purchasing` and `nexora_purchasing_app`; the
postgres admin password is entered by you at the prompt, never written to files or chat) and `configure-secrets.ps1` (new client
secret and connection strings); restart Identity if it runs outside the runner.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C5-*`; baseline build 0 / 0; ports 7231 / 7232 free (Lighthouse Nexus ports untouched) | – |
| S1 | Purchasing skeleton from the Inventory layout, wiring (E-C5-9), Identity client (E-C5-6), migration `Initial`, catalogues, organisation projection, health; **pause for the user's `setup-postgres.ps1` / `configure-secrets.ps1` run** | user action |
| S2 | Contracts (E-C5-1), catalogue entry (E-C5-2), Engine handler (E-C5-3), Inventory lookups (part of E-C5-4); AP-11; `AutoPosting`, `EventMapping`, `InventoryMasters` suites green | – |
| S3 | Bills: domain, drafts, preview, tax, board-rate help, validation, lists, exports, option endpoints | – |
| S4 | Posting, numbering, approvals (E-C5-7), accounting event and answers | – |
| S5 | Inventory receipt from the bill (E-C5-4), answer; `Stock` suite green | – |
| S6 | Attachments: Document routing (E-C5-5), `DocumentOwner` in Purchasing, attachment count; `Documents` suite green | – |
| S7 | Menu (E-C5-8); App pages, drawer, help, routes (E-C5-10) | – |
| S8 | `PurchaseBills.Tests.ps1`, GrpcProbe `purchasing`, closed-suite updates (E-C5-11) | – |
| S9 | Builds (Release + Debug, non-incremental), frontend typecheck / lint / build / rule check, complete suite with outage tests, docs; stop | **G3-C5** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `PurchaseBills.Tests.ps1` | PB-00..PB-14 as in `SupplierBills.md` §1.12 (PB-11 Engine stopped, PB-12 Inventory stopped, PB-13 Accounting Configuration stopped, PB-14 Purchasing stopped) |
| `AutoPosting.Tests.ps1` | **AP-11:** `PURCHASE_BILL_POSTED` with two item categories, tax and round-off posts one balanced journal and a payable open item with the bill's due date; the 2B `PURCHASE_INVOICE_POSTED` posts exactly as before |
| `Documents.Tests.ps1` | Journal attachments unchanged through the prefix routing; an unknown owner-type prefix answers 404 (as today) |
| `Stock.Tests.ps1`, `InventoryMasters.Tests.ps1` | Unchanged cases stay green after `StockSource` and the new lookups |
| complete suite | every suite with `-IncludeOutageTests` |

GrpcProbe `purchasing`: `DocumentOwner.CheckAccess` with a service token (PermissionDenied) and with a user token (allowed / not found);
`CategoryLookup.GetPurities / GetLocations` with the Purchasing service token. A test print of the bill is not part of C5 (no print
layout, Y19).

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`;
`PurchaseBills`, `AutoPosting`, `EventMapping`, `Documents`, `Stock`, `InventoryMasters`, `TaxConfiguration`, `PartyMaster` suites;
complete suite with outage tests (all green or each failure explained). No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| Y1 | Size of the checkpoint | **One checkpoint C5** (steps S0–S9, suites green after each step) | Split into C5a (service, drafts, tax, screen) and C5b (posting, accounting, receipt, attachments) |
| Y2 | Purchase returns | **In C6** with supplier payments, as plan §13 (they need the payment-side allocation); the overview's C5 row is corrected | Build returns in C5 (overview §2 wording) |
| Y3 | Accounting event identity | **New code `PURCHASE_BILL_POSTED` v1**; `PURCHASE_INVOICE_POSTED` v1 stays as it is (F2: one active version per code, rules per code) | Load the plan's "v2" as version 2 of `PURCHASE_INVOICE_POSTED` – retires v1 and changes the components that existing rules point to |
| Y4 | Event components | **By category kind with item-category lines: `MetalValue`, `JewelleryValue`, `StoneValue`, `ServiceCharges`; tax `CGST` / `SGST` / `UTGST` / `IGST` / `Cess`; `RoundOffDebit` / `RoundOffCredit`; `Gross` (PartyControl)**. Job-work, hallmarking and freight accounts are chosen by item category | Plan names `JobWorkCharges` / `OtherExpense` (needs lines without a category) |
| Y5 | Line kinds | **Every line has an Inventory item category; its kind decides the line kind** (Service categories carry SAC and tax code for job work and expenses) | A free *Other expense* line with its own HSN / tax code and no category |
| Y6 | Jewellery bought by weight | **Untagged jewellery lot** at receipt; tagged with the C4 *Tagging* document (cost shared by fine weight) | Pieces (tags) created from the bill at receipt |
| Y7 | Stone and service lines | **Value only, no stock** (C4 W4: no separate stone stock) | Stone lots |
| Y8 | Stock cost | **Line amount (taxable value); GST is input credit; round-off not in cost** | Include round-off proportionally |
| Y9 | GST % on the screen | **Tax code per line, default from the category (else its HSN default); header *GST %* shows one rate or *Mixed*; changing it needs `purchasing.bill.override-tax`, is audited and marks the bill** | One header tax code for the whole bill (the screen literally) |
| Y10 | Suppliers that do not charge GST | **Composition, Unregistered, Overseas → no GST on the bill (`NotCharged`)**; reverse charge and import IGST stay out of Phase 4 | Refuse bills from such suppliers |
| Y11 | Round-off | **Entered by the user to match the supplier's total, limited by `purchasing.bill.max-round-off` (1.00)** | Automatic rounding to the rupee by a setting |
| Y12 | Approval | **Always through Workflow (`ApprovalRequiredWithoutRule = false`), type `purchasing.bill`; a bill with an overridden tax code uses `purchasing.bill.tax-override`** (a rule from 0 makes every override need approval – F10) | Overrides always need approval (fail-closed type, as board rates D-C3-2) |
| Y13 | Lifecycle on the screen | **Drawer = client screen with *Save draft* and *Post bill* (Post = save + submit); statuses Draft / Submitted / Posted / Rejected / Cancelled; a failed re-check at the approval answer → `Rejected`** (C4 W12) | Post only, no drafts (screen literally) |
| Y14 | Numbers | **`PB/{FY:yy-yy}/{SEQ:4}` gapless per company + financial year (shared formatter, `PeriodService`); supplier bill no. unique per supplier + financial year among live bills, ignoring case and spaces** | Supplier bill no. unique per supplier for ever |
| Y15 | Attachments | **Document service routes owner checks by owner-type prefix (configuration); Purchasing serves `DocumentOwner` for `purchasing.bill`; count kept from Document events; required at posting by `purchasing.bill.attachment-required` (true)** | Purchasing calls a new Document gRPC at posting to count attachments |
| Y16 | Party data | **No party projection in Purchasing in C5: `PartyLookup` at save and posting, name stored for lists, full snapshot at posting** (overview §4.3) | Consume `PartySnapshotV1` into a projection now (overview §4.5 lists Purchasing as a consumer – kept for C6 when balances are needed) |
| Y17 | Stock receipt | **Inventory consumes `PurchaseBillPostedV1` and posts a `Receipt` stock document with the bill as source (idempotent), no accounting event; answers `StockReceiptRecordedV1`; receiving location chosen on the bill** | Inventory creates the receipt as a draft for a storekeeper to confirm |
| Y18 | Inventory lookups and client rights | **`CategoryLookup.GetPurities` / `GetLocations` (additive, `inventory.master.view`); client `nexora-purchasing` with the seven keys of E-C5-6** | A new `MasterLookup` service |
| Y19 | Permission keys | **`purchasing.bill.view`, `.create` (create, edit, cancel, attach), `.post`, `.export`, `.override-tax`, `.approve`**; no `print` until a bill print layout exists | Plan list (`edit`, `submit`, `cancel`, `print` as separate keys) |
| Y20 | Menu and roles | **Group *Purchasing* with *Supplier bills*; no carry-over, no seed roles** (as W19) | Create *Purchase Officer* now |
| Y21 | Board-rate help | **Hint = basis-purity rate of the line's metal on the bill date (`RateService`); *Use board rate* → preview amount = fine × rate; amount editable** | Default every metal line's amount from the board rate |
| Y22 | Due date | **Bill date + supplier credit days, editable (not before the bill date); sent on the event** | Always from terms, not editable |
| Y23 | Deployment wiring | **Local Development only** (`ocelot.Development.json`, local-dev scripts, runner); `ocelot.json` / `ocelot.Docker.json` / IIS with the deployment work (as D-C3-3) | Docker and production gateway routes now |

## 8. Risks

| Risk | Mitigation |
|---|---|
| A new service stretches local setup | Same wiring as Inventory (C3); one user action before S1 completes; port check in S0 |
| The Document routing change breaks journal attachments | `accounts.` keeps the Engine address; `Documents` suite after S6; unknown prefix answered 404 as before |
| The bill posts but Inventory cannot receive it | Idempotent consumer, retries + dead-letter queue, bill shows *Stock receipt pending*; C11 reconciliation compares bills with receipts |
| Mappings for the new event are missing at a client company | Posting exception (reprocessable), bill *Failed* with a link; the mapping set "Jewellery retail (Ind AS)" follows in C11; P4-Q8 treatment to be confirmed by the accountant |
| Tax resolved at save differs at posting | Posting re-resolves (`tax.changed`); rate versions stored |
| An attachment uploaded a moment before posting is not yet counted | Count from events (normally < 1 s); clear message, retry |
| Approval round trip even without a rule leaves bills briefly `Submitted` | Same accepted pattern as C4 W11; the drawer shows *Submitted – posting…* and refreshes |
| Accounting Configuration down blocks saving | 503 with nothing changed (PB-13); numbers stay gapless |

## 9. Close-out

Stop for **G3-C5** with results, deviations and remaining risks. C6 is not started without the user's go-ahead.

---

© 2026 NEXORA. All rights reserved.
