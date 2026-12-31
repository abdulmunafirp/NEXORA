# Phase 4 – Checkpoint C8 Execution Task Plan: Sales Service, Price Engine and Sales Orders

| Item | Value |
|---|---|
| Checkpoint | Phase 4, Sprint 21, **C8** – sub-checkpoints **C8a** (Sales service, price engine + preview, sales orders, rate lock, design photos, *New order* screen) and **C8b** (booking advances, job order to Purchasing, stock reservation orders, cancellation with refund / forfeit), L1 |
| Status | **G1-C8 approved 2026-12-20** (user: "G1-C8 Approved. start C8a Development"; all recommendations L1–L28 and E-C8-1..12). Gates: **G1-C8** (this plan with decisions L1–L28 and cross-service changes E-C8-1..12 in §3.2 / §7, **and** the sprint file `SalesOrders.md` and `Phase4_Database_Design.md` §18–§19 written with it) → C8a implementation → **G3-C8a** → C8b implementation → **G3-C8b** |
| Specification | `docs/sprints/SalesOrders.md` (new), `Phase4_Database_Design.md` §18–§19, plan §7.1 / §7.2 / §7.5 / §8.2 / §9, `KarigarJobWork.md` §1.2 (job orders), `BoardRates.md`, `StockManagement.md` (reservations), `AccountingEventMapping.md`, `DocumentManagement.md` |
| Depends on | C1 (Party, walk-in customer, `PartyLookup`), C2 (`TaxService.Resolve`), C3 (categories with pricing defaults, purities, `RateService` get / lock), C4 (pieces, tags, reservations), C6 (Engine allocation by document ref, `BankAccountLookup`), C7 (job orders; G3-C7b approved 2026-12-20); Workflow (2A); accounting events and open items (2B); Document service (3) |
| Scope | **C8a:** new **Sales** service (skeleton, wiring, client `nexora-sales`); price engine and `POST /sales/price/preview` (SI-CALC-01); sales orders of type Custom / Repair (drafts, estimate, category defaults, pricing override, confirmation, `SO/…` numbering, rate lock with tolerance, schedule edit, *Mark ready*); design photos (Document service, owner = order line); *Sales → Orders* with the client's *New order* drawer. **C8b:** booking advances (`AR/…`, `CUSTOMER_ADVANCE_RECEIVED`), job order in Purchasing from a confirmed Custom order and its status back to the order, Stock Reservation orders (Inventory reservations), cancellation with refund / forfeit through Workflow (`SALES_ORDER_CANCELLED`). **Not in C8:** invoices and invoicing of orders, use of the lock on the invoice, discounts, rate override, order / advance print (C9); KYC and cash limits (C10); order book and dashboard tile (C12); repair orders sent to a karigar (L4); Docker / IIS wiring (L28) |
| Closes | **R-C3-c** (first real caller of `RateService.LockRate`) |
| Author | admin@nexroa.com · © 2026 NEXORA |

---

## 0. Starting point (verified 2026-12-20, read-only)

| # | Fact | Consequence |
|---|---|---|
| F1 | No Sales code or wiring: `Api/src/Services` has no `Sales`; `Nexora.slnx`, `tools/local-dev/*`, gateway `ocelot*.json`, Identity `ServiceTokens:Clients` and the runner have no `sales` entry | Service built from the Purchasing layout; wiring as E-C5-9; one user action (database, secret) |
| F2 | `RateService.LockRate(organization, purity, at, owner_type, owner_id)` exists: service token with `inventory.rate.lock` only, **idempotent per owner and purity**, `FailedPrecondition rate.missing` when no rate is in force; `GetLock`; **no release** | Lock per purity at confirmation (L6); a cancelled order's lock stays as history (L8) |
| F3 | `StockService.Reserve / Release` (service key `inventory.stock.reserve`), `ReserveRequest.expires = false` = "until released (orders)"; owner type is free text | Stock Reservation orders need no Inventory change (L25) |
| F4 | `CategoryLookup.GetCategories` returns kind, metal, purity, `making_basis`, `making_value`, `wastage_percent`, `hallmark_charge`, `huid_required`, `hsn_code`, `tax_code_id`; `GetPurities` | Line defaults and price-engine inputs without a new RPC |
| F5 | `TaxService.Resolve`: direction, seller unit, document date, counterparty state code (empty = own state) and registration type, lines (tax code or HSN, taxable amount) → components per tax group with rounding and `rate_version_id` | Price engine sends one tax line per order line, direction `Outward` (first Outward caller) |
| F6 | `PartyLookup` returns `is_walk_in`, `walk_in_unit_id`, `credit_limit`, `has_verified_kyc`, state, registration type, GSTIN, supplier type | Customer and karigar rules at save (SO-R1, SO-R4); credit / KYC stay for C10 |
| F7 | `CUSTOMER_ADVANCE_RECEIVED` v1 is in the catalogue and the Engine (`CustomerAdvanceReceivedV1(Document, Amount)`, `CustomerAdvanceReceivedHandler`) but has **no publisher**; the Engine makes the customer credit of an Auto journal an **Advance** open item whose reference is the event's **document number** (`OpenItemWriter.Kind`, `AutoPostingPipeline`) | Sales publishes it unchanged; the advance's own number becomes the open-item reference (L17) |
| F8 | Engine event allocations by document reference (C6 Z4, `EventAllocations`): exact or "as far as open", targets locked in id order | Cancellation closes the advance open items in its own journal (L24) – no Engine allocation change |
| F9 | Engine `BankAccountLookup` / `OpenItems` gRPC accept service clients with **`accounts.payables.lookup` only** (`PayablesLookupGrpcService`) | A receivables key for Sales (L19, E-C8-3) |
| F10 | Document service routes owner checks by owner-type prefix (`Documents:OwnerServices`, C5 Y15): `accounts.`, `purchasing.` | Prefix `sales.` → Sales `DocumentOwner` gRPC (E-C8-5) |
| F11 | Purchasing `JobOrder`: `Draft` → `Confirm(number)` → `Open` → `Complete`; `Cancel` from `Draft` / `Open` without receipts; no sales-order columns (C7 J3) | Link columns by a Purchasing migration in C8b (E-C8-4) |
| F12 | Catalogue holds 12 event definitions (EM-01 expects 12) | 13 after C8b |
| F13 | Workflow refuses transaction types not in `Workflow:TransactionTypes` | `sales.order.cancel` added in C8b (E-C8-8) |

## 1. Deliverables

1. **Sales service** (`Api/src/Services/Sales`, 4 projects): migration `Initial` (database design §18), organisation projection, catalogues (permission
   keys, settings), health, OpenAPI, gRPC clients (Party, Accounting Configuration, Inventory, Accounting Engine, User Administration,
   Configuration) with deadlines, gRPC server `DocumentOwner` (owner type `sales.order-line`).
2. **Price engine** (pure domain) and `POST /api/v1/sales/price/preview` (`SalesOrders.md` §1).
3. **Sales orders** (`SalesOrders.md` §2): drafts, estimate, validation, confirmation (rate locks, numbering), schedule edit, *Mark ready*, lists,
   export, option endpoints, design photo owner checks (C8a); advances, job-order link, Stock Reservation, cancellation (C8b).
4. **Accounting**: `CUSTOMER_ADVANCE_RECEIVED` from Sales; catalogue entry and Engine handler `SALES_ORDER_CANCELLED` v1 (C8b).
5. **Purchasing**: Draft job orders from sales orders, answers and status events (C8b).
6. **App**: *Sales* menu, *Orders* page, *New order* drawer (client screen), detail drawer, help, both `routes.json`.
7. **Tests**: `SalesOrders.Tests.ps1` SO-00..SO-12, AP-16, closed-suite updates; GrpcProbe command `sales`.
8. **Docs**: as-built notes, overview change log, `Local_Development_Setup.md` (service, port, database, secret), plan §19.

## 2. Design

### 2.1 Service layers (Sales)

| Layer | Content |
|---|---|
| Domain | `PriceEngine` (pure: lines → components, taxable; tax amounts supplied by the caller), `SalesOrder` (status machine §2.2 of the sprint file), `SalesOrderLine` (stable id), `SalesOrderRateLock`, `SalesOrderAdvance` (C8b), error codes `sales.*` |
| Application | Commands create / update / cancel draft / confirm / schedule / ready (C8a), advance / retry-job-order / cancel confirmed (C8b); `PricePreview` (catalogue → rates → engine → tax); `OrderConfirmation` (remote checks, then one transaction: re-check → locks recorded → number → snapshot → outbox); answer handlers (approval, accounting, Purchasing); queries (list, detail, export, options); validators; ports `IPartyDirectory`, `ITaxResolver`, `IFinancialYears`, `IInventoryCatalogue` (categories, purities, rates, locks, pieces, reservations), `IBankAccounts`, `IOrderRepository`, `IDocumentSequences` |
| Infrastructure | EF mappings (§18), repositories, sequence allocator by raw SQL `FOR UPDATE`, guard-trigger migration, gRPC clients with the service token, Wolverine routing, outbox / inbox |
| Api | `SalesOrdersController`, `SalesPriceController`, `SalesFormController`, `DocumentOwnerGrpcService` |

### 2.2 Preview and estimate

`PricePreview` loads the categories and purities (Inventory), the rates of the pricing date per purity (`RateService.GetRate`) – or the order's
locks when an order id is given – runs `PriceEngine`, then `TaxService.Resolve` (Outward; customer state / registration type, or own state)
and adds the tax per line and in total. Order saves call the same service, so **the stored estimate always equals the preview** (SO-02).
Pricing defaults are copied at save (`default_making_value`, `default_wastage_percent`) so an override is visible and audited (L13).

### 2.3 Confirmation (C8a, C8b additions)

1. Load the draft with a row lock released before remote calls; check `xmin`.
2. Remote checks outside the transaction: customer and karigar (`PartyLookup`), period (`PeriodService`), catalogue, rates; Rate-Fixed →
   `LockRate` per distinct purity at the confirmation time (idempotent per owner – a retried confirmation gets the same locks); Stock
   Reservation (C8b) → `Reserve` (no expiry, idempotent per owner).
3. One transaction: reload with `FOR UPDATE`, re-check status, record locks with locked net weight (P4-Q9), re-estimate at the locked rates,
   number from `document_sequences`, customer snapshot, status `Confirmed`, audit, outbox (`SalesOrderConfirmedV1`, first advance – C8b).
4. Failure after a lock / reservation: nothing numbered; the lock stays (history, F2); a reservation of a never-confirmed order is released
   by the next save / cancel of the draft (C8b).

### 2.4 Advances and cancellation (C8b)

- Advance: one transaction – number `AR/…`, row in `sales_order_advances`, `advance_held` += amount, `sales_accounting_events` row, outbox
  `CustomerAdvanceReceivedV1` (document type `SalesAdvance`, number = AR number, party = customer, bank account, payment method = mode).
  Answers `AccountingPostingCompletedV1 / FailedV1` update the advance (owner by `SourceEventId`).
- Cancellation with advance: `CancelPending` + `ApprovalRequestedV1` type `sales.order.cancel` (amount = advance held). Approved →
  `Cancelled`, `advance_held` = 0, reservations released, outbox `SalesOrderCancelledV1` and `SalesOrderCancellationAccountingPostedV1`
  (components `AdvanceRefunded` / `AdvanceForfeited`, allocations = each AR number with its amount, exact). Rejected → previous status.

### 2.5 Job order link (C8b)

Purchasing consumer `SalesOrderConfirmedHandler`: idempotent by `ux_job_orders_sales_order`; karigar re-checked (`JobWorker`); lines from the
event, karigar terms from the categories; Draft job order (`SYSTEM` actor, note *"For SO/…"*); outbox `SalesJobOrderCreatedV1` or
`SalesJobOrderRefusedV1`. Confirm / complete / cancel of a linked job order publishes `JobOrderStatusChangedV1`. Sales consumers lock the order
row and apply the status only forwards (`Created` < `Open` < `Completed`), so redelivered or out-of-order answers do not move it back.
`SalesOrderCancelledV1` → cancel when allowed, else answer with the message (SalesOrders.md §3).

### 2.6 Permissions and gRPC

| Key | Use |
|---|---|
| `sales.order.view|create|edit|confirm|cancel|export` | plan §9.2 |
| `sales.order.override-pricing` | making / wastage different from the category default |
| `sales.order.advance` (new, L26) | receive a booking advance |

Client `nexora-sales` (service token): `parties.party.lookup`, `accounts.tax.resolve`, `accounts.year.view`, `admin.organization.view`,
`config.setting.view`, `inventory.master.view`, `inventory.rate.view`, `inventory.rate.lock`, `inventory.stock.view` (C8a);
`inventory.stock.reserve`, `accounts.receivables.lookup` (C8b). The `DocumentOwner` server accepts the Document service's client only and
checks the forwarded user's `sales.order.view` / `sales.order.edit` and branch.

### 2.7 Frontend

`App/src/domains/sales/*`: models, services, `OrdersPage` (list with `useTable`-style hook, filters, export), `NewOrderDrawer` (client screen:
header fields, rate-option `Segmented` with the rate text from `form/rates`, item cards with category defaults and upload, *Add item*, notes,
live summary from the preview – debounced; advance block in C8b), `OrderDetailDrawer` (estimate, locks, job order, advances, accounting
status, actions by permission), `CancelOrderModal` (C8b). Help *Sales → Orders*. Functions ≤ 30 lines (ESLint), no new npm packages.

## 3. Code affected

### 3.1 Within C8
`Api/src/Services/Sales/*` (new), `App/src/domains/sales/*` (new), help content, new test suite.

### 3.2 Changes outside C8 scope – **each needs its own approval** (§7)

| Item | Where | Change | Sub |
|---|---|---|---|
| **E-C8-1** | Contracts | `Sales/SalesEvents.cs` (new): `SalesOrderConfirmedV1`, `SalesOrderCancelledV1`; `Purchasing/PurchasingEvents.cs`: `SalesJobOrderCreatedV1`, `SalesJobOrderRefusedV1`, `JobOrderStatusChangedV1`; `AccountingSourceEvents.cs`: `SalesOrderCancellationAccountingPostedV1(Document, Lines, Allocations)` | b |
| **E-C8-2** | Accounting Configuration (data) | `accounting-events.json`: `SALES_ORDER_CANCELLED` v1 (`AdvanceRefunded` Dr, `AdvanceForfeited` Dr; roles `PartyControl`, `BankAccount`; dimensions branch, partyCategory, paymentMethod) | b |
| **E-C8-3** | Accounting Engine | Code, `From(...)` (with allocations, exact), `SalesOrderCancellationAccountingPostedHandler`, `IsCustomerEvent` includes it; permission `accounts.receivables.lookup` registered and accepted by `BankAccountLookup` (and `OpenItems`, for C9 / C10) next to `accounts.payables.lookup` | b |
| **E-C8-4** | Purchasing | Migration `SalesOrderLink` (§19); consumers `SalesOrderConfirmedHandler`, `SalesOrderCancelledHandler`; answers; `JobOrderStatusChangedV1` from confirm / complete / cancel of linked job orders; job order list / detail show the sales order number | b |
| **E-C8-5** | Document (configuration) | `Documents:OwnerServices` `sales.` → Sales gRPC address (Development / Docker settings) | a |
| **E-C8-6** | Identity (configuration) | Client `nexora-sales` with the keys of §2.6 (C8a part; C8b adds two) | a / b |
| **E-C8-7** | User Administration | Menu group `sales` (*Sales*, `ShopOutlined`, after *Purchasing*) with `sales.orders` (*Orders*, `SolutionOutlined`); placeholder permission `sales.order.view` seeded with the menu; no role carry-over | a |
| **E-C8-8** | Workflow (configuration) | `Workflow:TransactionTypes`: `"sales.order.cancel": "Sales order cancellation"` | b |
| **E-C8-9** | Wiring | `Nexora.slnx`; `ocelot.Development.json` route `/api/v1/sales/{everything}` (GET, POST, PUT) + Swagger; `common.ps1` (`nexora_sales`, `nexora_sales_app`), `setup-postgres.ps1`, `configure-secrets.ps1` (connection strings, runtime password, `SalesServiceClientSecret`), `start-all.bat` / `stop-all.bat`; runner (start, health, suite `SalesOrders`, outage cases); GrpcProbe `sales`; `Local_Development_Setup.md` | a |
| **E-C8-10** | App (outside `domains/sales`) | Both `routes.json`, route config, menu icons, help registry | a |
| **E-C8-11** | Closed suites | `AutoPosting` **AP-16** (b); `EventMapping` EM-01 (12 → 13, b); `Documents` (owner prefix `sales.`, a); `JobWork` (job order columns / list shape, b); suites counting menu groups, permission keys or Workflow types (a / b); Sample harness publishes `SalesOrderCancellationAccountingPostedV1` (b) | a / b |
| **E-C8-12** | Inventory | **No code change expected** (F2, F3); verified in S1 that `GetRate` returns derived karat rates and that `LockRate` takes a derived rate – any gap is reported before coding it | – |

**User action before S1 completes:** `tools/local-dev/setup-postgres.ps1` (creates `nexora_sales` and `nexora_sales_app`; the postgres admin
password is entered by you at the prompt, never written to files or chat) and `configure-secrets.ps1` (new client secret and connection
strings); restart Identity if it runs outside the runner.

## 4. Implementation sequence

| Step | Content | Gate |
|---|---|---|
| S0 | Snapshot `YOA-pre-P4-C8a-*`; baseline build 0 / 0; complete-suite baseline from G3-C7b | – |
| S1 | Sales skeleton from the Purchasing layout, migration `Initial`, catalogues, organisation projection, gRPC clients, `DocumentOwner` server; wiring (E-C8-5/6/9); **user action**; health through the gateway; E-C8-12 check | – |
| S2 | Price engine, preview endpoint, form endpoints; SO-01 (SI-CALC-01) green | – |
| S3 | Orders: drafts, estimate, overrides, confirmation with locks and numbering, schedule, ready, lists, export, photo owner checks | – |
| S4 | Menu (E-C8-7), App *Orders* page, *New order* drawer (no advance block), detail drawer, help (E-C8-10) | – |
| S5 | `SalesOrders.Tests.ps1` SO-00..SO-07, closed suites (E-C8-11 a); builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C8a** |
| S6 | Snapshot `YOA-pre-P4-C8b-*`; contracts (E-C8-1); catalogue + Engine `SALES_ORDER_CANCELLED`, receivables key (E-C8-2/3); AP-16; `AutoPosting`, `EventMapping` green | – |
| S7 | Sales migration `OrderAdvances`; advances, Stock Reservation, cancellation + Workflow (E-C8-8), Purchasing answers; Purchasing `SalesOrderLink` and consumers (E-C8-4); `JobWork` green | – |
| S8 | App advance block, detail actions, cancel modal; SO-08..SO-12, closed suites; builds, frontend checks, complete suite with outage tests, docs; stop | **G3-C8b** |

## 5. Test matrix (runtime only – no unit tests, CLAUDE.md §8)

| Suite | Cases |
|---|---|
| `SalesOrders.Tests.ps1` | SO-00..SO-07 (C8a; SO-07 Inventory / Accounting Configuration stopped), SO-08..SO-12 (C8b; SO-12 Engine / Purchasing stopped) – `SalesOrders.md` §6. Worked examples: **SI-CALC-01 ₹1,83,664.66**; WO-1 estimate ₹6,42,593.32, suggested advance ₹1,60,648.33, locked 44.000 g; cancellation refund 45,000 + forfeit 15,000 of two advances |
| `AutoPosting.Tests.ps1` | **AP-16:** `SALES_ORDER_CANCELLED` – refund and forfeit lines, allocations close the advance open items, missing target → posting exception; `CUSTOMER_ADVANCE_RECEIVED` from Sales creates an Advance item with the AR reference |
| closed suites | E-C8-11 |
| complete suite | every suite with `-IncludeOutageTests` at G3-C8a and G3-C8b |

## 6. Verification

Build 0 warnings / 0 errors (Release + Debug, non-incremental); frontend typecheck / lint / build / `Check-FrontendRules.ps1`; the suites above;
complete suite with outage tests (all green or each failure explained) at each G3. No browser checklist (P4-Q25).

## 7. Decisions requiring the user's approval (all **proposed**)

| # | Question | Recommendation | Alternative |
|---|---|---|---|
| L1 | Checkpoint size | **Two sub-checkpoints in one plan: C8a (service, price engine, orders, *New order*), C8b (advances, job order link, Stock Reservation, cancellation)**, each with its own G3; one G1 | One checkpoint C8 |
| L2 | Service shape | **New Sales service from the Purchasing layout** (plan §3, P4-Q24 ports 7241 / 7242, `nexora_sales`) | Host orders in Purchasing until C9 |
| L3 | Order types (P4-Q10) | **Custom and Repair in C8a; Stock Reservation in C8b** (needs reservations and the cancel path) | All three in C8a |
| L4 | Repair orders | **Service lines only (charge + customer piece text), no karigar and no job order in C8**; status by *Mark ready* | Repair job orders to karigars now (job orders without metal lines – C7 model change) |
| L5 | Customer | **Party type `Customer` / `Both`, active, not walk-in** (plan §7.1); credit limit and KYC checks stay in C10 | Allow walk-in with name / mobile on the order |
| L6 | When is the rate locked | **At confirmation, at the confirmation time; Rate-Fixed needs booking date = today** (no back-dated locks) | Lock the rate of the booking date (back-dating chooses a cheaper rate) |
| L7 | Lock coverage (P4-Q9) | **Per purity: locked net weight = Σ est. net × (1 + tolerance %); stored on the order; applied by the invoice in C9** | Lock the full delivered weight |
| L8 | Lock on cancellation | **Not released (Inventory has no release; the lock row is history)** | Add `RateService.ReleaseLock` |
| L9 | Unfixed orders | **Estimate at today's rate, labelled "indicative – rate of the delivery date applies"** | No estimate for unfixed orders |
| L10 | Price engine | **Pure domain class in Sales, used by preview, order estimate and (C9) invoice / return; tax from `TaxService.Resolve` per line; preview stores nothing** | Price engine in Inventory (pricing near rates) |
| L11 | Making basis (P4-Q11) | **From the category: `PerGram` (₹/g – the screen), `Fixed` (per piece), `PercentOfMetal`** | Per gram only |
| L12 | Hallmarking | **Category hallmark charge × pieces** (SI-CALC-01: 45 × 2) | One charge per line |
| L13 | Pricing override | **Making / wastage different from the default need `sales.order.override-pricing`, audited; defaults stored beside the values** | Free edit |
| L14 | Changes after confirmation | **Lines, customer, type and rate option frozen; promised delivery, notes and photos editable (audited)**; other changes = cancel and re-order | Amendment with re-estimate and re-lock |
| L15 | Design photos | **Document service, owner type `sales.order-line` with stable line ids; a draft line with photos cannot be removed** | Owner = the order (photos not tied to an item card) |
| L16 | Numbers | **`SO/{FY:yy-yy}/{SEQ:4}` at confirmation (P4-Q23); advances `AR/{FY:yy-yy}/{SEQ:4}`**, both gapless per company and year, formats are settings | Advances without their own number (order number only) |
| L17 | Advance record and open-item reference | **Child rows of the order, one per receipt; the Engine advance open item's reference = the AR number** (each advance traceable; C9 adjusts by AR numbers) | Reference = the order number (plan §7.1 wording; several advances share one reference) |
| L18 | Advance approval | **Posted directly with `sales.order.advance` (no Workflow); no GST (P4-Q15)** | Workflow for advances over an amount |
| L19 | Bank / cash accounts for Sales | **New Engine key `accounts.receivables.lookup` accepted by `BankAccountLookup` and `OpenItems`** (E-C8-3) | Grant `accounts.payables.lookup` to `nexora-sales` |
| L20 | Job order from a sales order | **Purchasing creates a Draft job order; karigar terms from the category defaults (not the customer's making / wastage); the purchase officer confirms it** | Auto-confirmed job order with the customer's terms |
| L21 | Order progress | **From Purchasing events: job order `Open` → `InProduction`, `Completed` → `Ready`; orders without a job order use *Mark ready*** | Manual status changes only |
| L22 | Sales cancellation vs job order | **Purchasing cancels the job order when it is `Draft` / `Open` without receipts; otherwise it stays (pieces become stock) and the order shows the message** | Refuse the sales cancellation once pieces are received |
| L23 | Cancellation approval | **Workflow `sales.order.cancel` when an advance is held (no rule → automatic, as J19); without advance at once** | Workflow for every cancellation |
| L24 | Refund / forfeit accounting | **One new event `SALES_ORDER_CANCELLED` v1 (`AdvanceRefunded`, `AdvanceForfeited`) with exact allocations to the AR references; forfeit to a fixed-account rule; no GST on forfeit (accountant to confirm)** | Separate `CUSTOMER_ADVANCE_REFUNDED` / `_FORFEITED` events |
| L25 | Stock Reservation | **Reserve the tagged pieces at confirmation without expiry (owner `sales.order`), release at cancellation; the invoice (C9) takes over the reservation** | Reserve at draft save |
| L26 | Permission keys | **`sales.order.view|create|edit|confirm|cancel|export`, `sales.order.override-pricing`, new `sales.order.advance`; `print` registered with order print in C9** | Plan keys only (advance under `confirm`) |
| L27 | Menu | **Group *Sales* with *Orders*; placeholder permission seeded with the menu (AB-C6b-9 lesson)** | Orders under an existing group |
| L28 | Deployment wiring | **Local Development only** (as Y23 / Z24 / J26) | Docker and production gateway now |

## 8. Risks

| Risk | Mitigation |
|---|---|
| New service blocked by the database / secret user action | Asked at the start of S1 (same scripts as C5); nothing else waits on it |
| Today's board rate not yet entered when a Rate-Fixed order is confirmed | 422 `rate.missing` at confirm, nothing numbered; help explains the order of work |
| Derived karat rates not lockable (E-C8-12) | Checked in S1 before any Sales code depends on it; reported if a change is needed |
| Advances in cash above the legal limit / without KYC before C10 | Documented in the sprint file and help; C10 rules apply to advances; settings exist from C10 |
| GST on forfeited advances or job-work advances (P4-Q15) | Accountant confirmation before G3-C8b; a tax code can be added to the mapping later without code |
| Job order answers arrive out of order or twice | Forward-only status, inbox + processed events, row lock (F-C6b-3) |
| Long cross-service chains in tests (Sales → Purchasing → Inventory → Engine) | Wait helpers with timeouts; outage cases isolated per service |
| Estimate and preview drift | One pricing service for both; SO-02 compares them |
| Large checkpoint | L1 split with two G3 gates |

## 9. Close-out

Stop for **G3-C8a** after S5 and for **G3-C8b** after S8 with results, deviations and remaining risks. C9 is not started without the user's
go-ahead.

---

© 2026 NEXORA. All rights reserved.
