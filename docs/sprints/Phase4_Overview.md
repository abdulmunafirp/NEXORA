This file defines the **Phase 4 – Operational Modules (Jewellery Retail and Manufacturing)** scope, sprint order and shared conventions for this project.
Claude must follow these requirement specifications, together with the individual sprint files listed below, when generating the application.

| Item | Value |
|---|---|
| Phase | 4 (plan §9, Sprints 17–24, ~16 weeks) |
| Status | **Phase 4 closed 2026-12-27 (G3-C14b approved)** · **Decisions accepted 2026-12-14** (P4-Q1..Q26 as proposed; user: "approved default recommendation") · Sprint 17 files (`PartyMaster.md`, `TaxConfiguration.md`) **approved 2026-12-14**; Sprint 17 database design **approved 2026-12-14**; C1 closed (G3-C1 2026-12-18), C2 closed (G3-C2 2026-12-18) · Sprint 18 files `InventoryMasters.md`, `BoardRates.md` and the C3 task plan **approved 2026-12-18** (G1-C3) · later sprint files written sprint by sprint |
| Plan | `docs/implementation/Phase4_Implementation_Plan.md` |
| Physical design | `docs/implementation/Phase4_Database_Design.md` – Sprint 17 part (Party, Engine projection, tax tables) written 2026-12-14, awaiting review; later sprints added with their sprint files |
| Client screens | `docs/Customer/NewOrder.png`, `SalesInvoice.png`, `SuppliersBill.png`, `SuppliersPayment.png` |
| Sources | `docs/requirements/BaseWorkflow.md` §2.2, §3.1–3.3, §5, §6, §8 · `NEXORA_Implementation_Plan.md` §1, §4, §8, §9 (Phase 4), §14 · `Phase1_Overview.md` §4, `Phase2A_Overview.md` §4, `Phase2B_Overview.md` §4, `Phase3_Overview.md` §4 (conventions carried over) · `ReceivablesPayables.md`, `AccountingEventMapping.md`, `DocumentManagement.md` |
| Decisions applied | **D1**, **D2**, **D4** (gRPC only), **D5**, **D7** (no Docker locally; Docker work deferred), **D8**, **D10**, **D11**, **D12** (no unit tests) · P2A, P2B, P3 decisions unchanged · **P4-Q1..Q26** (§6) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

---

## 1. Sprint files

| WP | Sprint file | Service(s) | Written |
|---|---|---|---|
| 4.1 (party master, migration of 2B parties, walk-in customers, KYC) | `PartyMaster.md` | Party (new), Accounting Engine (projection), App | 2026-12-14 |
| 4.10 (GST tax codes, HSN, tax registrations, place of supply, `TaxService`) | `TaxConfiguration.md` | Accounting Configuration, App | 2026-12-14 |
| 4.2 (metals, purities, categories, designs, locations) | `InventoryMasters.md` | Inventory (new), App | 2026-12-18 (approved) |
| 4.3 (board rates, rate locks) | `BoardRates.md` | Inventory, App | 2026-12-18 (approved) |
| 4.4 (pieces, lots, movements, tagging, HUID, reservations, transfers, adjustments, melting, valuation) | `StockManagement.md` | Inventory, App | Sprint 18 |
| 4.5 (supplier bills, purchase returns) | `SupplierBills.md` | Purchasing (new), Inventory, App | Sprint 19 |
| 4.5 (supplier payments in money, allocation by document ref, early discount, advances) | `SupplierPayments.md` | Purchasing, Accounting Engine, App | Sprint 19 |
| 4.6 (job orders, metal issue / receipt, karigar metal account, fine-gold settlement) | `KarigarJobWork.md` | Purchasing, Inventory, App | 2026-12-20 (approved) |
| 4.7 (custom orders, rate lock, advance, cancellation) | `SalesOrders.md` | Sales (new), Inventory, Purchasing, App | Sprint 21 |
| 4.8 (counter invoices, price engine, tenders, GST invoice print) | `SalesInvoices.md` | Sales, Inventory, Accounting Engine, App | 2026-12-23 (approved; C9a and C9b closed 2026-12-24) |
| 4.9 (sales returns, customer receipts, credit / KYC / cash rules) | `SalesReturnsAndReceipts.md` | Sales, Inventory, Accounting Engine, App | 2026-12-24 (approved; C10 closed 2026-12-24 – G3-C10a and G3-C10b approved) |
| 4.11 (events, components, roles, seed mapping set, reconciliation) | `OperationalAccountingEvents.md` | Accounting Configuration, Reporting, Accounting Engine, Sales, Purchasing, Inventory, App | 2026-12-25 (approved at G1-C11; C11a and C11b approved at G3; C11 complete) |
| 4.12 (operational projections and reports, dashboard tiles) | `OperationalReports.md` | Reporting, Sales, Purchasing, Inventory, App | 2026-12-25 (approved at G1-C12; C12a approved at G3-C12a; C12b approved at G3-C12b – C12 closed) |
| C14 (old-gold exchange, P4-Q20 – included at G3-C13) | `OldGoldExchange.md` | Sales, Inventory, Accounting Configuration | approved 2026-12-26 (G1-C14) – **G3-C14a approved 2026-12-26**; **G3-C14b approved 2026-12-27 – C14 closed** |
| 4.13 (frontend) | each sprint file's UI section + §4.9 | App | – |

## 2. Sprint order and checkpoints

Every checkpoint follows the established procedure: zip snapshot `YOA-pre-P4-Cn-*` → execution task plan (G1, approved by the
user) → change → full build Release + Debug 0 warnings / 0 errors → frontend typecheck / lint / build / rule check → complete
runtime suite including outage tests → checkpoint log (plan §19) → user review (G3). Numbering restarts at C1 for Phase 4.

| Sprint | Checkpoint | Content | Sprint file | Runtime suite |
|---|---|---|---|---|
| **17** – Masters and tax | C1 | **Party service** from the template (7211 / 7212, `nexora_party`, gateway route, setup scripts, permission + setting catalogues, service client `nexora-party`); party master (kinds, supplier types, tax details, addresses, contacts, terms, control accounts, KYC); walk-in customer per branch; **migration** of the Engine parties (same ids); Engine party projection (`PartySnapshotV1`), 2B party write endpoints → `410 party.moved`; `PartyLookup` gRPC; *Masters → Customers / Suppliers and karigars* screens (replacing `/accounts/parties`) | PartyMaster | `PartyMaster.Tests.ps1` PM-.. |
| | C2 | **Tax configuration** in Accounting Configuration: tax regions (GST state codes), tax registrations (company / branch GSTIN), tax codes with components and effective dates, HSN / SAC codes, `TaxService.Resolve` gRPC; *Tax codes* and *Tax registrations* screens | TaxConfiguration | `TaxConfiguration.Tests.ps1` TX-.. |
| **18** – Inventory | C3 | **Inventory service** (7221 / 7222, `nexora_inventory`); metals, purities, item categories (pricing / tax / HSN defaults), designs, warehouses / locations; **board rates** (basis entry, derived karats, history, approval option), `RateService` (get / lock), `BoardRateChangedV1` | InventoryMasters, BoardRates | `InventoryMasters` IM-.., `BoardRates` BR-.. |
| | C4 | Stock: pieces, lots, append-only movements, receipts (opening stock), tagging, HUID, reservations, transfers, adjustments (approval), melting, stock count, valuation; `STOCK_ADJUSTMENT_POSTED`, `METAL_LOSS_POSTED`; stock screens, tag label PDF | StockManagement | `Stock` ST-.. |
| **19** – Purchasing | C5 | **Purchasing service** (7231 / 7232, `nexora_purchasing`); supplier bills (metal / jewellery / stone / job-work / other lines, tax by `TaxService`, attachment, approval, posting, numbering), `PurchaseBillPostedV1` → Inventory receipt, `PURCHASE_BILL_POSTED` v1 (SB-D2); *New supplier bill* screen; purchase returns moved to C6 (Y2) | SupplierBills, OperationalAccountingEvents | `SupplierBills` PB-.. |
| | C6 | Purchase returns (Y2); supplier payments (money, allocation by document ref, early discount, advance), Engine allocation-by-ref in event postings + `OpenItems.ListForParty` gRPC, `SUPPLIER_PAYMENT_MADE`; *Supplier payment* screen (Money) | SupplierPayments | `SupplierPayments` SP-.. |
| **20** – Job work | C7 | Job orders, metal issue to karigar locations, job-work receipt → tagged pieces, wastage allowance, karigar metal ledger, `JOBWORK_METAL_RECEIVED`, fine-gold settlement (`METAL_SETTLEMENT_POSTED`, *Fine gold weight* toggle on the payment screen) | KarigarJobWork | `JobWork` JW-.., `MetalSettlement` MS-.. |
| **21** – Orders | C8 | **Sales service** (7241 / 7242, `nexora_sales`); price engine + `/sales/price/preview` (SI-CALC-01 = the client invoice example); sales orders (types, rate-fixed / unfixed, estimate, suggested advance, design photos, `SalesOrderConfirmedV1` → job order, cancel with refund / forfeit); *New order* screen | SalesOrders | `SalesOrders` SO-.. |
| **22** – Invoices | C9 | Sales invoices (tag scan + reservation, order lines with locked rate, rate override + tolerance, HUID rule, discounts, tenders incl. split and advance adjustment, approval rules), `SALES_INVOICE_POSTED` v2 with tender settlement in one journal, `SalesInvoicePostedV1` → `STOCK_ISSUED_FOR_SALE`; *New sale invoice* screen, GST invoice PDF | SalesInvoices | `SalesInvoices` SI-.. |
| | C10 | Sales returns (credit notes), customer receipts with allocation, credit-limit / KYC / cash-limit rules | SalesReturnsAndReceipts | `SalesReturns` SR-.., `CustomerReceipts` CR-.. |
| **23** – Integration and reports | C11 | Seed mapping set "Jewellery retail (Ind AS)"; reconciliation extension (documents ↔ journals, stock ↔ GL, metal payable ↔ GL); dashboard tiles | OperationalAccountingEvents | `Phase4Recon` RC-.. |
| | C12 | Reporting projections and reports: stock summary / ledger, sales and purchase registers, GST summary, order book, karigar metal balances, board-rate history | OperationalReports | `OperationalReports` OR-.. |
| **24** – Exit | C13 | `Phase4Exit.Tests.ps1` (one test per exit criterion, §5), service documentation `Phase4_Operational_Services.md`, `Local_Development_Setup.md` (new services, ports, databases, secrets), close-out | §5 | P4-EX |
| optional | C14 | Old-gold exchange on the invoice (P4-Q20) | OldGoldExchange | `OldGold` OG-.. |

**Dependencies:** C1 before everything (parties); C2 before C5 and C8 (tax); C3 before C5 and C8 (rates, categories); C4
before C5, C7, C9 (stock); C6 needs C5; C7 needs C4–C6; C9 needs C8; C10 needs C9; C11 needs C5–C10; C12 needs C11.
C2 can run in parallel with C1 if the team splits; the order above is the single-stream order.

**Start (P4-Q26):** code starts after the user approves this overview, the plan and the sprint file of the checkpoint.

## 3. Services, databases and ports

| Service | HTTP / gRPC | Database / schema | New gateway upstream paths (both Ocelot profiles; Docker profile when Docker work resumes) |
|---|---|---|---|
| Party (new) | 7211 / 7212 | `nexora_party` / `party` | `/api/v1/parties/{everything}` |
| Inventory (new) | 7221 / 7222 | `nexora_inventory` / `inventory` | `/api/v1/inventory/{everything}` |
| Purchasing (new) | 7231 / 7232 | `nexora_purchasing` / `purchasing` | `/api/v1/purchasing/{everything}` |
| Sales (new) | 7241 / 7242 | `nexora_sales` / `sales` | `/api/v1/sales/{everything}` |
| Accounting Configuration (7151 / 7152) | – | + tax tables, new event definitions | `/api/v1/accounts/tax/{everything}` |
| Accounting Engine (7161 / 7162) | – | parties become a projection; allocation by document ref | none new (2B party write routes answer 410) |
| Reporting (7181 / 7182) | – | + operational projections | none new (`/api/v1/reports/*` exists) |

Service clients (P2B-Q17 service identity): `nexora-party`, `nexora-inventory`, `nexora-purchasing`, `nexora-sales`, each with
only the permissions it needs (listed per sprint file). Secrets only through `configure-secrets.ps1` (user secrets).

### 3.1 Service interactions (new in Phase 4)

| From → To | Kind | Contract | Use |
|---|---|---|---|
| Party → Engine | event | `PartySnapshotV1` (full state, `Version`) | Sub-ledger projection (refinement R1) |
| Party → Reporting | events (existing contracts, new publisher) | `PartyCreatedV1`, `PartyUpdatedV1`, `PartyStatusChangedV1` | Reporting `parties` projection unchanged |
| Party → Engine | gRPC (service token, existing) | `LedgerFeed.GetParties` | One-time migration and verification (C1) |
| Party → Accounting Configuration | gRPC (service token, existing) | `AccountLookup.GetAccounts` | Control-account validation |
| Sales, Purchasing → Party | gRPC | `PartyLookup.Get / GetMany / Search` | Party facts at save (type, state, terms, credit limit, active) |
| Sales, Purchasing → Accounting Configuration | gRPC | `TaxService.Resolve`, `TaxService.GetRegistration` | Tax components, intra- / inter-state |
| Sales, Purchasing → Inventory | gRPC | `RateService.GetRate / LockRate`, `StockService.Reserve / Release / GetPieces / GetLots` | Pricing and stock |
| Sales → Purchasing | event | `SalesOrderConfirmedV1`, `SalesOrderCancelledV1` | Job orders |
| Sales, Purchasing → Inventory | events | `SalesInvoicePostedV1`, `SalesReturnPostedV1`, `PurchaseBillPostedV1`, `JobWorkReceiptPostedV1`, `MetalSettlementPostedV1` | Stock movements |
| Sales, Purchasing, Inventory → Engine | accounting events | plan §8.2 | Journals |
| Engine → Sales, Purchasing, Inventory | events (existing) | `AccountingPostingCompletedV1`, `AccountingPostingFailedV1` | Accounting status on the document |
| Sales, Purchasing → Engine | gRPC (user token) | `OpenItems.ListForParty` (new) | Open bills / invoices on the payment and receipt screens |
| Document → Party, Sales, Purchasing | gRPC (user token) | `DocumentOwner.CheckAccess` (each service implements it) | KYC copies, design photos, scanned bills |
| Sales, Purchasing, Inventory → Workflow | events (existing pattern) | `ApprovalRequestedV1` / `ApprovalCompletedV1` / `ApprovalRejectedV1` | Approvals (plan §9.1) |
| all four → Reporting | events | domain events of each sprint file | Operational projections (C12) |

The Phase 2A rules stay: gRPC with deadlines and retries; an unavailable dependency answers **503 `dependency_unavailable`**
and changes nothing; messages are retried and never lost. Consumers without a user use the service identity, the
`ConsumerScope` holder and the ambient `SystemActor` (Phase 2B lesson: no `IServiceProvider` in Wolverine-built constructors).

## 4. Shared conventions (apply to every Phase 4 sprint file)

`Phase1_Overview.md` §4, `Phase2A_Overview.md` §4, `Phase2B_Overview.md` §4 and `Phase3_Overview.md` §4 apply unchanged
(UUID v7, audit columns, `xmin` row versions, `active` flag, response envelope, list conventions and exports, FluentValidation,
`[HasPermission]`, outbox + inbox, codes stored as typed and unique ignoring case, `numeric(19,4)`, dates as `date`, company =
financial entity, data-scope filters, `UniqueViolations`, triggers mapped to 409 `record_immutable`, sensitive-data masking
with audited reveal endpoints). Additions:

### 4.1 Operational documents
- One aggregate per document (header + lines) with the lifecycle **Draft → Submitted → (UnderApproval) → Posted**, plus
  **Cancelled** (draft only) and correction **only by a return / reversal document**. Posted rows are immutable (repository +
  DB trigger + no UPDATE / DELETE grant on posted rows).
- **Numbers are assigned at posting**, gapless per company + document type (+ branch when the format contains `{BRANCH}`) +
  financial year (D11); drafts show a temporary reference `DRAFT-…`. Formats are Configuration settings
  (`numbering.<document>.format`).
- **New numbering token `{FY:yy-yy}`** (e.g. `26-27`), derived from the financial year's start and end dates, beside the
  existing `{FY}` (year code). The token formatter moves from the Engine to `Nexora.BuildingBlocks.Application` so every service
  formats numbers the same way; the financial year of a document date comes from `PeriodService` (existing gRPC).
- Each document stores its **accounting status** (`NotRequired` / `Pending` / `Posted` + journal id and number / `Failed` +
  reason) from `AccountingPostingCompleted/FailedV1`; the screen links to the journal or the posting exception.
- Every document carries `organization_id` (company) and `unit_id` (branch) and is branch-scoped (`IUnitScoped`).

### 4.2 Weights, purity, rates and money
| Quantity | Type | Display |
|---|---|---|
| Money | `numeric(19,4)` (D10); every computed component rounded to 2 decimals, `MidpointRounding.AwayFromZero` | company locale (en-IN → `₹1,83,664.66`) |
| Weight (g) | `numeric(12,3)` (milligram) | 3 decimals |
| Purity (%) | `numeric(7,4)` | up to 2 decimals (91.6, 99.9) |
| Rate per gram | `numeric(19,4)` | 2 decimals |
| Fine weight | `net × purity / 100`, rounded to 3 decimals | 3 decimals |

All financial figures shown on a screen before posting come from a server preview endpoint; the browser never computes posted
values. Currency symbol and locale come from the company's base currency – never hardcoded.

### 4.3 Parties in documents
Documents store the party id plus a **snapshot** of what the printed document needs (name, GSTIN, state, billing address)
taken at posting, so a later master change never alters a posted document. Party facts at save come from `PartyLookup`
(gRPC); an inactive party is refused (`party.inactive`).

### 4.4 Tax in documents
Every taxable line stores tax code, HSN / SAC, taxable value and its component amounts (CGST / SGST / IGST / Cess) as resolved
by `TaxService.Resolve` at save; posting re-resolves and refuses when the result changed (`tax.changed`, the user re-saves).
Place of supply: customer's / supplier's state from the party (walk-in and unregistered customers → the branch's state).

### 4.5 Events (additions to plan §8)

| Event | Publisher | Consumers |
|---|---|---|
| `PartySnapshotV1` | Party | Engine, Sales, Purchasing |
| `PartyCreatedV1`, `PartyUpdatedV1`, `PartyStatusChangedV1` (publisher moves from the Engine) | Party | Reporting |
| `TaxCodeChangedV1`, `TaxRegistrationChangedV1` | Accounting Configuration | Reporting (C12), audit |
| `BoardRateChangedV1` | Inventory | Reporting, Sales / Purchasing screens |
| `SalesOrderConfirmedV1`, `SalesOrderCancelledV1`, `SalesInvoicePostedV1`, `SalesReturnPostedV1` | Sales | Purchasing, Inventory, Reporting |
| `PurchaseBillPostedV1`, `JobWorkReceiptPostedV1`, `MetalSettlementPostedV1`, `PurchaseReturnPostedV1` | Purchasing | Inventory, Reporting |
| `StockMovementRecordedV1` | Inventory | Reporting |
| accounting events (plan §8.2) | Sales, Purchasing, Inventory | Engine |

### 4.6 Permissions
Plan §9.2 is the catalogue; each sprint file lists the keys it introduces. Option endpoints (`/form/*`) are allowed under the
screen's view permission. Suggested seed roles (data, editable): *Counter Sales*, *Showroom Manager*, *Purchase Officer*,
*Inventory Controller*, *Accountant*.

### 4.7 Settings (registered in the Configuration catalogue, per company)

| Key | Type | Default | Sprint file |
|---|---|---|---|
| `numbering.party.customer.format`, `numbering.party.supplier.format` | NumberingFormat | `C-{SEQ:5}`, `S-{SEQ:5}` | PartyMaster |
| `parties.code.mode` | Enum (`Auto`, `Manual`) | `Auto` | PartyMaster |
| `parties.gstin.required-for-registered` | Boolean | true | PartyMaster |
| `sales.kyc.threshold-amount` | Decimal | 200000 (client to confirm) | PartyMaster (KYC data), SalesInvoices (rule) |
| `numbering.purchase-bill.format` | NumberingFormat | `PB/{FY:yy-yy}/{SEQ:4}` | SupplierBills |
| `numbering.supplier-payment.format` | NumberingFormat | `PP/{FY:yy-yy}/{SEQ:4}` | SupplierPayments |
| `numbering.job-order.format` | NumberingFormat | `JO/{FY:yy-yy}/{SEQ:4}` | KarigarJobWork |
| `numbering.sales-order.format` | NumberingFormat | `SO/{FY:yy-yy}/{SEQ:4}` | SalesOrders |
| `numbering.sales-invoice.format` | NumberingFormat | `SI/{BRANCH}/{FY:yy-yy}/{SEQ:5}` | SalesInvoices |
| `numbering.design.format`, `numbering.tag.format` | NumberingFormat | `YOA-D-{SEQ:5}`, `{BRANCH}{SEQ:6}` | InventoryMasters, StockManagement |
| other Phase 4 settings | | plan §10 | per sprint file |

Legal thresholds (cash limit, KYC, HUID categories) are settings with documented defaults **to be confirmed by the client**
(P4-Q18) – never constants in code.

### 4.8 Sensitive data
GSTIN, PAN, KYC id numbers, bank details of parties and **cost / margin** of stock are masked in lists, exports and the audit
log (`••••1234`); full values only through audited reveal endpoints for holders of the reveal permission
(`parties.taxid.reveal`, `parties.kyc.view`, `inventory.cost.view`). Never written to logs.

### 4.9 Frontend
New top-level menus **Masters**, **Inventory**, **Purchasing**, **Sales** (menu seed in User Administration, both `routes.json`
copies, route config, icons from `@ant-design/icons`, help content per screen – enforced by `Check-FrontendRules.ps1`). Routes:
plan §12. The four client screens are built as **modals / drawers matching `docs/Customer/`** (title and ×, field layout,
item cards on the order, line grid with live summary on the invoice, *Cancel* / primary action bottom-right). Shared
`DataTable`, permission-driven actions, 409 handling, `userLabel` names, PDF through `createPdf` (`pdf-settings.json`).

### 4.10 Testing (CLAUDE.md, D12)
No unit tests. Each checkpoint adds its runtime suite (§2) with the sprint file's acceptance criteria, including outage tests.
Suites create their own `RT-…` companies, parties, items and rates and never change real data; they leave no extra System
Administrator holders. The exit criteria (§5) become `Phase4Exit.Tests.ps1`.

## 5. Phase 4 exit criteria → sprint file

| # | Exit criterion (plan §14) | Covered in | Test |
|---|---|---|---|
| X1 | Client invoice example prices to ₹1,83,664.66; inter-state gives IGST | SalesInvoices, TaxConfiguration | P4-EX-01 |
| X2 | Rate-fixed order uses the locked rate within the tolerance; unfixed uses the invoice-date rate | SalesOrders, BoardRates | P4-EX-02 |
| X3 | No double sale, HUID rule, COGS exactly once | StockManagement, SalesInvoices | P4-EX-03 |
| X4 | One journal per document under triple delivery; missing mapping → reprocessable exception | OperationalAccountingEvents | P4-EX-04 |
| X5 | Supplier payment settles two bills with early discount; over-allocation refused | SupplierPayments | P4-EX-05 |
| X6 | Stock = GL inventory; metal payable = GL; open items = control accounts | OperationalAccountingEvents, StockManagement | P4-EX-06 |
| X7 | Karigar metal balance arithmetic; fine-gold settlement with gain / loss | KarigarJobWork | P4-EX-07 |
| X8 | Booking advance adjusted on the invoice | SalesOrders, SalesInvoices | P4-EX-08 |
| X9 | Permissions, branch scope, masking on every new endpoint | every sprint file | P4-EX-09 |
| X10 | Posted documents and movements immutable even by direct SQL | every sprint file | P4-EX-10 |
| X11 | Migrated parties keep their ids; 2B / 3 suites still pass | PartyMaster | P4-EX-11 |

## 6. Decisions (**all proposed defaults accepted 2026-12-14**)

The full table with alternatives is in the plan §15. Summary and where each applies:

| # | Decision | Sprint file |
|---|---|---|
| P4-Q1 | Party service owns customers / suppliers / karigars; Engine parties become a projection with the same ids | PartyMaster |
| P4-Q2 | Services Party, Inventory, Purchasing (incl. job work), Sales | all |
| P4-Q3, Q4 | Board rates in Inventory; daily basis-purity entry, other karats derived unless entered; optional approval | BoardRates |
| P4-Q5 | Specific cost for tagged pieces; weighted average per fine gram for metal | StockManagement |
| P4-Q6 | Credit limit Warn (setting Warn / Block / Approve) | SalesInvoices |
| P4-Q7, Q8 | Fine-weight metal ledger per karigar; metal at karigar = inventory, metal owed = Metal payable at receipt-date rate, settlement gain / loss | KarigarJobWork |
| P4-Q9 | Rate lock covers estimated net weight + 10 % | SalesOrders |
| P4-Q10 | Order types Custom Order, Stock Reservation, Repair / Alteration | SalesOrders |
| P4-Q11 | Making charges per gram, category option fixed / % of metal | InventoryMasters, SalesInvoices |
| P4-Q12, Q13 | One invoice event with components and tenders; components mapped by default to one revenue account | SalesInvoices, OperationalAccountingEvents |
| P4-Q14 | Tax configuration in Accounting Configuration; category → HSN in Inventory | TaxConfiguration |
| P4-Q15 | No GST on advances for goods | SalesOrders, TaxConfiguration |
| P4-Q16 | One walk-in customer per branch | PartyMaster |
| P4-Q17 | HUID required for configured categories, unique per company | StockManagement |
| P4-Q18, Q19 | KYC / cash limits as settings; over-limit refused and audited | PartyMaster, SalesInvoices, SupplierPayments |
| P4-Q20 | Old-gold exchange as optional C14 | OldGoldExchange |
| P4-Q21 | Tag no. = Code 128 barcode, PDF labels, keyboard-wedge scanners | StockManagement |
| P4-Q22 | No PO / GRN in Phase 4; the supplier bill is the receipt | SupplierBills |
| P4-Q23 | Number formats §4.7 | per sprint file |
| P4-Q24 | Ports and databases §3 | all |
| P4-Q25 | No browser checklist; runtime suites + exit suite | all |
| P4-Q26 | Sprint files first (sprint by sprint), database design, code on the user's go-ahead | §2 |

**To confirm with the client's accountant before the named checkpoint** (data / settings, no redesign): Q8 before C7,
Q13 and Q15 before C9, Q18 default values before C9, the seeded GST rates before C2 is closed.

## 7. Change log and deviations

| Date | Change | Reason |
|---|---|---|
| 2026-12-14 | P4-Q1..Q26 accepted as proposed; overview and Sprint 17 files written | User approval |
| 2026-12-14 | Refinements R1–R3 (plan §19): `PartySnapshotV1` for the Engine projection; `tax_registrations` in Accounting Configuration instead of organisation fields; control accounts move with the party | Found while writing the Sprint 17 files |
| 2026-12-14 | New numbering token `{FY:yy-yy}`; number-format code moves to BuildingBlocks (§4.1) | Client number `PB/26-27/0076`; four new services need the same formatter |
| 2026-12-18 | Sprint 18 files `InventoryMasters.md`, `BoardRates.md` written with the C3 task plan (awaiting G1-C3). Proposed deviations: **IM-D1** HUID rule as a per-category flag instead of the setting `inventory.huid.required-categories` (§4.7); **IM-D2** no account role on item categories (the category is the mapping dimension); route `/inventory/metals` added to plan §12 | Simpler, typed configuration; plan §8.2 already makes the category a mapping dimension |
| 2026-12-18 | Sprint 18 file `StockManagement.md` written with the C4 task plan (awaiting G1-C4). Proposed deviations: **SM-D1** piece statuses add `InTransit` and `WrittenOff`, no `Returned` (a returned piece is `InStock` again); **SM-D2** accounting events may carry **item-category component lines** (new mapping condition, plan §8.2 "item category" dimension realised per line); **SM-D3** adjustments and melts always go through Workflow (no rule → approved automatically) instead of a fixed threshold; settings added to §4.7: `numbering.stock-receipt|stock-tagging|stock-transfer|stock-adjustment|melt|stock-count.format`, `numbering.lot.format`, `inventory.reservation.minutes`, `inventory.melt.gain-tolerance-grams` | One adjustment or melt touches several categories; thresholds are data (Workflow rules) |
| 2026-12-18 | C4 built (awaiting G3-C4): SM-D1 / SM-D2 as approved; as-built points AB-1..AB-18 in `StockManagement.md` (REST under `/api/v1/inventory/stock/…`, `stock/form/units`, piece drawer instead of a `/inventory/pieces/:tag` route, drafts validate every referenced record, one journal line per item category) | Built in C4 |
| 2026-12-19 | G3-C4 approved. Sprint 19 file `SupplierBills.md` written with the C5 task plan (awaiting G1-C5). Proposed deviations: **SB-D1** purchase returns move to C6 as in plan §13 (the C5 row above lists them); **SB-D2** the accounting event is the new code `PURCHASE_BILL_POSTED` v1 instead of "v2" (the catalogue keeps one version per code, rules are per code); **SB-D3** components `MetalValue` / `JewelleryValue` / `StoneValue` / `ServiceCharges` with item-category lines instead of `JobWorkCharges` / `OtherExpense`; **SB-D4** Purchasing keeps no party projection in C5 (`PartyLookup` at save and posting) | `Phase4_C5_Task_Plan.md` Y2, Y3, Y4, Y16 |
| 2026-12-19 | C5 built (awaiting G3-C5): SB-D1..D4 as approved; as-built points AB-1..AB-11 in `SupplierBills.md` (REST under `/api/v1/purchasing/…`, metal lots valued in the average pool, sourced Receipts, Document owner routing by prefix, approval-time refusals turn the bill Rejected) | Built in C5 |
| 2026-12-19 | G3-C5 approved. Sprint 19 file `SupplierPayments.md` and `SupplierBills.md` §2 (purchase returns) written with the C6 task plan (awaiting G1-C6). Proposed: **C6 split into C6a** (supplier payments, Engine allocation by document ref, `OpenItems` / `BankAccountLookup` gRPC, `SUPPLIER_PAYMENT_MADE`) **and C6b** (purchase returns, Inventory `PurchaseReturn` document, `PURCHASE_RETURN_POSTED` with stock value and price variance); **SP-D1** payment components `Paid` / `EarlyDiscount` instead of the plan's `Amount` / `EarlyDiscount`; **SP-D2** the debit note mirrors the bill components plus `PriceVarianceDebit` / `PriceVarianceCredit` and credits inventory at Inventory's value; **SP-D3** returns in `SupplierBills.md` §2, not a separate file | Awaiting G1-C6 |
| 2026-12-20 | G1-C6 approved; C6a built (awaiting G3-C6a): SP-D1 as approved; as-built points AB-1..AB-10 in `SupplierPayments.md` (extra payment form endpoints, one `open_items.proto` with `OpenItems` and `BankAccountLookup`, the Engine sets the `Exact` allocation mode, `purchase_bill_sequences` renamed `document_sequences`, leftover settled on the party lines in line order, cash-limit checks at save / submit / post with a refusal audit); test-only fixes ID-16 (log scan in bounded chunks) and RB-15 (start time taken before the companies are made overdue). C6b (purchase returns, SP-D2 / SP-D3) not started | Built in C6a; plan §19 |
| 2026-12-20 | G3-C6a approved; C6b built (awaiting G3-C6b): purchase returns / debit notes (SP-D2, SP-D3 as approved), Inventory `PurchaseReturn` document, `PURCHASE_RETURN_POSTED`, F-C5-3 (jewellery lot weight = gross − stone), return screens and the bill view's returns panel; as-built AB-C6b-1..12 in `SupplierBills.md`. Fixes found by the runs: Inventory piece status column 15 → 20 characters (`ReturnedToSupplier`), UserAdmin placeholder permission `purchasing.return.view`, row locks in Purchasing's answer consumers (a C5 race between the stock and accounting answers of one bill) | Built in C6b; plan §19 |
| 2026-12-20 | G3-C6b approved (C6 closed). Sprint 20 file `KarigarJobWork.md` and `Phase4_Database_Design.md` §16–§17 written with the C7 task plan (awaiting G1-C7). Proposed: **C7 split into C7a** (job orders, metal issue / return, job-work receipt, karigar metal ledger, `JOBWORK_METAL_ISSUED`, `JOBWORK_METAL_RECEIVED`) **and C7b** (fine-gold settlement, `METAL_SETTLEMENT_POSTED`, *Fine gold weight* on the payment modal); **KJ-D1** melting / metal loss already built in C4 (plan §13 lists them under C7); **KJ-D2** new event `JOBWORK_METAL_ISSUED` published by Purchasing with Inventory's values instead of Inventory's `STOCK_TRANSFERRED_BETWEEN_ROLES`; **KJ-D3** `JOBWORK_METAL_RECEIVED` carries the whole receipt (piece value, consumed metal, owed metal, accrued job-work charges cleared by the supplier bill) instead of only Dr Inventory / Cr Metal payable; **KJ-D4** no `MetalPayable` account role – fixed-account mapping rules; **KJ-D5** karigar metal ledger per branch; **KJ-D6** over-settlement and the Party screen's metal balance deferred (C12); settings added: `numbering.metal-issue|metal-return|job-receipt|metal-settlement.format`, Inventory `numbering.stock-karigar-issue|stock-karigar-return|stock-karigar-receipt|stock-metal-settlement.format`. P4-Q8 accountant confirmation due before G3-C7b | `Phase4_C7_Task_Plan.md` J1–J26 |
| 2026-12-20 | G1-C7 approved (J1–J26, E-C7-1..11 as proposed); C7a built (awaiting G3-C7a): job orders, metal issue / return, job-work receipts, karigar metal ledger and balances in Purchasing; Inventory karigar stock documents (`KarigarIssue` / `KarigarReturn` / `KarigarReceipt`, karigar locations `K-{code}` on demand); catalogue events `JOBWORK_METAL_ISSUED` / `JOBWORK_METAL_RECEIVED` (11 definitions); screens *Job work* and *Karigar metal*. As-built AB-C7a-1..9 and fixes F-C7a-1..2 in `KarigarJobWork.md`. C7b (fine-gold settlement) not started; P4-Q8 accountant confirmation due before G3-C7b |
| 2026-12-20 | G3-C7a approved; C7b (fine-gold settlement) started |
| 2026-12-20 | C7b built (awaiting G3-C7b): fine-gold settlement in Purchasing (`metal_settlements` / `metal_settlement_lines`, Workflow type `purchasing.metal-settlement`, `MS/{FY:yy-yy}/{SEQ:4}`, payable relieved at the owed value, re-check at submit and at the approval answer, *Retry stock*); Inventory `MetalSettlement` document (`MST/…`, movement `SettlementIssue`); catalogue `METAL_SETTLEMENT_POSTED` (12 definitions); payment modal *Money / Fine gold weight* switch, owed-metal tag on karigars, *Karigar metal → Settlements* tab; as-built AB-C7b-1..8 in `KarigarJobWork.md`. P4-Q8 accountant confirmation still open (approved in the next row) |
| 2026-12-20 | P4-Q8 approved: GL treatment of karigar metal as proposed (J5, J10, J13, J15, J17); R-C7a-c closed. G3-C7b still awaited |
| 2026-12-20 | G3-C7b approved (C7 closed). C8 (Sprint 21 – sales orders and price engine) task plan being written |
| 2026-12-20 | C8 planning written: `SalesOrders.md` (new), `Phase4_Database_Design.md` §18–§19, `Phase4_C8_Task_Plan.md` (L1–L28, E-C8-1..12; C8a / C8b). Awaiting G1-C8 |
| 2026-12-20 | G1-C8 approved; C8a (Sales service, price engine, custom and repair orders, rate locks, design photos) in development |
| 2026-12-20 | C8a code complete (683 tests, 680 passed; RB-10..RB-12 R-C4-a timing, 16/16 on rerun; SalesOrders 8/8). Awaiting G3-C8a |
| 2026-12-20 | G3-C8a approved (AB-C8a-1..7 as built; AB-C8a-2 / AB-C8a-4 open to change); C8b (advances, stock reservation, cancellation split, job-order link) in development |
| 2026-12-23 | C8b code complete (689 tests, 685 passed; JR-02 permission count 41 → 42 updated, 12/12 on rerun; RB-10..RB-12 R-C4-a timing, 12/12 on rerun; SalesOrders 13/13, AutoPosting 17/17). Awaiting G3-C8b |
| 2026-12-23 | G3-C8b approved (C8 closed). C9 planning written: `SalesInvoices.md` (new), `Phase4_Database_Design.md` §20–§21, `Phase4_C9_Task_Plan.md` (M1–M32, E-C9-1..12; C9a / C9b). Awaiting G1-C9 |
| 2026-12-23 | G1-C9 approved; C9a code complete (701 tests, 698 passed; RB-10..RB-12 R-C4-a timing, 16/16 on rerun; SalesInvoices 10/10, AutoPosting 19/19, Stock 17/17). As-built AB-C9a-1..13. Awaiting G3-C9a |
| 2026-12-23 | G3-C9a approved (AB-C9a-1..13 as built; AB-C9a-13 fixed in C9b); C9b (order invoicing, advance adjustment, credit) in development |
| 2026-12-23 | C9b code complete (706 tests, 703 passed; RB-10..RB-12 R-C4-a timing, 16/16 on rerun; SalesInvoices 15/15, SalesOrders 13/13, AutoPosting 19/19). As-built AB-C9b-1..13; AB-C9a-13 fixed. Awaiting G3-C9b |
| 2026-12-24 | R-C4-a fixed (Development test hold of the Reporting rebuild pause; RB-02, RB-10..RB-13, FR-26); full suite 706/706. Awaiting G3-C9b |
| 2026-12-24 | G3-C9b approved (AB-C9b-1..13 and the R-C4-a fix accepted; C9 closed). C10 planning written |
| 2026-12-24 | C10 planning written: `SalesReturnsAndReceipts.md` (new), `Phase4_Database_Design.md` §22–§23, `Phase4_C10_Task_Plan.md` (N1–N34, E-C10-1..12; C10a / C10b). Awaiting G1-C10 |
| 2026-12-24 | G1-C10 approved; C10a (customer receipts, refunds, credit limit, KYC, cash limit) in development |
| 2026-12-24 | C10a code complete (720 tests, 720 passed; CustomerReceipts 12/12, AutoPosting 21/21 with AP-19 / AP-20, SalesInvoices 15/15). As-built AB-C10a-1..17. Awaiting G3-C10a |
| 2026-12-24 | G3-C10a approved (AB-C10a-1..17 accepted); C10b (sales returns / credit notes, stock return, COGS reversal) in development |
| 2026-12-24 | C10b code complete (733 tests, 733 passed; SalesReturns 11/11, AutoPosting 23/23 with AP-21 / AP-22, SalesOrders 13/13 after the SO-00 table list update). As-built AB-C10b-1..15. Awaiting G3-C10b |
| 2026-12-24 | Final G3-C10b verification: coverage of SalesOrders / SalesInvoices not weakened (no assertion removed); SR-11 (repair and stock-reservation returns), SR-12 (return window) and SR-13 (gapless CN numbers under concurrency, rollback, dead letter and replay, duplicate refused) added (AB-C10b-16); remaining gaps TC-C10b-1..7 in `Phase4_Test_Coverage_Plan.md`. 736 tests, 736 passed with outage tests; Release / Debug clean; frontend checks clean. Awaiting G3-C10b |
| 2026-12-24 | G3-C10b coverage gaps closed (AB-C10b-17): return dated on the posting day, with the window and period checked again (SR-R1 updated); Development-only seam `Sales:Testing:ClockOffsetDays`; SR-14..SR-19 added (SalesReturns 20/20); TC-C10b-1..6 closed, TC-C10b-7 browser checklist ready but not executed. 742 tests, 742 passed with outage tests; Release / Debug clean; frontend checks clean. Awaiting G3-C10b |
| 2026-12-24 | G3-C10b approved (AB-C10b-1..17 accepted; C10 closed; TC-C10b-7 manual browser run stays open in `Phase4_Test_Coverage_Plan.md`) |
| 2026-12-24 | C11 planning written: `OperationalAccountingEvents.md` (new), `Phase4_Database_Design.md` §24–§25, `Phase4_C11_Task_Plan.md` (O1–O32, E-C11-1..12; C11a mapping set / C11b operational reconciliation). Proposed: **OE-D1** reconciliation hosted in Reporting instead of the Engine job (O14); **OE-D2** dashboard tiles move to C12 (O25); **OE-D3** no new accounting events or account roles (O3, O5). Awaiting G1-C11 |
| 2026-12-24 | G1-C11 approved (O1–O32, E-C11-1..12, OE-D1..D3 as proposed); C11a (mapping-set templates, "Jewellery retail (Ind AS)") in development |
| 2026-12-25 | C11a code complete: mapping-set template "Jewellery retail (Ind AS)" v1 (25 accounts, 14 new; 100 rules over 17 events – 101 in the plan corrected), preview / apply / history, permission `accounts.event.apply-template`, append-only application record, *Apply mapping set* dialog. As-built AB-1..AB-9; closed-suite changes AC-02 (21 keys) and EventMapping (5 event keys). 748 tests, 748 passed with outage tests (Phase4Recon RC-00..RC-05 new); Release / Debug clean; frontend checks clean. Awaiting G3-C11a |
| 2026-12-25 | G3-C11a approved. C11b code complete: operational accounting reconciliation in Reporting (checks D / S / M / O / K / J, manual and scheduled runs, differences drawer, *Operational reconciliation* page), source snapshot RPCs on Sales / Purchasing / Inventory, `ListTargets` and ledger-feed `journal_reversed`, permissions `reports.reconciliation.run` / `.view`. As-built AB-C11b-1..18; closed-suite changes InventoryTestKit (23 keys), ReportingProjections key list and RP-07; harness PendingAge 5 → 30 s. 761 tests, 761 passed with outage tests (Phase4Recon 19/19); Release / Debug clean; frontend checks clean. Awaiting G3-C11b |
| 2026-12-25 | G3-C11b approved; C11 complete (O9 open) |
| 2026-12-25 | C12 planning written: `OperationalReports.md` (new), `Phase4_Database_Design.md` §26–§27, `Phase4_C12_Task_Plan.md` (R1–R36, E-C12-1..14; C12a document projections and registers, GST summary, order book / C12b stock, karigar, board-rate reports and dashboard tiles). Proposed: **OPR-D1** snapshot events + service-only feeds as the projection source (R3, R4); **OPR-D2** no GSTIN / PAN / mobile in Reporting (R11); **OPR-D3** projection reconciliation in the Phase 3 reconciliation (R24). Awaiting G1-C12 |
| 2026-12-25 | G1-C12 approved (R1–R36, E-C12-1..14, OPR-D1..D3 as proposed); C12a (document projections, registers, GST summary, order book) in development |
| 2026-12-25 | C12a code complete: snapshot events and the shared `ReportingFeed` on Sales / Purchasing, Reporting operational projections (load, rebuild, reconciliation kinds), sales register, purchase register, GST summary, order book, status card and four screens; Sales `InvoicePlaceOfSupply` (R22). Closed-suite change RP-01 (nine keys). 772 tests with outage tests, 771 passed (RP-01 test-edit mistake, fixed; re-run 15/15); OperationalReports 11/11; Release / Debug clean; frontend checks clean. Awaiting G3-C12a |
| 2026-12-25 | G3-C12a approved. C12b code complete: stock-movement, karigar-metal, board-rate and Inventory reference projections fed by Inventory / Purchasing events and the `ReportingFeed` kinds; stock summary, stock ledger, karigar metal balances, board-rate history; dashboard *Operations* tiles; reconciliation kinds `OperationalStock`, `KarigarMetal`, `BoardRate`. Closed-suite changes RP-01, DB-05, InventoryTestKit (24 keys), OR-01 set-up. Full suite with outage tests 784 tests: 782 passed, 2 failed (OR-11, OR-15 – test mistakes: Inventory movement-type names, a re-read race; fixed), then OperationalReports re-run 23/23 with outage tests; Release / Debug non-incremental 0 / 0; frontend checks clean (tsc, lint, Check-FrontendRules 0 violations, build). Awaiting G3-C12b |
| 2026-12-25 | G3-C12b approved – C12 closed. C13 planning written: `Phase4_C13_Task_Plan.md` (Z1–Z18, E-C13-1..6) – exit suite `Phase4Exit.Tests.ps1` P4-EX-00..11, `Phase4_Operational_Services.md`, `Local_Development_Setup.md` consolidation, close-out; awaiting G1-C13 |
| 2026-12-26 | G1-C13 approved. **C13 code complete – awaiting G3-C13 (Phase 4 exit).** `Phase4Exit.Tests.ps1` P4-EX-00..11 12/12 (X1–X11); Phase 3 `ReconciliationRunner` fix (E-C13-3) with OR-18 in `OperationalReports`; `Phase4_Operational_Services.md` (new); `Local_Development_Setup.md` consolidated; complete suite 797/797 with outage tests; builds 0/0. Deviations D-C13-1..6 in plan §19; `parties/migration/mode` exception and C14 for decision at G3-C13 |
| 2026-12-26 | Bug fixes after C13 (still awaiting G3-C13): operational reconciliation runner ends unexpected failures as Failed; outbox discards the messages of a failed commit; Engine post/reverse duplicate-request race closed. New RC-17 in `Phase4Recon`. Builds 0/0; complete suite 798/798. |
| 2026-12-26 | **G3-C13 approved – Phase 4 exit criteria met.** `parties/migration/mode` exception accepted; P4-Q20 = include → **C14** (old-gold exchange with job work). `OldGoldExchange.md` and `Phase4_C14_Task_Plan.md` written – awaiting G1-C14. |
| 2026-12-26 | G1-C14 approved. **C14a code complete – awaiting G3-C14a.** Old-gold receipt (Draft → Post → Workflow → Posted, gapless `OG/`), Inventory lot `OldGoldReceipt` (Average pool, `OGS/`), `OLD_GOLD_RECEIVED` journal via the Engine, customer metal ledger and balances; template v2 (28 accounts, 108 rules, 19 events); screen `/sales/old-gold` (Receipts, Metal balances, purchase voucher). `OldGold` OG-00..08 9/9; complete suite 782/807 in run 1 – the 25 failures were closed-suite expectations C14a changed (EM-01, SO-00, P4-EX-00 + cascades), fixed and re-run 34/34 → 807/807. Deviations D-C14a-1..8, risk R-C14a-a (`Phase4_C14_Task_Plan.md` §10). C14b open |
| 2026-12-26 | **G3-C14a on hold** (closed-suite value changes accepted in principle). Follow-up: SO-03 waits for the job-order answer (SalesOrders 10/10 runs 13/13); new tests OG-09 branch scope, OG-10 cash payout limit across branches, OG-11 average cost with stock = GL, PE-12 duplicate post / reverse forced into the race window (fails without C13 fix 3, both paths proven); worked example `Phase4_C14a_AverageCost_Example.md` for the accountant. Complete suite **811/811** with outage tests in one run. Not committed; C14b not started |
| 2026-12-26 | **G3-C14a approved.** Old-gold receipts (C14a) accepted with the follow-up (811/811). The accountant's confirmation of the average-cost example (`Phase4_C14a_AverageCost_Example.md`) is still open. C14b (old gold on the invoice, balance return in cash / bank / gold, reconciliation check C) next, on the user's go-ahead |
| 2026-12-27 | **C14b code complete – awaiting G3-C14b (Phase 4 close).** Old gold as an invoice tender (template v3, 112 rules), balance returns `OGR/…` in Cash / Bank / Gold with Inventory `CMI/…` and `OLD_GOLD_BALANCE_RETURNED`, Reporting check C; `OldGold` OG-12..OG-18 (19/19 with outage tests); closed suites OG-00, SO-00, Phase4Recon (v3 counts, RC-12, new RC-08b), Phase4Exit (P4-EX-00, X6). Builds 0/0, frontend clean; complete suite **819/819** with outage tests in one run (run 1 805/819: test expectations only). Deviations D-C14b-1, AB-C14b-1..12. Not committed |
| 2026-12-27 | **G3-C14b accepted in principle**; follow-up items 1-5: check S includes the old-gold stock slots, check C difference `CustomerMetalMapping` (never Matched without its mapping), tests RC-08c, RC-08d, OG-19, OG-20, OG-18 (K source), CR-08 (cross-branch). Complete suite **766/766** without outage tests (user's instruction); affected suites with outage tests 23/23, 12/12, 21/21. AB-C14b-13..17. Not committed |
| 2026-12-27 | **G3-C14b approved – Phase 4 closed.** Open for decision: sales-return cash refund to a walk-in without a mobile (bounded by the invoice's cash, not refused); accountant's confirmation of the average-cost example. Not committed |
| 2026-12-27 | Check C fix (awaiting approval): *Not applicable* instead of Drift for a company that does not use old gold; Sales `has_activity`, Reporting migration `OperationalCustomerMetalNotApplicable`; Phase4Recon 25/25 (RC-08d changed, RC-08e, RC-18), OperationalReports 25/25 with outage tests; complete suite not run (user's instruction). AB-C14b-18. Not committed |

### Existing code affected (changed during Phase 4, after approval and with an execution task plan)
- **Accounting Engine:** parties become a projection (`PartySnapshotV1` consumer, write endpoints 410, events no longer published
  by the Engine); `OpenItems.ListForParty` gRPC; allocation by document ref in event postings; tender settlement in one journal.
- **Accounting Configuration:** tax tables and `TaxService`; new event definitions, components, dimensions and account roles;
  seed mapping set.
- **Configuration:** numbering settings for the new documents; `{FY:yy-yy}` accepted by the `NumberingFormat` validator.
- **BuildingBlocks:** shared number formatter (moved from the Engine, behaviour unchanged for existing formats).
- **Reporting:** party projection keeps its contracts (new publisher); operational projections (C12).
- **Workflow:** `Workflow:TransactionTypes` gains the Phase 4 document types (configuration only).
- **Identity:** service clients `nexora-party`, `nexora-inventory`, `nexora-purchasing`, `nexora-sales` (configuration).
- **App:** `/accounts/parties` moves to *Masters*; new menus, routes, screens, help, PDF layouts.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Do not start a checkpoint until its sprint file is approved (P4-Q26)
- Apply the shared conventions in §4 and the earlier overviews' §4 in every Phase 4 sprint file; record any deviation in §7
- Never hardcode accounts, mappings, tax rates, board rates, legal thresholds, approval levels or number formats in business logic (BaseWorkflow §10.4–10.5)
- Operational services never write GL; only the Accounting Engine posts, from accounting events
