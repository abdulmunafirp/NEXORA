# Operational services – Technical overview (Phase 4)

Addendum to `Phase2A_Accounting_Services.md` and `Phase2B_Accounting_Services.md`: everything they describe still applies; this file
lists what Phase 4 (Sprints 17–24, checkpoints C1–C13) adds – four new services (Party, Inventory, Purchasing, Sales) and the changes
to the existing ones. Business rules: `docs/sprints/Phase4_Overview.md` and the sprint files; physical design: `Phase4_Database_Design.md`;
checkpoint log, deviations and open items: `Phase4_Implementation_Plan.md` §19 / §20. Local set-up: `Local_Development_Setup.md`.

The endpoint tables in §3 were generated from the controllers' route and `[HasPermission]` attributes at C13 (2026-12-25).

Author: admin@nexroa.com · Copyright © 2026 NEXORA

## 1. What Phase 4 adds

| Area | Service | Sprint file | Checkpoint |
|---|---|---|---|
| Party master (customers, suppliers, karigars), KYC, tax ids, migration of the Phase 2B parties | **Party** (new) | `PartyMaster.md` | C1 |
| GST tax codes, rates, registrations, regions, tax resolution | Accounting Configuration | `TaxConfiguration.md` | C2 |
| Metals, purities, item categories, designs, warehouses and locations; board rates and the `RateService` | **Inventory** (new) | `InventoryMasters.md`, `BoardRates.md` | C3 |
| Stock: receipts, tagging, transfers, adjustments, melting, counts, reservations, valuation (specific / average) | Inventory | `StockManagement.md` | C4 |
| Supplier bills (metal, jewellery, stone, service lines; tax per line) | **Purchasing** (new) | `SupplierBills.md` | C5 |
| Supplier payments (allocations by document reference, early discount), purchase returns | Purchasing | `SupplierPayments.md`, `PurchaseReturns.md` | C6 |
| Karigar job work (job orders, metal issue / return, job receipts, metal ledger) and fine-gold settlement | Purchasing | `KarigarJobWork.md` | C7 |
| Customer orders: price engine (SI-CALC-01), custom and repair orders, rate locks, advances, stock reservation | **Sales** (new) | `SalesOrders.md` | C8 |
| Sales tax invoices (tags, tenders, advance adjustment, order invoices, HUID rule) | Sales | `SalesInvoices.md` | C9 |
| Customer receipts and refunds, sales returns / GST credit notes | Sales | `SalesReturnsAndReceipts.md` | C10 |
| Operational accounting events, mapping-set template `JEWELLERY-RETAIL-IND-AS`, operational reconciliation | Accounting Configuration, Engine, Reporting | `OperationalAccountingEvents.md` | C11 |
| Operational projections and reports (sales / purchase registers, GST summary, order book, stock summary / ledger, karigar metal, board-rate history), dashboard Operations tiles | Reporting | `OperationalReports.md` | C12 |
| Exit suite, documentation, close-out | – | `Phase4_C13_Task_Plan.md` | C13 |

## 2. Services, ports, databases, runtime roles

| Service | Path | HTTP / gRPC | Database / schema | Runtime role (credential) | Service client | Gateway (Development) |
|---|---|---|---|---|---|---|
| Party | `Api/src/Services/Party` | 7211 / 7212 | `nexora_party` / `party` | `nexora_party_app` (`PartyAppPostgresPassword`) | `nexora-party` | `/api/v1/parties/{everything}` |
| Inventory | `Api/src/Services/Inventory` | 7221 / 7222 | `nexora_inventory` / `inventory` | `nexora_inventory_app` (`InventoryAppPostgresPassword`) | `nexora-inventory` | `/api/v1/inventory/{everything}` |
| Purchasing | `Api/src/Services/Purchasing` | 7231 / 7232 | `nexora_purchasing` / `purchasing` | `nexora_purchasing_app` (`PurchasingAppPostgresPassword`) | `nexora-purchasing` | `/api/v1/purchasing/{everything}` |
| Sales | `Api/src/Services/Sales` | 7241 / 7242 | `nexora_sales` / `sales` | `nexora_sales_app` (`SalesAppPostgresPassword`) | `nexora-sales` | `/api/v1/sales/{everything}` |

- Each service follows the Sample template: four projects (Domain, Application, Infrastructure, Api), outbox / inbox, retry and dead
  letters, migrations and seed at start-up, health, OpenAPI (`/openapi/v1.json`, Development only), OpenTelemetry.
- The database owner `nexora` runs the migrations; the service connects as its runtime role, which has **no DELETE / TRUNCATE** on
  posted-document tables, and the guard triggers refuse changes to posted rows (`record_immutable`) – also for direct SQL (X10).
- Credentials live in the local credential store (`setup-postgres.ps1`, `configure-secrets.ps1`); nothing is written to the repository.
- Gateway routes exist in `ocelot.Development.json` only; Docker / IIS wiring is deferred with D7 (open item, §10).

### 2.1 Service clients and their keys (Identity `ServiceTokens:Clients`)

| Client | Keys |
|---|---|
| `nexora-party` | `accounts.coa.view`, `accounts.party.migrate`, `accounts.party.view`, `accounts.tax.view`, `admin.organization.view`, `config.setting.view` |
| `nexora-inventory` | `accounts.tax.resolve`, `accounts.year.view`, `admin.organization.view`, `config.setting.view`, `parties.party.lookup` |
| `nexora-purchasing` | `accounts.payables.lookup`, `accounts.tax.resolve`, `accounts.year.view`, `admin.organization.view`, `config.setting.view`, `inventory.master.view`, `inventory.rate.view`, `inventory.stock.view`, `parties.party.lookup` |
| `nexora-sales` | `accounts.receivables.lookup`, `accounts.tax.resolve`, `accounts.year.view`, `admin.organization.view`, `config.setting.view`, `inventory.master.view`, `inventory.rate.lock`, `inventory.rate.view`, `inventory.stock.reserve`, `inventory.stock.view`, `parties.party.lookup` |
| `nexora-reporting` (changed) | Phase 3 keys + `sales.accounting.reconcile`, `purchasing.accounting.reconcile`, `inventory.accounting.reconcile` (C11b), `sales.reporting.feed`, `purchasing.reporting.feed`, `inventory.reporting.feed`, `accounts.tax.view` (C12) |

A change to these lists needs an Identity restart (the runtime runner restarts it).

## 3. HTTP endpoints and permissions

Paths are the service paths; through the gateway they are the same under `http://localhost:7000`. *Checked in the use case* means
the action has no `[HasPermission]` attribute and the use case checks the permission (audited 403 like the attribute) – the Party
endpoints, Sales `price/preview`, `form/options`, `form/customers` and the Reporting export log and report forms. Such a use case
validates its input and finds its record before it checks the permission, so a malformed request answers 400 / 404 first.

The exit test P4-EX-09 calls every operation of the five OpenAPI documents (313 at C13) as a member of the company without any
permission and expects 403. The use-case-checked operations are called with a real record of the company and a valid body. The
exceptions, by design:

| Operation | Answer | Why |
|---|---|---|
| Development harness routes (`/test/`, `/dev/`) | 403 or 404 | Refused by their own keys; registered only with `Harness:Enabled` |
| `GET /api/v1/parties/migration/mode` | 200 | Any signed-in member of the company may ask; the Masters screens need it to decide whether they may write. It answers only `organizationId`, `state` and `migrated` of the caller's own company. Reported at G3-C13 for confirmation |


### 3.1 Party (`/api/v1/parties`)


**PartiesController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/parties` | (checked in the use case) |
| `GET api/v1/parties/export` | (checked in the use case) |
| `GET api/v1/parties/form-options` | (checked in the use case) |
| `GET api/v1/parties/{id:guid}` | (checked in the use case) |
| `GET api/v1/parties/{id:guid}/tax-details` | (checked in the use case) |
| `GET api/v1/parties/{id:guid}/usage` | (checked in the use case) |
| `POST api/v1/parties` | (checked in the use case) |
| `POST api/v1/parties/walk-in` | (checked in the use case) |
| `PUT api/v1/parties/{id:guid}` | (checked in the use case) |
| `POST api/v1/parties/{id:guid}/deactivate` | (checked in the use case) |
| `POST api/v1/parties/{id:guid}/reactivate` | (checked in the use case) |
| `GET api/v1/parties/{id:guid}/kyc` | (checked in the use case) |
| `GET api/v1/parties/{id:guid}/kyc/status` | (checked in the use case) |
| `POST api/v1/parties/{id:guid}/kyc` | (checked in the use case) |
| `POST api/v1/parties/{id:guid}/kyc/{kycId:guid}/verify` | (checked in the use case) |
| `GET api/v1/parties/{id:guid}/kyc/{kycId:guid}/number` | (checked in the use case) |

**PartyMigrationController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/parties/migration/status` | parties.migration.run |
| `POST api/v1/parties/migration/run` | parties.migration.run |
| `GET api/v1/parties/migration/mode` | none – any signed-in member of the company (exception above) |

**PartyMasterHarnessController**

| Endpoint | Permission |
|---|---|
| `POST api/v1/parties/test/engine-mode` | parties.migration.run |

### 3.2 Inventory (`/api/v1/inventory`)


**BoardRatesController**

| Endpoint | Permission |
|---|---|
| `POST api/v1/inventory/board-rates` | inventory.rate.configure |
| `POST api/v1/inventory/board-rates/preview` | inventory.rate.view |
| `GET api/v1/inventory/board-rates/today` | inventory.rate.view |
| `GET api/v1/inventory/board-rates` | inventory.rate.view |
| `GET api/v1/inventory/board-rates/export` | inventory.rate.view |
| `GET api/v1/inventory/board-rates/rate` | inventory.rate.view |
| `GET api/v1/inventory/rate-locks/{id:guid}` | inventory.rate.view |

**RateLockHarnessController**

| Endpoint | Permission |
|---|---|
| `POST api/v1/inventory/test/rate-locks` | inventory.rate.configure |

**InventoryMastersController**

| Endpoint | Permission |
|---|---|
| `POST api/v1/inventory/apply-template` | inventory.master.configure |
| `GET api/v1/inventory/metals` | inventory.master.view |
| `POST api/v1/inventory/metals` | inventory.master.configure |
| `PUT api/v1/inventory/metals/{id:guid}` | inventory.master.configure |
| `PUT api/v1/inventory/metals/{id:guid}/status` | inventory.master.configure |
| `GET api/v1/inventory/purities` | inventory.master.view |
| `POST api/v1/inventory/purities` | inventory.master.configure |
| `PUT api/v1/inventory/purities/{id:guid}` | inventory.master.configure |
| `PUT api/v1/inventory/purities/{id:guid}/status` | inventory.master.configure |
| `GET api/v1/inventory/categories` | inventory.master.view |
| `GET api/v1/inventory/categories/export` | inventory.master.view |
| `POST api/v1/inventory/categories` | inventory.master.configure |
| `PUT api/v1/inventory/categories/{id:guid}` | inventory.master.configure |
| `PUT api/v1/inventory/categories/{id:guid}/status` | inventory.master.configure |
| `GET api/v1/inventory/designs` | inventory.master.view |
| `GET api/v1/inventory/designs/lookup` | inventory.master.view |
| `GET api/v1/inventory/designs/export` | inventory.master.view |
| `POST api/v1/inventory/designs` | inventory.master.configure |
| `PUT api/v1/inventory/designs/{id:guid}` | inventory.master.configure |
| `PUT api/v1/inventory/designs/{id:guid}/status` | inventory.master.configure |
| `GET api/v1/inventory/form/units` | inventory.master.view |
| `GET api/v1/inventory/warehouses` | inventory.master.view |
| `POST api/v1/inventory/warehouses` | inventory.master.configure |
| `PUT api/v1/inventory/warehouses/{id:guid}` | inventory.master.configure |
| `PUT api/v1/inventory/warehouses/{id:guid}/status` | inventory.master.configure |
| `GET api/v1/inventory/locations` | inventory.master.view |
| `POST api/v1/inventory/locations` | inventory.master.configure |
| `PUT api/v1/inventory/locations/{id:guid}` | inventory.master.configure |
| `PUT api/v1/inventory/locations/{id:guid}/status` | inventory.master.configure |

**StockController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/inventory/stock/pieces` | inventory.stock.view |
| `GET api/v1/inventory/stock/pieces/{id:guid}` | inventory.stock.view |
| `GET api/v1/inventory/stock/pieces/by-tag/{tagNo}` | inventory.stock.view |
| `PUT api/v1/inventory/stock/pieces/{id:guid}/huid` | inventory.tag.create |
| `GET api/v1/inventory/stock/pieces/export` | inventory.stock.export |
| `GET api/v1/inventory/stock/lots` | inventory.stock.view |
| `GET api/v1/inventory/stock/lots/{id:guid}` | inventory.stock.view |
| `GET api/v1/inventory/stock/lots/export` | inventory.stock.export |
| `GET api/v1/inventory/stock/summary` | inventory.stock.view |
| `GET api/v1/inventory/stock/summary/export` | inventory.stock.export |
| `GET api/v1/inventory/stock/pools` | inventory.stock.view |
| `POST api/v1/inventory/stock/pieces/labels` | inventory.tag.print |
| `GET api/v1/inventory/stock/form/units` | inventory.stock.view |
| `GET api/v1/inventory/stock/form/options` | inventory.stock.view |

**StockReservationHarnessController**

| Endpoint | Permission |
|---|---|
| `POST api/v1/inventory/test/reservations` | inventory.stock.view |
| `POST api/v1/inventory/test/reservations/release` | inventory.stock.view |
| `POST api/v1/inventory/test/karigar-consume` | inventory.stock.view |

**StockDocumentsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/inventory/stock/receipts` | inventory.stock.view |
| `GET api/v1/inventory/stock/receipts/{id:guid}` | inventory.stock.view |
| `POST api/v1/inventory/stock/receipts` | inventory.receipt.create |
| `PUT api/v1/inventory/stock/receipts/{id:guid}` | inventory.receipt.create |
| `POST api/v1/inventory/stock/receipts/{id:guid}/cancel` | inventory.receipt.create |
| `POST api/v1/inventory/stock/receipts/{id:guid}/post` | inventory.receipt.create |
| `POST api/v1/inventory/stock/receipts/preview` | inventory.stock.view |
| `GET api/v1/inventory/stock/taggings` | inventory.stock.view |
| `GET api/v1/inventory/stock/taggings/{id:guid}` | inventory.stock.view |
| `POST api/v1/inventory/stock/taggings` | inventory.tag.create |
| `PUT api/v1/inventory/stock/taggings/{id:guid}` | inventory.tag.create |
| `POST api/v1/inventory/stock/taggings/{id:guid}/cancel` | inventory.tag.create |
| `POST api/v1/inventory/stock/taggings/{id:guid}/post` | inventory.tag.create |
| `POST api/v1/inventory/stock/taggings/preview` | inventory.stock.view |
| `GET api/v1/inventory/stock/transfers` | inventory.stock.view |
| `GET api/v1/inventory/stock/transfers/{id:guid}` | inventory.stock.view |
| `POST api/v1/inventory/stock/transfers` | inventory.transfer.create |
| `PUT api/v1/inventory/stock/transfers/{id:guid}` | inventory.transfer.create |
| `POST api/v1/inventory/stock/transfers/{id:guid}/cancel` | inventory.transfer.create |
| `POST api/v1/inventory/stock/transfers/{id:guid}/dispatch` | inventory.transfer.create |
| `POST api/v1/inventory/stock/transfers/{id:guid}/receive` | inventory.transfer.receive |
| `POST api/v1/inventory/stock/transfers/preview` | inventory.stock.view |
| `GET api/v1/inventory/stock/adjustments` | inventory.stock.view |
| `GET api/v1/inventory/stock/adjustments/{id:guid}` | inventory.stock.view |
| `POST api/v1/inventory/stock/adjustments` | inventory.adjustment.create |
| `PUT api/v1/inventory/stock/adjustments/{id:guid}` | inventory.adjustment.create |
| `POST api/v1/inventory/stock/adjustments/{id:guid}/cancel` | inventory.adjustment.create |
| `POST api/v1/inventory/stock/adjustments/{id:guid}/submit` | inventory.adjustment.post |
| `POST api/v1/inventory/stock/adjustments/preview` | inventory.stock.view |
| `GET api/v1/inventory/stock/melts` | inventory.stock.view |
| `GET api/v1/inventory/stock/melts/{id:guid}` | inventory.stock.view |
| `POST api/v1/inventory/stock/melts` | inventory.melt.create |
| `PUT api/v1/inventory/stock/melts/{id:guid}` | inventory.melt.create |
| `POST api/v1/inventory/stock/melts/{id:guid}/cancel` | inventory.melt.create |
| `POST api/v1/inventory/stock/melts/{id:guid}/submit` | inventory.melt.post |
| `POST api/v1/inventory/stock/melts/preview` | inventory.stock.view |
| `GET api/v1/inventory/stock/counts` | inventory.stock.view |
| `GET api/v1/inventory/stock/counts/{id:guid}` | inventory.stock.view |
| `POST api/v1/inventory/stock/counts` | inventory.count.manage |
| `POST api/v1/inventory/stock/counts/{id:guid}/scan` | inventory.count.manage |
| `POST api/v1/inventory/stock/counts/{id:guid}/lots` | inventory.count.manage |
| `POST api/v1/inventory/stock/counts/{id:guid}/close` | inventory.count.manage |
| `POST api/v1/inventory/stock/counts/{id:guid}/cancel` | inventory.count.manage |
| `GET api/v1/inventory/stock/{type}/export` | inventory.stock.export |

### 3.3 Purchasing (`/api/v1/purchasing`)


**JobOrdersController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/job-orders` | purchasing.jobwork.view |
| `GET api/v1/purchasing/job-orders/export` | purchasing.jobwork.export |
| `GET api/v1/purchasing/job-orders/{id:guid}` | purchasing.jobwork.view |
| `POST api/v1/purchasing/job-orders` | purchasing.jobwork.create |
| `PUT api/v1/purchasing/job-orders/{id:guid}` | purchasing.jobwork.create |
| `POST api/v1/purchasing/job-orders/{id:guid}/cancel` | purchasing.jobwork.create |
| `POST api/v1/purchasing/job-orders/{id:guid}/confirm` | purchasing.jobwork.create |
| `POST api/v1/purchasing/job-orders/{id:guid}/complete` | purchasing.jobwork.create |

**MetalDocumentsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/metal-issues` | purchasing.jobwork.view |
| `GET api/v1/purchasing/metal-issues/export` | purchasing.jobwork.export |
| `GET api/v1/purchasing/metal-issues/{id:guid}` | purchasing.jobwork.view |
| `POST api/v1/purchasing/metal-issues` | purchasing.jobwork.issue |
| `PUT api/v1/purchasing/metal-issues/{id:guid}` | purchasing.jobwork.issue |
| `POST api/v1/purchasing/metal-issues/{id:guid}/cancel` | purchasing.jobwork.issue |
| `POST api/v1/purchasing/metal-issues/{id:guid}/post` | purchasing.jobwork.issue |
| `POST api/v1/purchasing/metal-issues/{id:guid}/retry-stock` | purchasing.jobwork.issue |
| `POST api/v1/purchasing/metal-issues/preview` | purchasing.jobwork.view |

**JobReceiptsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/job-receipts` | purchasing.jobwork.view |
| `GET api/v1/purchasing/job-receipts/export` | purchasing.jobwork.export |
| `GET api/v1/purchasing/job-receipts/{id:guid}` | purchasing.jobwork.view |
| `POST api/v1/purchasing/job-receipts` | purchasing.jobwork.receive |
| `PUT api/v1/purchasing/job-receipts/{id:guid}` | purchasing.jobwork.receive |
| `POST api/v1/purchasing/job-receipts/{id:guid}/cancel` | purchasing.jobwork.receive |
| `POST api/v1/purchasing/job-receipts/{id:guid}/post` | purchasing.jobwork.receive |
| `POST api/v1/purchasing/job-receipts/{id:guid}/retry-stock` | purchasing.jobwork.receive |
| `POST api/v1/purchasing/job-receipts/preview` | purchasing.jobwork.view |

**KarigarMetalController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/karigar-metal/balances` | purchasing.metal.view |
| `GET api/v1/purchasing/karigar-metal/balances/export` | purchasing.metal.export |
| `GET api/v1/purchasing/karigar-metal/{partyId:guid}/ledger` | purchasing.metal.view |
| `GET api/v1/purchasing/karigar-metal/{partyId:guid}/ledger/export` | purchasing.metal.export |

**JobWorkFormController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/job-work/form/options` | purchasing.jobwork.view |
| `GET api/v1/purchasing/job-work/form/karigars` | purchasing.jobwork.view |
| `GET api/v1/purchasing/job-work/form/karigar-lots` | purchasing.jobwork.view |
| `GET api/v1/purchasing/job-work/form/job-order-lines` | purchasing.jobwork.view |
| `GET api/v1/purchasing/job-work/form/receiving-locations` | purchasing.jobwork.view |

**MetalSettlementsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/metal-settlements` | purchasing.metal.view |
| `GET api/v1/purchasing/metal-settlements/export` | purchasing.metal.export |
| `GET api/v1/purchasing/metal-settlements/{id:guid}` | purchasing.metal.view |
| `POST api/v1/purchasing/metal-settlements` | purchasing.metal.settle |
| `PUT api/v1/purchasing/metal-settlements/{id:guid}` | purchasing.metal.settle |
| `POST api/v1/purchasing/metal-settlements/{id:guid}/cancel` | purchasing.metal.settle |
| `POST api/v1/purchasing/metal-settlements/{id:guid}/post` | purchasing.metal.settle |
| `POST api/v1/purchasing/metal-settlements/{id:guid}/retry-stock` | purchasing.metal.settle |
| `POST api/v1/purchasing/metal-settlements/preview` | purchasing.metal.view |
| `GET api/v1/purchasing/metal-settlements/form/settlement-lots` | purchasing.metal.view |

**PurchaseReturnsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/returns` | purchasing.return.view |
| `GET api/v1/purchasing/returns/export` | purchasing.return.export |
| `GET api/v1/purchasing/returns/{id:guid}` | purchasing.return.view |
| `GET api/v1/purchasing/bills/{billId:guid}/returnable` | purchasing.return.view |
| `POST api/v1/purchasing/returns` | purchasing.return.create |
| `PUT api/v1/purchasing/returns/{id:guid}` | purchasing.return.create |
| `POST api/v1/purchasing/returns/{id:guid}/cancel` | purchasing.return.create |
| `POST api/v1/purchasing/returns/{id:guid}/post` | purchasing.return.post |
| `POST api/v1/purchasing/returns/{id:guid}/retry-stock` | purchasing.return.post |
| `POST api/v1/purchasing/returns/preview` | purchasing.return.view |

**SupplierBillsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/bills` | purchasing.bill.view |
| `GET api/v1/purchasing/bills/export` | purchasing.bill.export |
| `GET api/v1/purchasing/bills/{id:guid}` | purchasing.bill.view |
| `POST api/v1/purchasing/bills` | purchasing.bill.create |
| `PUT api/v1/purchasing/bills/{id:guid}` | purchasing.bill.create |
| `POST api/v1/purchasing/bills/{id:guid}/cancel` | purchasing.bill.create |
| `POST api/v1/purchasing/bills/{id:guid}/post` | purchasing.bill.post |
| `POST api/v1/purchasing/bills/preview` | purchasing.bill.view |

**PurchasingFormController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/form/options` | purchasing.bill.view |
| `GET api/v1/purchasing/form/suppliers` | purchasing.bill.view |
| `GET api/v1/purchasing/form/locations` | purchasing.bill.view |

**SupplierPaymentsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/payments` | purchasing.payment.view |
| `GET api/v1/purchasing/payments/export` | purchasing.payment.export |
| `GET api/v1/purchasing/payments/{id:guid}` | purchasing.payment.view |
| `POST api/v1/purchasing/payments` | purchasing.payment.create |
| `PUT api/v1/purchasing/payments/{id:guid}` | purchasing.payment.create |
| `POST api/v1/purchasing/payments/{id:guid}/cancel` | purchasing.payment.create |
| `POST api/v1/purchasing/payments/{id:guid}/post` | purchasing.payment.post |
| `POST api/v1/purchasing/payments/preview` | purchasing.payment.view |

**PaymentFormController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/purchasing/form/payment-options` | purchasing.payment.view |
| `GET api/v1/purchasing/form/payment-suppliers` | purchasing.payment.view |
| `GET api/v1/purchasing/form/open-items` | purchasing.payment.view |
| `GET api/v1/purchasing/form/bank-accounts` | purchasing.payment.view |

### 3.4 Sales (`/api/v1/sales`)


**CustomerReceiptsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/receipts` | sales.receipt.view |
| `GET api/v1/sales/receipts/export` | sales.receipt.export |
| `GET api/v1/sales/receipts/{id:guid}` | sales.receipt.view |
| `GET api/v1/sales/receipts/{id:guid}/print` | sales.receipt.print |
| `POST api/v1/sales/receipts` | sales.receipt.create |
| `PUT api/v1/sales/receipts/{id:guid}` | sales.receipt.create |
| `POST api/v1/sales/receipts/{id:guid}/cancel` | sales.receipt.create |
| `POST api/v1/sales/receipts/{id:guid}/post` | sales.receipt.post |

**CustomerRefundsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/refunds` | sales.receipt.view |
| `GET api/v1/sales/refunds/{id:guid}` | sales.receipt.view |
| `GET api/v1/sales/refunds/{id:guid}/print` | sales.receipt.print |
| `POST api/v1/sales/refunds` | sales.receipt.refund |
| `PUT api/v1/sales/refunds/{id:guid}` | sales.receipt.refund |
| `POST api/v1/sales/refunds/{id:guid}/cancel` | sales.receipt.refund |
| `POST api/v1/sales/refunds/{id:guid}/post` | sales.receipt.refund |

**CustomerMoneyFormController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/form/open-debits` | sales.receipt.view |
| `GET api/v1/sales/form/open-credits` | sales.receipt.view |
| `GET api/v1/sales/form/credit-status` | sales.invoice.view |

**SalesInvoicesController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/invoices` | sales.invoice.view |
| `GET api/v1/sales/invoices/export` | sales.invoice.export |
| `GET api/v1/sales/invoices/{id:guid}` | sales.invoice.view |
| `GET api/v1/sales/invoices/{id:guid}/print` | sales.invoice.print |
| `POST api/v1/sales/invoices/preview` | sales.invoice.create |
| `POST api/v1/sales/invoices` | sales.invoice.create |
| `PUT api/v1/sales/invoices/{id:guid}` | sales.invoice.create |
| `POST api/v1/sales/invoices/{id:guid}/cancel` | sales.invoice.create |
| `POST api/v1/sales/invoices/{id:guid}/post` | sales.invoice.post |
| `POST api/v1/sales/invoices/{id:guid}/retry-stock` | sales.invoice.post |

**SalesOrdersController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/orders` | sales.order.view |
| `GET api/v1/sales/orders/export` | sales.order.export |
| `GET api/v1/sales/orders/{id:guid}` | sales.order.view |
| `GET api/v1/sales/orders/{id:guid}/print` | sales.order.print |
| `GET api/v1/sales/orders/{id:guid}/advances/{advanceId:guid}/print` | sales.order.print |
| `POST api/v1/sales/orders` | sales.order.create |
| `PUT api/v1/sales/orders/{id:guid}` | sales.order.create |
| `POST api/v1/sales/orders/{id:guid}/cancel` | sales.order.view |
| `POST api/v1/sales/orders/{id:guid}/confirm` | sales.order.confirm |
| `POST api/v1/sales/orders/{id:guid}/advance` | sales.order.advance |
| `POST api/v1/sales/orders/{id:guid}/retry-job-order` | sales.order.confirm |
| `PUT api/v1/sales/orders/{id:guid}/schedule` | sales.order.edit |
| `POST api/v1/sales/orders/{id:guid}/ready` | sales.order.edit |

**SalesPriceController**

| Endpoint | Permission |
|---|---|
| `POST api/v1/sales/price/preview` | (checked in the use case) |

**SalesFormController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/form/options` | (checked in the use case) |
| `GET api/v1/sales/form/customers` | (checked in the use case) |
| `GET api/v1/sales/form/walk-in` | sales.invoice.view |
| `GET api/v1/sales/form/open-advances` | sales.invoice.view |
| `GET api/v1/sales/form/invoice-piece` | sales.invoice.view |
| `GET api/v1/sales/form/karigars` | sales.order.view |
| `GET api/v1/sales/form/bank-accounts` | (checked in the use case) |
| `GET api/v1/sales/form/pieces` | sales.order.view |
| `GET api/v1/sales/form/rates` | (checked in the use case) |

**SalesReturnsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/returns` | sales.return.view |
| `GET api/v1/sales/returns/export` | sales.return.export |
| `GET api/v1/sales/returns/{id:guid}` | sales.return.view |
| `GET api/v1/sales/returns/{id:guid}/print` | sales.return.print |
| `POST api/v1/sales/returns/preview` | sales.return.create |
| `POST api/v1/sales/returns` | sales.return.create |
| `PUT api/v1/sales/returns/{id:guid}` | sales.return.create |
| `POST api/v1/sales/returns/{id:guid}/cancel` | sales.return.create |
| `POST api/v1/sales/returns/{id:guid}/post` | sales.return.post |
| `POST api/v1/sales/returns/{id:guid}/retry-stock` | sales.return.post |

**SalesInvoiceReturnsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/sales/invoices/{id:guid}/returnable` | sales.return.view |

### 3.5 Reporting – operational endpoints (`/api/v1/reports`)

Phase 3 endpoints unchanged; added in C11b / C12 (export, print and the dashboard widgets use the family keys `reports.sales|purchases|gst|stock.export|print`):

**OperationalReconciliationController**

| Endpoint | Permission |
|---|---|
| `POST api/v1/reports/operational-reconciliation/runs` | reports.reconciliation.run |
| `GET api/v1/reports/operational-reconciliation/runs` | reports.reconciliation.view |
| `GET api/v1/reports/operational-reconciliation/runs/{id:guid}` | reports.reconciliation.view |
| `GET api/v1/reports/operational-reconciliation/status` | reports.reconciliation.view |

**OperationalReportsController**

| Endpoint | Permission |
|---|---|
| `GET api/v1/reports/sales-register` | reports.sales.view |
| `GET api/v1/reports/purchase-register` | reports.purchases.view |
| `GET api/v1/reports/gst-summary` | reports.gst.view |
| `GET api/v1/reports/order-book` | reports.sales.view |
| `GET api/v1/reports/stock-summary` | reports.stock.view |
| `GET api/v1/reports/stock-ledger` | reports.stock.view |
| `GET api/v1/reports/karigar-metal` | reports.purchases.view |
| `GET api/v1/reports/karigar-metal/{partyId:guid}/entries` | reports.purchases.view |
| `GET api/v1/reports/board-rate-history` | reports.stock.view |
| `POST api/v1/reports/projections/operational-rebuild` | reports.projection.rebuild |

## 4. gRPC services

| Service | Proto | RPCs | Callers (key) |
|---|---|---|---|
| Party | `parties/v1/party_lookup.proto` `PartyLookup` | `Get`, `GetMany`, `Search` | Inventory, Purchasing, Sales (`parties.party.lookup`) |
| Accounting Engine | `accounts/v1/party_migration.proto` `PartyMigration`, `PartyUsage` | `ListCompanies`, `Export`, `Switch`; `Get` | Party (`accounts.party.migrate`, `accounts.party.view`) |
| Accounting Configuration | `accounts/v1/tax_service.proto` `TaxService` | `GetRegions`, `GetRegistration`, `GetCodes`, `Resolve` | Party, Inventory, Purchasing, Sales, Reporting (`accounts.tax.view` / `accounts.tax.resolve`) |
| Accounting Configuration | `accounts/v1/mapping_resolver.proto` `MappingResolver` | `Resolve`, `ListTargets` (C11b) | Engine, Reporting (`accounts.event.resolve`) |
| Inventory | `inventory/v1/rate_service.proto` `RateService` | `GetRate`, `GetRates`, `LockRate`, `GetLock` | Purchasing, Sales (`inventory.rate.view`, `inventory.rate.lock`) |
| Inventory | `inventory/v1/stock_service.proto` `StockService` | `Reserve`, `Release`, `GetPieces`, `GetLots` | Purchasing, Sales (`inventory.stock.view`, `inventory.stock.reserve`) |
| Inventory | `inventory/v1/category_lookup.proto` `CategoryLookup` | `GetCategories`, `GetPurities`, `GetLocations` | Purchasing, Sales (`inventory.master.view`) |
| Inventory | `inventory/v1/stock_valuation.proto` `StockValuation` | `GetTotals` | Reporting (`inventory.accounting.reconcile`) |
| Purchasing | `purchasing/v1/job_work_ledger.proto` `JobWorkLedger` | `GetBalances` | Reporting (`purchasing.accounting.reconcile`) |
| Sales, Purchasing, Inventory | `operations/v1/reporting_feed.proto` `ReportingFeed` | `ListRecords` (paged by id, per record kind), `GetTotals` | Reporting only (`*.reporting.feed`, service-only; user tokens refused) |

Deadlines and retries follow Phase 2A; an unavailable dependency answers **503 `dependency_unavailable`** and changes nothing.

## 5. Integration and accounting events

### 5.1 Operational events (RabbitMQ, outbox in the posting transaction)

| Publisher | Events | Consumers |
|---|---|---|
| Party | `PartySnapshotV1` (full state, versioned); the Phase 2B `PartyCreatedV1` / `UpdatedV1` / `StatusChangedV1` are kept | Accounting Engine (party projection), Reporting |
| Inventory | `BoardRateChangedV1`, `ItemCategoryChangedV1`, `StockMovementRecordedV1` (additive C12b fields), `Stock*RecordedV1` / `Stock*RefusedV1` answers (receipt, sale, sale return, purchase return, job work), reference records (metal, purity, category, location) | Sales, Purchasing (answers), Reporting |
| Purchasing | `PurchaseBillPostedV1`, `PurchaseReturnPostedV1`, `JobWorkMetalPostedV1`, `JobWorkReceiptPostedV1`, `MetalSettlementPostedV1` (stock requests); `JobOrderStatusChangedV1`, `SalesJobOrderCreatedV1` / `RefusedV1`; `PurchaseDocumentRecordedV1`, `KarigarMetalEntriesRecordedV1` (Reporting snapshots) | Inventory, Sales, Reporting |
| Sales | `SalesTaxInvoicePostedV1`, `SalesReturnPostedV1` (stock requests); `SalesOrderConfirmedV1`, `SalesOrderCancelledV1`; `SalesDocumentRecordedV1`, `SalesOrderSnapshotV1` (Reporting snapshots) | Inventory, Purchasing, Reporting |

Consumers are idempotent by record id (inbox); retries republish with a new event id and change nothing.

### 5.2 Accounting events (to the Accounting Engine)

| Source | Contract | Event code |
|---|---|---|
| Purchasing | `PurchaseBillAccountingPostedV1`, `SupplierPaymentAccountingPostedV1`, `PurchaseReturnAccountingPostedV1`, `SupplierAdvancePaidV1`, `JobWorkMetalAccountingPostedV1`, `JobWorkReceiptAccountingPostedV1`, `MetalSettlementAccountingPostedV1` | `PURCHASE_BILL_POSTED`, `SUPPLIER_PAYMENT_MADE`, `PURCHASE_RETURN_POSTED`, `SUPPLIER_ADVANCE_PAID`, `JOBWORK_METAL_ISSUED`, `JOBWORK_METAL_RECEIVED`, `METAL_SETTLEMENT_POSTED` |
| Sales | `SalesTaxInvoiceAccountingPostedV1`, `CustomerAdvanceReceivedV1`, `CustomerReceiptAccountingPostedV1`, `CustomerRefundAccountingPostedV1`, `SalesReturnAccountingPostedV1`, `SalesOrderCancellationAccountingPostedV1` | `SALES_TAX_INVOICE_POSTED`, `CUSTOMER_ADVANCE_RECEIVED`, `CUSTOMER_RECEIPT_RECEIVED`, `CUSTOMER_REFUND_PAID`, `SALES_RETURN_POSTED`, `SALES_ORDER_CANCELLED` |
| Inventory | `StockIssuedForSaleV1`, `StockReturnedFromSaleV1`, `StockAdjustmentPostedV1`, `MetalLossPostedV1` | `STOCK_ISSUED_FOR_SALE`, `STOCK_RETURNED_FROM_SALE`, `STOCK_ADJUSTMENT_POSTED`, `METAL_LOSS_POSTED` |

- Components, sides and mapping roles per event: `OperationalAccountingEvents.md`. Operational services never write the GL; only
  the Engine posts, from these events, through the company's mapping rules (no account is hardcoded).
- The Engine answers `AccountingPostingCompletedV1` / `FailedV1`; the source stores the journal number or the posting-exception reason.
  A missing mapping gives a reprocessable posting exception (`mapping.missing`); one journal per event id (X4).
- The versioned template `JEWELLERY-RETAIL-IND-AS` v1 (C11a) creates 14 accounts and 100 company-wide rules covering the 17 events on an
  Ind AS chart (`POST /api/v1/accounts/events/mapping-sets/{code}/apply`, `accounts.event.apply-template`). The client accountant's
  confirmation of the accounts (O9) is still open. v2 (C14a) adds the two old-gold events (108 rules); v3 (C14b) the invoice's four
  old-gold components (112 rules, 19 events).
- The operational reconciliation (C11b, hosted in Reporting) compares source events, journals, stock value, karigar metal payable,
  customer old-gold payable (C14b) and open items: checks D, S, M, C, O, K and J (information). Check C reads Sales' carried values over
  the service-only gRPC `CustomerMetalLedger` and the GL of the accounts mapped to `CustomerMetalPayableComponents`; no account mapped
  counts as GL zero. **G3-C14b follow-up:** any old-gold slot (`CustomerMetalPayableComponents` and `OldGoldStockComponents`) without an
  active rule is one `CustomerMetalMapping` difference, so check C is never Matched without its mapping (the run itself goes on).
  **Not applicable (2026-12-27):** when a slot is unmapped but Sales reports no old-gold activity (`has_activity`: any posted receipt –
  paid at once or credited –, balance return or invoice credit, later cancelled or reversed ones included, or any ledger row) and the
  payable accounts have no balance, check C records the information row `CustomerMetalNotApplicable` ("Old gold is not used by this
  company", or "Old-gold set-up is incomplete; not used yet" naming the missing slots when some are mapped) and the run flag
  `customer_metal_applicable = false`: neither drift nor Matched, the C card shows *Not applicable*. The payable accounts are those of
  every rule of the payable slots, active or deactivated; an account no old-gold rule ever targeted is not seen (accepted gap). Without
  the activity answer the run fails `dependency_unavailable` (restart Sales before Reporting). Check S
  includes the accounts mapped to `OldGoldStockComponents` (old gold received into stock, gold return out of stock) when mapped, so an
  old-gold stock account of its own is reconciled; a gold return whose stock leg is Failed or Pending is a check K row.

## 6. Settings (Configuration service, per company)

| Owner | Keys |
|---|---|
| Party | `parties.code.mode`, `parties.gstin.required-for-registered`, `parties.kyc.independent-verification`, `numbering.party.customer.format`, `numbering.party.supplier.format` |
| Inventory | `inventory.rate.rounding`, `inventory.rate.approval-required`, `inventory.reservation.minutes`, `inventory.melt.gain-tolerance-grams`; number formats `numbering.design / stock-receipt / stock-tagging / stock-transfer / stock-adjustment / melt / stock-count / stock-purchase-return / stock-karigar-issue / stock-karigar-return / stock-karigar-receipt / stock-metal-settlement / stock-sale / stock-sale-return / tag / lot.format` |
| Purchasing | `purchasing.bill.attachment-required`, `purchasing.bill.max-round-off`, `purchasing.payment.cash-limit`, `purchasing.payment.max-cheque-days`; number formats `numbering.purchase-bill / supplier-payment / purchase-return / job-order / metal-issue / metal-return / job-receipt / metal-settlement.format` |
| Sales | `sales.order.suggested-advance-percent`, `sales.order.rate-lock-tolerance-percent`, `sales.invoice.round-off`, `sales.invoice.max-discount-percent`, `sales.invoice.rate-override-tolerance-percent`, `sales.credit.limit-action`, `sales.kyc.threshold-amount`, `sales.cash.limit-amount`, `sales.return.max-days`; number formats `numbering.sales-order / sales-advance / sales-invoice / customer-receipt / customer-refund / sales-return.format` |

Defaults and ranges are in the sprint files (§1); every service reads `general.time-zone` for the company day. No rate, threshold,
account, tax rate or number format is hardcoded in business logic.

## 7. App screens

| Area | Routes (menu) |
|---|---|
| Parties | `/masters/customers`, `/masters/suppliers` (detail, KYC, tax id reveal), `/administration/party-migration` |
| Inventory | `/inventory/metals` (metals and purities), `/inventory/categories`, `/inventory/designs`, `/inventory/locations` (warehouses and locations), `/inventory/board-rates`, `/inventory/stock` (pieces, lots, summary, pools), `/inventory/receipts`, `/inventory/taggings`, `/inventory/transfers`, `/inventory/adjustments`, `/inventory/melting`, `/inventory/counts` |
| Purchasing | `/purchasing/bills`, `/purchasing/payments`, `/purchasing/returns`, `/purchasing/job-work` (job orders, metal issues / returns, job receipts, settlements), `/purchasing/karigar-metal` |
| Sales | `/sales/orders`, `/sales/invoices`, `/sales/receipts` (receipts and refunds), `/sales/returns` |
| Reports | `/reports/sales-register`, `/reports/purchase-register`, `/reports/gst-summary`, `/reports/order-book`, `/reports/stock-summary`, `/reports/stock-ledger`, `/reports/karigar-metal`, `/reports/board-rate-history`, `/reports/operational-reconciliation`; dashboard *Operations* tiles |

Every screen has its help entry; user ids are never shown; cost and tax ids follow the permissions (masked or `null`).

## 8. Data protection

- GSTIN, PAN, KYC numbers and mobile numbers are masked in answers, exports and audit records without the reveal keys, and never logged.
- Reporting receives no GSTIN, PAN, mobile or KYC value (registration type, state and a B2B flag instead – C12 R11).
- Cost fields are `null` without `inventory.cost.view` (stock, invoices, stock reports, tiles).
- Posted operational documents, their lines and allocations, stock documents and movements, the karigar metal ledger and active board
  rates are immutable (guard triggers + runtime-role grants).

## 9. Tests (runtime only – CLAUDE.md §8)

| Suite | Ids | Checkpoint |
|---|---|---|
| `PartyMaster`, `TaxConfiguration` | PM-00..PM-17, TX-00..TX-13 | C1, C2 |
| `InventoryMasters`, `BoardRates`, `Stock` | IM, BR, ST | C3, C4 |
| `PurchaseBills`, `SupplierPayments`, `PurchaseReturns`, `JobWork`, `MetalSettlement` | PB, SP, PR, JW, MS | C5–C7 |
| `SalesOrders`, `SalesInvoices`, `CustomerReceipts`, `SalesReturns` | SO, SI, CR, SR | C8–C10 |
| `Phase4Recon`, `OperationalReports` | RC-00..RC-17, OR-00..OR-18 | C11, C12 (OR-18 at C13, RC-17 after C13) |
| **`Phase4Exit`** | **P4-EX-00..P4-EX-11** (one per exit criterion X1–X11) | C13 |
| `OldGold` | OG-00..OG-11 (OG-07 outage only) – old-gold receipt, inventory lot, accounting, metal credit; OG-09 branch scope, OG-10 cash payout limit across branches, OG-11 average cost = GL | C14a |
| `OldGold` (extended) | OG-12..OG-17 (+ OG-18 outage only) – old gold on the invoice (EX-1, EX-2, parallel invoices), balance returns in cash and gold (`OGR/`, `CMI/`), ledger rule and check C, permissions and scope | C14b |
| `Phase4Recon` (extended) | RC-08b – check C matched, drift detected and repaired | C14b |
| `Phase4Recon` (extended) | RC-08c – old-gold stock on its own account in check S (drift detected, repaired); RC-08d – check C never Matched without its mapping | G3-C14b follow-up |
| `Phase4Recon` (extended) | RC-08d changed – incomplete set-up, no activity: C Not applicable naming the missing slots; RC-08e – no mapping, no activity: Not applicable, a 21301 balance: Drift; RC-18 – an old-gold receipt paid at once by bank, no mapping: Drift | Check C not applicable (2026-12-27) |
| `OldGold` (extended) | OG-19 – cash payout limit with purchases and cash returns together across branches; OG-20 – old gold on an invoice made from an order; OG-18 – the failed gold return listed in check K's Sales source | G3-C14b follow-up |
| `CustomerReceipts` (extended) | CR-08 – the cash of every branch counts (B1 cash refuses B2 cash) | G3-C14b follow-up |
| `Posting` (Phase 2A, extended) | PE-12 – duplicate post / reverse forced into the race window (C13 fix 3) | G3-C14a hold |

Run: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/runtime/Invoke-RuntimeTests.ps1 [-Suite <name>] [-IncludeOutageTests]`.

## 10. Known limits and open items (at C13)

| # | Item | Owner / proposal |
|---|---|---|
| 1 | Client accountant's confirmation of the template accounts (O9) and of P4-Q8 / Q13 / Q15 / Q18 defaults | Client; mappings and settings, no redesign |
| 2 | Docker / Compose / CI / IIS wiring and the production gateway routes for the four services (D7, D-C3-3, D10) | Deployment work |
| 3 | Manual browser checklist `Phase4_C10b_Browser_Checklist.md` (TC-C10b-7) | User |
| 4 | R-C3-d: BR-03 / BR-04 (and suites entering rates for "now") can fail when a run crosses UTC midnight. R-C3-a, R-C3-b and R-C3-e were fixed at C4 (W18), R-C3-c closed at C8 | Test timing only; run again |
| 5 | Risks of C1–C3 closed: party re-read on a type change (FU-1) and the start-up migration job off in the runtime harness (FU-2) at C2; business date passed to the rate guard (R-C2-a) at C3; service-token callers of `accounts.tax.resolve` (R-C2-b) from C5 | Closed – kept for traceability |
| 6 | Fixed after C13 (user: "resolve all bugs"): `OperationalReconciliationRunner` now ends a run `Failed` (`reconciliation.unexpected_error`) on any unexpected error, as E-C13-3 did for the Phase 3 runner; and `EfOutboxUnitOfWork` discards the events queued for a commit that failed, so a later commit in the same scope no longer releases them (the run had been audited twice, once as if its unsaved result had been stored). RC-17 proves both | Closed |
| 7 | Phase 3 C12 (`Phase3Exit.Tests.ps1`, `Phase3_Reporting_Services.md`) explicitly deferred at G1-C13 (Z10) | Separate checkpoint after Phase 4 |
| 8 | Old-gold exchange (P4-Q20) | Included at G3-C13 (2026-12-26) → C14, `Phase4_C14_Task_Plan.md`. **C14a** (receipt, lot, accounting, metal balances) approved at G3-C14a 2026-12-26; **C14b** (invoice application, balance return, check C) approved at G3-C14b 2026-12-27 – C14 closed. Open: check C *Not applicable* fix (2026-12-27) awaiting approval; sales-return cash refund to a walk-in without a mobile (decision); accountant's confirmation of `Phase4_C14a_AverageCost_Example.md` and O-C14-1..3 |
| 9 | Stock balances computed from movements at query time (C12 R18); balance table to be revisited with production volumes | Later |

---

© 2026 NEXORA. All rights reserved.
