This file defines **Inventory Masters** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C3 (Sprint 18) |
| Service | **Inventory (new)** – `Api/src/Services/Inventory`, HTTP 7221 / gRPC 7222, database `nexora_inventory` / schema `inventory`, runtime role `nexora_inventory_app`; App *Inventory* menu |
| Depends on | `Phase4_Overview.md` §4, `TaxConfiguration.md` §1.3–§1.4 (tax codes, HSN / SAC), `PartyMaster.md` (job-worker parties for karigar locations), organisation projection (2A) |
| Decisions | P4-Q2 (Inventory service), P4-Q11 (making charge per gram, category option fixed / % of metal), P4-Q14 (category → HSN in Inventory), P4-Q17 (HUID categories), P4-Q23 (design number format), P4-Q24 (ports, database) |
| Status | Written 2026-12-18 – **approved 2026-12-18** (G1-C3). Physical design: `Phase4_Database_Design.md` §8. Seeded metals, purities and categories are **data to be confirmed by the client** |

---

## 1. Inventory Masters

### 1.1 Inventory service
The service that will hold the jewellery stock (C4) and the board rates (`BoardRates.md`). C3 builds the service and its reference data.

#### Workflow / Process
1. Built from the service template (Clean Architecture, 4 projects; outbox / inbox, retry + DLQ, migrations and seeders at start-up,
   health, OpenAPI, OpenTelemetry). It runs as the runtime role `nexora_inventory_app` (no TRUNCATE; DELETE only where stated).
2. At start-up it registers its permission and settings catalogues (`PermissionCatalogRegisteredV1`, settings catalogue) and keeps
   the organisation projection (`OrganizationCreated/Updated/StatusChangedV1`, back-fill through `OrganizationService`).
3. Its service client `nexora-inventory` (Identity) calls Accounting Configuration (`TaxService.GetCodes`), Party
   (`PartyLookup.Get`), User Administration (organisation back-fill) and Configuration (settings) with a service token.
4. Gateway upstream `/api/v1/inventory/{everything}`. Ports, connection strings and limits come from configuration.

### 1.2 Metals and purities
The precious metals the business trades and the purities (karats / fineness) in which each is sold.

#### Key Entities
- **Metal:** company, code (`XAU` gold, `XAG` silver, `XPT` platinum), name, weight unit (`g`), active.
- **Purity:** metal, code (`24K`, `22K`, `18K`, `14K`, `999`, `995`, `925`), name, **purity %** (`numeric(7,4)`: 99.9000, 91.6000,
  75.0000, 58.5000), **rate basis** flag (exactly one active basis purity per metal), **rate mode** (`Derived` / `Manual`, see
  `BoardRates.md` §1.2), sort order, active.

#### Workflow / Process
1. `POST /api/v1/inventory/apply-template` (`inventory.master.configure`) copies the data file `Inventory/inventory-template-in.json`
   into the active company: metals gold and silver, their purities (gold 24K 99.9 basis, 22K 91.6, 18K 75.0, 14K 58.5; silver 999
   basis, 925 92.5) and the categories of §1.3. Existing codes (case ignored) are skipped and listed in the answer. Idempotent,
   audited once (`inventory.template-applied`). The screens show "Apply inventory template" while the company has no metals.
2. `GET/POST/PUT /api/v1/inventory/metals[/{id}]`, `…/metals/{id}/status`, `GET/POST/PUT /api/v1/inventory/purities[/{id}]`,
   `…/purities/{id}/status` (`inventory.master.view` / `.configure`).

#### Business Rules
- Codes unique per company ignoring case (metal) and per metal ignoring case (purity) → 409 `inventory.code_duplicate`.
- Purity % greater than 0 and at most 100 (4 decimals) → 400 `inventory.purity_invalid`.
- Exactly one active **basis** purity per metal: marking a purity as basis clears the flag on the old one in the same transaction;
  the basis purity cannot be deactivated or set to `Manual` → 409 `inventory.basis_required`.
- Purity % of a purity **used by a board rate** cannot change (derived rates and fine weights depend on it) → 409
  `inventory.purity_in_use`; create a new purity instead. Stock usage (C4) is added to the same check.
- A metal cannot be deactivated while it has an active purity or an active category uses it → 409 `inventory.metal_in_use`.
- Never deleted; deactivated rows stay valid on existing rates and stock.

#### Table Design

TableName :metals

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| code | Metal code (unique per company ignoring case) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| weight_unit | Unit of weight (`g`) | varchar(10) | Yes | `g` | |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

TableName :purities

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| metal_id | Metal | uuid | Yes | | metals |
| code | Purity code (unique per metal ignoring case) | varchar(30) | Yes | | |
| name | Display name (`22 Karat`) | varchar(100) | Yes | | |
| purity_percent | Fineness in % | numeric(7,4) | Yes | | |
| is_rate_basis | Rate-basis purity of the metal | boolean | Yes | false | |
| rate_mode | `Derived` / `Manual` (check) | varchar(10) | Yes | `Derived` | |
| sort_order | Order on screens | integer | Yes | 0 | |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

### 1.3 Item categories
How the business groups what it sells and buys. A category carries the pricing, tax and hallmarking defaults that the order,
invoice and bill screens fill in (client screens: making ₹650/g and wastage 8 % on the order, GST default by category on the bill).

#### Key Entities
- **Item category:** company, code, name, **kind** (`Jewellery` – tracked by piece / `Metal` – tracked by weight and purity /
  `Stone` / `Service`), default metal and purity, **making basis** (`PerGram` / `Fixed` / `PercentOfMetal`, P4-Q11) and making
  value, **wastage %**, **hallmark charge** per piece, **HUID required** flag, **HSN / SAC code**, optional **tax code override**,
  sort order, active.

#### Workflow / Process
1. The template creates: `NECKLACE` Necklaces, `CHAIN` Chains, `RING` Rings, `BANGLE` Bangles, `EARRING` Earrings (Jewellery, gold
   22K, making PerGram 650, wastage 8 %, hallmark 45, HUID required, HSN 7113), `BULLION` Fine Gold / Bullion (Metal, gold 24K,
   HSN 7108), `OLDGOLD` Old Gold (Metal, gold 22K, HSN 7113), `SILVER` Silver articles (Jewellery, silver 925, HSN 7106),
   `STONE` Precious stones (Stone, HSN 7103), `JOBWORK` Job work (Service, SAC 998892), `REPAIR` Repairs (Service, SAC 998729).
   All values are data for the client to confirm; a template category whose HSN / SAC code is missing in the company is created
   without it and listed in the answer as "needs HSN / SAC".
2. `GET/POST/PUT /api/v1/inventory/categories[/{id}]`, `…/{id}/status`, `GET …/categories/export`
   (`inventory.master.view` / `.configure`).
3. Every change → `ItemCategoryChangedV1` (category id, code, kind, HSN / SAC code, tax code id, active, change) and audit
   (`Configuration`, `inventory.category.*`, previous / new values). Accounting Configuration keeps the HSN / tax-code usage from
   this event (§1.6).

#### Business Rules
- Code unique per company ignoring case → 409 `inventory.code_duplicate`.
- `Jewellery` and `Metal` categories need a default metal and purity of that metal (active) → 400 `inventory.purity_invalid`;
  `Stone` and `Service` have none.
- Making value ≥ 0; `PercentOfMetal` ≤ 100; wastage % between 0 and 100 (2 decimals); hallmark charge ≥ 0 → 400
  `inventory.pricing_invalid`. `Service` categories carry no wastage or hallmark charge.
- HSN / SAC code: must exist and be active in the company's tax configuration (`TaxService.GetCodes`); `Service` needs a SAC code,
  the other kinds an HSN code → 400 `inventory.hsn_invalid`. The tax code override must be active and of the matching kind →
  400 `inventory.tax_code_invalid`. Accounting Configuration unavailable → **503 `dependency_unavailable`**, nothing saved.
- HSN / SAC is optional on save (a company may set up tax later); Sales and Purchasing refuse a taxable line whose category has
  none (C5 / C8).
- HUID required only for `Jewellery` (P4-Q17 – replaces the setting list `inventory.huid.required-categories`, deviation
  IM-D1). The rule is enforced at sale (C9).
- A category cannot be deactivated while active designs use it → 409 `inventory.category_in_use` (stock usage added in C4).
- The accounting dimension for event mappings is the **category itself** (code); no account or role is stored on the category
  (plan §8.2, deviation IM-D2).

#### Table Design

TableName :item_categories

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| code | Category code (unique per company ignoring case) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| kind | `Jewellery` / `Metal` / `Stone` / `Service` (check) | varchar(10) | Yes | | |
| metal_id | Default metal | uuid | No | | metals |
| purity_id | Default purity | uuid | No | | purities |
| making_basis | `PerGram` / `Fixed` / `PercentOfMetal` (check) | varchar(15) | Yes | `PerGram` | |
| making_value | ₹ per g, ₹ per piece or % | numeric(19,4) | Yes | 0 | |
| wastage_percent | Wastage / value addition % | numeric(7,4) | Yes | 0 | |
| hallmark_charge | Hallmarking charge per piece | numeric(19,4) | Yes | 0 | |
| huid_required | HUID needed before sale | boolean | Yes | false | |
| hsn_code | HSN / SAC code (logical reference) | varchar(8) | No | | acctcfg.hsn_codes |
| tax_code_id | Tax code override (logical reference) | uuid | No | | acctcfg.tax_codes |
| sort_order | Order on screens | integer | Yes | 0 | |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

### 1.4 Designs
The design catalogue referenced on custom-order lines (client screen: design ref `YOA-D-…`).

#### Key Entities
- **Design:** company, code (generated from `numbering.design.format`, default `YOA-D-{SEQ:5}`, or typed), name, category,
  estimated net weight range (min / max g), optional making / wastage overrides, notes, active.

#### Workflow / Process
1. `GET/POST/PUT /api/v1/inventory/designs[/{id}]`, `…/{id}/status`, `GET …/designs/lookup?q=` (type-ahead),
   `GET …/designs/export` (`inventory.master.view` / `.configure`).
2. Code blank on create → next number from the format through `design_code_sequences` (row lock, gaps harmless – like party codes,
   DB-2); a typed code is accepted when unique.
3. Design images are attached through the Document service (§1.9, built 2026-12-27; planned in C3 for after C5, decision C1 K3).

#### Business Rules
- Code unique per company ignoring case → 409 `inventory.code_duplicate`; category must be an active `Jewellery` category → 400
  `inventory.category_invalid`.
- Weight range: min ≥ 0, max ≥ min (3 decimals) → 400 `inventory.weight_invalid`. Overrides follow the category rules (§1.3).
- Audited (`inventory.design.*`). Never deleted.

#### Table Design

TableName :designs

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| code | Design code (unique per company ignoring case) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| category_id | Category | uuid | Yes | | item_categories |
| est_net_weight_min, est_net_weight_max | Estimated net weight range (g) | numeric(12,3) | No | | |
| making_value | Making override (category basis) | numeric(19,4) | No | | |
| wastage_percent | Wastage override | numeric(7,4) | No | | |
| notes | Notes | varchar(500) | No | | |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

TableName :design_code_sequences

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| organization_id | Company (primary key) | uuid | Yes | | organizations (projection) |
| next_value | Next sequence value | bigint | Yes | 1 | |

### 1.5 Warehouses and locations
Where stock is kept: per branch a warehouse with locations such as showroom, counter, safe, and the job-work locations of the
karigars.

#### Key Entities
- **Warehouse:** company, **unit** (branch), code, name, active.
- **Location:** warehouse, code, name, **type** (`Showroom` / `Counter` / `Safe` / `Karigar` / `InTransit` / `Melting`), party
  (job-worker party for `Karigar` locations), active.

#### Workflow / Process
1. `GET/POST/PUT /api/v1/inventory/warehouses[/{id}]`, `…/{id}/status`, `GET/POST/PUT /api/v1/inventory/locations[/{id}]`,
   `…/{id}/status` (`inventory.master.view` / `.configure`).
2. Creating a warehouse also creates its `InTransit` location (code `TRANSIT`), used by branch transfers (C4).
3. `Karigar` locations are created here or on demand by Purchasing when metal is first issued to a karigar (C7, through the same
   application command).

#### Business Rules
- Warehouse code unique per company, location code unique per warehouse (case ignored) → 409 `inventory.code_duplicate`.
- The warehouse unit must be the company or a unit below it (organisation projection) → 400 `inventory.unit_invalid`.
- A `Karigar` location needs an active party of supplier type `JobWorker` (`PartyLookup.Get`), at most one active per party and
  warehouse → 400 `inventory.party_invalid` / 409 `inventory.location_duplicate`. Party unavailable → 503. Other types have no party.
- One `InTransit` location per warehouse (created automatically, cannot be deactivated while its warehouse is active).
- Deactivation is refused while stock is held there (check added in C4) → 409 `inventory.location_in_use`.
- **Branch scope:** warehouses and locations carry the unit; branch-scoped users list and edit only their branch's rows
  (`IUnitScoped`, 404 for others).

#### Table Design

TableName :warehouses

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| unit_id | Branch / unit | uuid | Yes | | organizations (projection) |
| code | Warehouse code (unique per company ignoring case) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

TableName :locations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| warehouse_id | Warehouse | uuid | Yes | | warehouses |
| unit_id | Branch (copied from the warehouse, for scope filters) | uuid | Yes | | organizations (projection) |
| code | Location code (unique per warehouse ignoring case) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| type | `Showroom` / `Counter` / `Safe` / `Karigar` / `InTransit` / `Melting` (check) | varchar(10) | Yes | | |
| party_id | Job-worker party (Karigar only, logical reference) | uuid | No | | party.parties |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

### 1.6 Tax usage in Accounting Configuration
`TaxConfiguration.md` §1.3–§1.4 refuse deactivating a tax code or HSN / SAC code that an active item category uses
(`tax.code_in_use`, `tax.hsn_in_use`). Accounting Configuration keeps a small usage projection `acctcfg.tax_code_usages`
(category id, organisation, HSN / SAC code, tax code id, active) fed by `ItemCategoryChangedV1` (inbox, idempotent, last event per
category wins by `occurred_at`). Its deactivation checks read it. No call from Accounting Configuration to Inventory is needed.

### 1.7 API, gRPC, events, screens

#### Workflow / Process
- REST (gateway `/api/v1/inventory/{everything}`): `apply-template`, `metals`, `purities`, `categories`, `designs`, `warehouses`,
  `locations` (lists with the shared list conventions and exports), `form/*` option endpoints under `inventory.master.view`.
- gRPC `CategoryLookup` (`Protos/inventory/v1/category_lookup.proto`): `GetCategories(org, ids?)` returns categories with their
  defaults, metal / purity codes and purity % (service token `inventory.master.view`, or user token). Used by Sales and Purchasing
  (C5 / C8).
- Events: `ItemCategoryChangedV1` (Accounting Configuration usage, Reporting C12); audit through `AuditRecordedV1`.
- Screens (new top-level menu **Inventory**, order after *Masters*; help per screen):

| Route | Screen | Highlights |
|---|---|---|
| `/inventory/metals` | Metals and purities | Metals list; purities per metal with %, basis flag, rate mode; "Apply inventory template" when empty |
| `/inventory/categories` | Item categories | Kind, defaults (metal / purity), making basis and value, wastage, hallmark, HUID, HSN / SAC picker (from Tax codes), tax override |
| `/inventory/designs` | Designs | Code, category, weight range, overrides; generated code shown after save |
| `/inventory/locations` | Warehouses and locations | Warehouses per branch; locations by type; karigar picker (job-worker parties) |

#### Business Rules
- Permissions: `inventory.master.view`, `inventory.master.configure`.
- Settings: `numbering.design.format` (NumberingFormat, `YOA-D-{SEQ:5}`).
- Masters are company-level except warehouses / locations (branch-scoped). Every configuration change is audited; viewing is not.

### 1.8 Acceptance criteria (`InventoryMasters.Tests.ps1`)

| Id | Criterion |
|---|---|
| IM-00 | Service healthy through the gateway; tables, checks and indexes present; catalogues registered; runtime role has no TRUNCATE |
| IM-01 | Template applies metals, purities and categories once; a second apply changes nothing; missing HSN codes are reported, not failed |
| IM-02 | Metals / purities: duplicate codes 409; purity % range 400; one basis per metal; basis cannot be deactivated or set Manual; purity % locked once a board rate uses it |
| IM-03 | Categories: kind rules, pricing ranges, HSN / SAC validated against the company's tax configuration (unknown, inactive, SAC on goods → 400); Accounting Configuration stopped → 503 and nothing saved (outage) |
| IM-04 | Tax usage: deactivating a tax code or HSN code used by an active category → 409 in Accounting Configuration; after the category is deactivated or changed the deactivation succeeds |
| IM-05 | Designs: generated codes from the format, typed code accepted, duplicates 409, category and weight rules |
| IM-06 | Warehouses / locations: unit outside the company 400; `TRANSIT` created with the warehouse; karigar location needs a job-worker party (customer party 400); branch-scoped user sees only the branch's rows |
| IM-07 | Permissions on every endpoint and RPC (403 / PermissionDenied audited); changes audited with previous / new values; `ItemCategoryChangedV1` published |
| IM-10 | Main categories: template groups, codes, status and in-use rules, assignment (active only), names on categories and designs, order, permissions, audit, image |
| IM-09 | Images on designs and categories: thumbnails (≤ 256 px, upright, newest per record), images only, permissions, no download record for thumbnails, removal deletes both files |
| IM-08 (outage) | Inventory stopped → inventory endpoints 503 through the gateway; other services unaffected; after the restart nothing is lost (queued `ItemCategoryChangedV1` applied) |

### 1.9 Images of designs and item categories (2026-12-27)
Requested by the user: pictures on designs and item categories with thumbnails in the lists, reusing the Document service
(`DocumentManagement.md` §6) instead of a separate upload.

- **Owner types:** `inventory.design` and `inventory.category`, owner id = the record. Inventory answers `DocumentOwner`
  (`CheckAccess`, `FilterViewable`) for the caller's company; user tokens only.
- **Permissions:** view with `inventory.master.view`; attach and remove (with a reason) with `inventory.master.configure`. An
  inactive company keeps its images but cannot change them (409 `document.owner_status`). Inactive designs and categories may be
  given images, as they may be edited.
- **Files:** PNG or JPEG, the company's size limit, at most 20 per record, virus check before anything is shown.
- **Screens:** the lists show the newest image as a thumbnail (screen only, not in exports); the drawers have an *Images* area
  with previews, upload, download and removal. For a new record *Add images* saves it first and keeps the drawer open.
- **Configuration:** the Document service needs `Documents:OwnerServices:"inventory."` = the Inventory gRPC address.
- No table or event changes in Inventory.

### 1.10 Main categories and subcategories (2026-12-27)
Requested by the user: two levels, e.g. *Gold* → Chains, Necklaces, Bangles and *Diamond* → Chains, Necklaces, Bangles.

- **Main category:** company, code, name, sort order, active. It only groups. The item categories of §1.3 are the
  **subcategories**: they keep kind, metal, purity, making, wastage, hallmark, HUID and tax, so *Gold › Chains* and
  *Diamond › Chains* are priced separately. Diamond jewellery still has a metal and purity (the setting). No third level.
- Designs, stock, orders, invoices, bills and job work keep pointing to the subcategory; stored documents do not change.
- **API:** `GET/POST/PUT /api/v1/inventory/main-categories[/{id}]`, `…/{id}/status` (`inventory.master.view` / `.configure`);
  `mainCategoryId` on the category input; main category code / name on categories, name on designs and on the category options of
  Sales, Purchasing and stock; `CategoryLookup.ItemCategory.main_category_name` (new field 18).
- **Rules:** code unique per company ignoring case → 409 `inventory.code_duplicate` (category codes are a separate list, but also
  unique in the company: `GOLD-CHAIN`, `DIA-CHAIN`); a chosen main category must be active and of the company → 400
  `inventory.main_category_invalid`; not deactivated while it has active subcategories → 409 `inventory.main_category_in_use`;
  the main category is optional (*Not grouped*). Audited `inventory.main-category.*`. Never deleted.
- **Template:** creates `GOLD`, `DIAMOND`, `SILVER`, `METAL`, `STONE`, `SERVICE` and places its categories below them. Diamond
  starts without subcategories: their pricing is the client's decision. Existing categories are never changed by the template, so
  companies that already have categories assign them by hand.
- **Screens:** *Item categories* has the tabs *Subcategories* and *Main categories*; a design chooses the main category, then the
  subcategory; category drop-downs show *Gold › Chains*. Main categories may carry images (owner type `inventory.main-category`).
- **Reports:** filters and totals by main category and subcategory – `OperationalReports.md` §2.9. A changed code, name or order publishes
  `MainCategoryChangedV1`.

TableName :main_categories

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| code | Code (unique per company ignoring case, `ux_main_categories_code_ci`) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| sort_order | Order on screens | integer | Yes | 0 | |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

`item_categories.main_category_id` (uuid, optional) → `main_categories` (migration `MainCategories`).

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode metals, purities, categories, pricing defaults, HSN / SAC codes or number formats in business logic; they are data (template file) and configuration
- Inventory never computes tax; it stores the category's HSN / SAC and tax code, and `TaxService.Resolve` calculates
