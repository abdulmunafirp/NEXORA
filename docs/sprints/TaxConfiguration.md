This file defines **Tax Configuration (GST)** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C2 (Sprint 17) |
| Service | Accounting Configuration (`acctcfg` schema, 7151 / 7152) – new tax tables, `TaxService` gRPC, REST, screens; App |
| Depends on | `Phase4_Overview.md` §4.4, `PartyMaster.md` §1.2 (party state code), `AccountingEventMapping.md` (tax-code dimension) |
| Decisions | P4-Q14 (tax owned by Accounting Configuration; category → HSN in Inventory), P4-Q15 (no GST on advances for goods – applied by Sales), refinement R2 (`tax_registrations` instead of organisation fields) |
| Status | Written 2026-12-14 – **approved 2026-12-14**. Physical design: `Phase4_Database_Design.md` §5. Seeded rates and HSN / SAC codes are **data to be confirmed by the client's accountant** before C2 closes |

---

## 1. Tax Configuration

### 1.1 Tax regions
The states and union territories of the GST system. They determine the place of supply and whether a supply is intra-state
(CGST + SGST / UTGST) or inter-state (IGST).

#### Key Entities
- **Tax region:** country, code (GST state code `01`–`38`, `97` Other Territory), name, **intra-state component** (`SGST` for
  states and UTs with a legislature, **`UTGST`** for union territories without one), active.

#### Workflow / Process
1. Seeded at start-up from the data file `Tax/gst-state-codes.json` (idempotent seeder, upsert by country + code). The file
   lists every current code, e.g. `04` Chandigarh (UTGST), `07` Delhi (SGST), `26` Dadra and Nagar Haveli and Daman and Diu
   (UTGST), `27` Maharashtra, `29` Karnataka, `32` Kerala, `33` Tamil Nadu, `35` Andaman and Nicobar Islands (UTGST),
   `36` Telangana, `37` Andhra Pradesh, `38` Ladakh (UTGST), `97` Other Territory.
2. `GET /api/v1/accounts/tax/regions` (`accounts.tax.view`) lists them; `TaxService.GetRegions` serves them to Party (cached).
3. Regions are global (not per company) and read-only on screens. A legal change (new code, merged territory) is made by
   updating the data file. The seeder deactivates removed codes and never deletes them.

#### Business Rules
- Code unique per country. A deactivated region stays valid on existing parties and documents, but new GSTINs with that code
  are refused (Party `party.state_mismatch`).

#### Table Design

TableName :tax_regions

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| country_code | ISO 3166-1 alpha-2 (`IN`) | char(2) | Yes | | |
| code | GST state code (unique per country) | varchar(10) | Yes | | |
| name | State / territory name | varchar(100) | Yes | | |
| intra_state_component | `SGST` / `UTGST` (check) | varchar(10) | Yes | `SGST` | |
| active | Usable on new GSTINs | boolean | Yes | true | |

### 1.2 Tax registrations (company and branch GSTIN)
The seller's own GST registration: one per state in which the company does business, assigned to the company or to a branch.

#### Key Entities
- **Tax registration:** company, unit (company itself or a branch / unit below it), GSTIN, region (from the GSTIN),
  registration type (`Regular` / `Composition`), legal name and trade name for printing, effective from / to, active.

#### Workflow / Process
1. `POST /api/v1/accounts/tax/registrations` (`accounts.tax.configure`) with unit, GSTIN, type, names and effective from.
2. `TaxService.GetRegistration(organizationId, unitId, date)` returns the registration of the unit, or of the nearest
   ancestor that has one (organisation hierarchy from the projection Accounting Configuration already keeps). No registration
   on the path → `tax.registration_missing`. Sales / Purchasing refuse taxable documents for that branch with this code.
3. Changes → `TaxRegistrationChangedV1` and audit (`Configuration`, `accounts.tax.registration.*`; GSTIN masked).

#### Business Rules
- GSTIN validated as in `PartyMaster.md` §1.2 (pattern, check character, active region). It is unique among active
  registrations of the company.
- At most one active registration per unit for overlapping dates. The effective-to date closes a registration (for example
  when the branch moves state). Registrations are never deleted.
- A `Composition` registration may not charge GST on sales: `TaxService.Resolve` returns no tax components and the flag
  `CompositionSeller` (the invoice prints "Composition taxable person, not eligible to collect tax").
- GSTIN values are masked in lists and audit; reveal through `GET …/registrations/{id}/gstin` (`accounts.tax.configure`, audited).
  The seller GSTIN is printed on invoices, so `TaxService.GetRegistration` returns it to service tokens.

#### Table Design

TableName :tax_registrations

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| unit_id | Company or unit the registration belongs to | uuid | Yes | | organizations (projection) |
| gstin | GSTIN (masked in lists) | varchar(15) | Yes | | |
| region_id | State / UT (from GSTIN characters 1–2) | uuid | Yes | | tax_regions |
| registration_type | `Regular` / `Composition` (check) | varchar(20) | Yes | `Regular` | |
| legal_name | Legal name for invoices | varchar(200) | Yes | | |
| trade_name | Trade name for invoices | varchar(200) | No | | |
| effective_from | First valid date | date | Yes | | |
| effective_to | Last valid date (null = open) | date | No | | |
| active | Record active | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

### 1.3 Tax codes and rates
A tax code names a GST rate (for example `GST3`). Its rate can change over time through dated versions.

#### Key Entities
- **Tax code:** company, code, name, kind (`Goods` / `Service`), treatment (`Taxable` / `Exempt` / `NilRated` /
  `NonGst`), active.
- **Tax rate version:** tax code, effective from, total GST rate %, cess rate % (optional).
  Components are derived, never entered separately: intra-state CGST = rate / 2 plus SGST or UTGST = rate / 2 (per the region);
  inter-state IGST = rate; cess on top when set.

#### Workflow / Process
1. On the first `TaxService` call or `POST /tax/codes/apply-template` (`accounts.tax.configure`), a company gets a copy of the
   seeded template `Tax/gst-template-in.json`:

   | Code | Name | Kind | Rate % | Typical use (accountant to confirm) |
   |---|---|---|---|---|
   | `GST3` | GST 3 % | Goods | 3 | Gold / silver jewellery, bullion (HSN 7113, 7108, 7106) |
   | `GST5` | GST 5 % | Service | 5 | Job work on jewellery (SAC 998892) |
   | `GST0_25` | GST 0.25 % | Goods | 0.25 | Rough diamonds / precious stones where applicable |
   | `GST18` | GST 18 % | Service | 18 | Repairs, other services, hallmarking if billed separately |
   | `GST12` | GST 12 % | Goods | 12 | Other goods |
   | `EXEMPT` | Exempt | Goods | 0 | Exempt supplies |
   | `NIL` | Nil rated | Goods | 0 | Nil-rated supplies |

2. `GET/POST/PUT /api/v1/accounts/tax/codes[/{id}]` (`accounts.tax.view` / `.configure`) maintains codes. New rates go through
   `POST /tax/codes/{id}/rates` with an effective-from date.
3. Every change → `TaxCodeChangedV1` (code id, version, effective from) and audit (`Configuration`, previous / new values).

#### Business Rules
- Code unique per company ignoring case; rate 0–100 with up to 4 decimals (`numeric(7,4)`); `Exempt` / `NilRated` / `NonGst`
  codes have rate 0 and produce no components.
- Rate versions: no two with the same effective-from date. A version whose effective date is today or earlier **cannot be
  changed or removed** (documents may already use it) → 409 `tax.rate_in_effect`. A future version may be edited or removed.
- A code used by an HSN / SAC code or an item category cannot be deactivated → 409 `tax.code_in_use`. Usage of a category is
  checked through Inventory gRPC from C3 on.
- Tax codes hold **no ledger accounts**. Output / input tax accounts come from the accounting-event mappings (components
  `CGST` / `SGST` / `UTGST` / `IGST` / `Cess`, optional tax-code dimension – `OperationalAccountingEvents.md`).

#### Table Design

TableName :tax_codes

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| code | Tax code (unique per company ignoring case) | varchar(30) | Yes | | |
| name | Display name | varchar(100) | Yes | | |
| kind | `Goods` / `Service` (check) | varchar(10) | Yes | | |
| treatment | `Taxable` / `Exempt` / `NilRated` / `NonGst` (check) | varchar(10) | Yes | `Taxable` | |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

TableName :tax_rate_versions

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| tax_code_id | Tax code | uuid | Yes | | tax_codes |
| effective_from | First date the rate applies (unique per code) | date | Yes | | |
| rate_percent | Total GST rate | numeric(7,4) | Yes | | |
| cess_percent | Cess rate on the taxable value | numeric(7,4) | No | | |
| created_by / created_at | Audit | | Yes | | |

### 1.4 HSN / SAC codes
Product (HSN) and service (SAC) classification printed on GST invoices and used for the GST summary.

#### Key Entities
- **HSN / SAC code:** company, code (4–8 digits), kind (`HSN` / `SAC`), description, default tax code, active.

#### Workflow / Process
1. Copied with the template: `7113` Articles of jewellery of precious metal (GST3), `7108` Gold, unwrought or semi-manufactured
   (GST3), `7106` Silver (GST3), `7102` Diamonds (GST0_25), `7103` Precious / semi-precious stones (GST0_25), `998892` Job work
   – jewellery manufacturing services (GST5), `998729` Repair services of other goods (GST18). Data to be confirmed by the
   accountant.
2. `GET/POST/PUT /api/v1/accounts/tax/hsn[/{id}]` (`accounts.tax.view` / `.configure`). Item categories (Inventory, C3) refer
   to an HSN / SAC code and may override its tax code.

#### Business Rules
- Code: digits only, 4–8 characters, unique per company. Kind `SAC` codes start with `99` (check). The default tax code must
  have the matching kind (Goods for HSN, Service for SAC) → 400 `tax.hsn_kind_mismatch`.
- Deactivation is refused while an active item category uses the code (Inventory gRPC from C3) → 409 `tax.hsn_in_use`.

#### Table Design

TableName :hsn_codes

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id | Company | uuid | Yes | | organizations (projection) |
| code | HSN / SAC code (unique per company) | varchar(8) | Yes | | |
| kind | `HSN` / `SAC` (check) | varchar(3) | Yes | | |
| description | Description printed on invoices | varchar(300) | Yes | | |
| default_tax_code_id | Default tax code | uuid | Yes | | tax_codes |
| active | Selectable | boolean | Yes | true | |
| audit columns, xmin | | | Yes | | |

### 1.5 Tax resolution (`TaxService.Resolve`)
The only place where GST is calculated. Sales and Purchasing call it at save and at posting, and print what it returns.

#### Workflow / Process
1. Request: `organizationId`, `sellerUnitId` (the branch that sells or, for purchases, the branch that buys), `documentDate`,
   `direction` (`Outward` sales / `Inward` purchases), `counterpartyStateCode` (nullable), `counterpartyRegistrationType`,
   and `lines[]` (`lineRef`, `taxCodeId` or `hsnCode`, `taxableAmount`).
2. TaxService:
   a. finds the own registration (§1.2) → own state; `CompositionSeller` for outward supplies of a Composition registration;
   b. determines **inter-state**: counterparty state present and ≠ own state, or counterparty `Overseas` → IGST. Counterparty
      state empty (walk-in, unregistered consumer) → place of supply = own state → intra-state;
   c. per line: tax code (given, or the HSN's default) and the rate version in force on `documentDate`;
   d. groups the taxable amounts **by tax code** (setting `tax.rounding.level` = `Document`, default) and computes each
      component: CGST and SGST / UTGST = taxable × rate / 2, IGST = taxable × rate, cess = taxable × cess rate – each **rounded
      to 2 decimals, `MidpointRounding.AwayFromZero`**. With `Line`, the same is done per line;
   e. spreads the document-level component amounts back to the lines in proportion to their taxable amounts (largest-remainder
      method, so Σ lines = document total), for the HSN summary and returns.
3. Response: `interState`, own registration (GSTIN, legal / trade name, state), per tax code and per line: tax code, HSN,
   rate, components `[{ component, ratePercent, amount }]`, totals, and `rateVersionIds` (stored on the document, so posting can
   detect a change – `Phase4_Overview.md` §4.4).
4. Errors: `tax.registration_missing`, `tax.code_unknown`, `tax.rate_missing` (no version in force on the date),
   `tax.hsn_unknown` → `FailedPrecondition` with the code; Accounting Configuration unavailable → callers answer 503.

#### Business Rules
- **Worked example (client invoice, test TX-10):** own state 32 (Kerala), walk-in customer (no state) → intra-state; one line
  group GST3 taxable ₹1,78,315.20 → CGST 1.5 % = 2,674.728 → **₹2,674.73**, SGST 1.5 % → **₹2,674.73**; total tax ₹5,349.46.
  The same invoice to a customer in state 29 → IGST 3 % = **₹5,349.46**.
- Union territory without legislature as own state (e.g. 04 Chandigarh) → components CGST + **UTGST**.
- No GST on advances for goods (P4-Q15) – Sales does not call Resolve for booking advances. Service advances follow the
  tax code when that rule is added (later).
- Out of scope in Phase 4: reverse charge, zero-rated exports under LUT, e-invoice / IRN, TCS / TDS (plan §1.3). Overseas
  counterparties are handled as IGST and flagged `ExportTreatmentReview` in the response.
- Resolve writes nothing. It is deterministic for the same input and configuration.

#### Table Design
No new table (the setting `tax.rounding.level` is in the Configuration catalogue: Enum `Document` / `Line`, default `Document`,
scope Organisation).

### 1.6 API, gRPC, events, screens

#### Workflow / Process
- REST (gateway `/api/v1/accounts/tax/{everything}`): `regions`, `registrations` (+ `/gstin` reveal), `codes` (+ `/rates`,
  `/apply-template`), `hsn`, `POST /tax/resolve-preview` (`accounts.tax.view`; same as the gRPC, for the screen's test panel).
- gRPC `TaxService` (`Protos/accounts/v1/tax_service.proto`): `GetRegions`, `GetRegistration`, `Resolve`, `GetCodes`
  (service token `accounts.tax.resolve`, or user token with `accounts.tax.view`).
- Events: `TaxCodeChangedV1`, `TaxRegistrationChangedV1` (Reporting projection in C12; audit).
- Screens (Accounts menu, help per screen):

| Route | Screen | Highlights |
|---|---|---|
| `/accounts/tax-codes` | Tax codes | Tabs **Tax codes** (rate history, add future rate), **HSN / SAC**, **States** (read-only regions); "Apply GST template" when empty; **Test panel**: pick branch, counterparty state, tax code, amount → components |
| `/accounts/tax-registrations` | Tax registrations | Company / branch GSTINs, effective dates, masked GSTIN with reveal |

#### Business Rules
- Permissions: `accounts.tax.view`, `accounts.tax.configure`, `accounts.tax.resolve` (service-token only: `nexora-sales`,
  `nexora-purchasing`, `nexora-party` for regions, `nexora-reporting`).
- Every configuration change is audited. Viewing is not.

### 1.7 Acceptance criteria (`TaxConfiguration.Tests.ps1`)

| Id | Criterion |
|---|---|
| TX-01 | Regions seeded idempotently; UTGST territories flagged; rerunning the seeder changes nothing |
| TX-02 | Registration: GSTIN validation, one active per unit and date range, nearest-ancestor resolution, `tax.registration_missing` |
| TX-03 | Template copy per company; codes unique; HSN / SAC kind checks |
| TX-04 | Rate versions: in-effect versions immutable (409); future version editable; Resolve picks the version by document date |
| TX-05 | Intra-state → CGST + SGST; UT without legislature → CGST + UTGST; inter-state and overseas → IGST |
| TX-06 | Walk-in / unregistered without state → intra-state |
| TX-07 | Composition seller → no outward tax, flag set |
| TX-08 | Document-level rounding with proportional line spread: Σ line components = document components |
| TX-09 | Exempt / nil / non-GST lines produce no components |
| TX-10 | Client invoice example: ₹1,78,315.20 → CGST ₹2,674.73 + SGST ₹2,674.73; inter-state IGST ₹5,349.46 |
| TX-11 | Permissions on every endpoint (403 audited); GSTIN masked and reveal audited; Accounting Configuration down → caller 503 (outage test) |

## As-built (C2, 2026-12-18)

Implemented as planned in `docs/implementation/Phase4_C2_Task_Plan.md` (T1–T14 approved at G1-C2). Points where the build differs from or adds to the plan:

| # | As built | Reason |
|---|---|---|
| AB-1 | One Redis entry per company, `nexora:acctcfg:tax:{org}`, holds codes, HSN / SAC codes and registrations together; it is removed after every committed change and read from the database when Redis fails | One read per resolution; one key to invalidate |
| AB-2 | Extra endpoint `GET /api/v1/accounts/tax/units` (`accounts.tax.view`): the active company first, then every unit below it | Company / branch picker of the registration form and the test panel |
| AB-3 | Gateway route `accounts-tax` (`ocelot.Development.json`) accepts GET, POST, PUT and DELETE (it was GET only in C1) | The configuration endpoints write |
| AB-4 | Resolution problems answer REST 422 and gRPC `FailedPrecondition` with the detail `"<code>: <message>"` | Same `DomainException` codes on both paths |
| AB-5 | The database guard on `tax_rate_versions` (P0001) is a backstop only; the API answers 409 `tax.rate_in_effect` before it is reached | The application uses the company's date (`general.time-zone`) |
| AB-6 | Screens: Accounts → Tax codes (tabs Tax codes with rate history, HSN / SAC, States, Test panel) and Accounts → Tax registrations; menu icons `PercentageOutlined` and `SafetyCertificateOutlined` | §1 screens |
| AB-7 | Runtime tests TX-00..TX-12 (`tests/runtime/TaxConfiguration.Tests.ps1`), GrpcProbe command `tax`; the restart check of the state seeding (TX-01) runs inside the outage test TX-12 | No unit tests (CLAUDE.md §8) |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode GST rates, state codes, HSN / SAC codes or tax accounts in business logic; they are data (seed files) and configuration
- `TaxService.Resolve` is the only GST calculation; Sales, Purchasing and the App must not compute tax themselves
