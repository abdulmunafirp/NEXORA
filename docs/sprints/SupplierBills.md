This file defines **Supplier Bills** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – C5 (Sprint 19); §2 *Purchase returns*: C6, sub-checkpoint **C6b** (`Phase4_C6_Task_Plan.md` Z1) |
| Service | **Purchasing (new)** – `Api/src/Services/Purchasing`, ports 7231 / 7232, database `nexora_purchasing` / schema `purchasing`; changes in Inventory, Accounting Configuration, Accounting Engine, Document, Identity, Workflow, User Administration; App *Purchasing* menu |
| Depends on | `Phase4_Overview.md` §4, `PartyMaster.md` (suppliers, karigars, terms, `PartyLookup`), `TaxConfiguration.md` (`TaxService.Resolve`, registrations), `InventoryMasters.md` (categories, purities, locations, `CategoryLookup`), `BoardRates.md` (`RateService`), `StockManagement.md` (receipts, lots, pool, category lines on accounting events), `AccountingEventMapping.md`, `ApprovalWorkflow.md`, `DocumentManagement.md`, `FinancialPeriods.md` (`PeriodService`) |
| Client screen | `docs/Customer/SuppliersBill.png` – *New supplier bill* |
| Decisions | P4-Q2 (Purchasing service), P4-Q8 (GL treatment – approved 2026-12-20), P4-Q14 (tax owner), P4-Q22 (no PO / GRN: the bill is the receipt), P4-Q23 (number formats); C5 decisions Y1–Y23 in `Phase4_C5_Task_Plan.md` §7 |
| Status | §1 written 2026-12-19, **approved 2026-12-19 (G1-C5)**, physical design `Phase4_Database_Design.md` §12–§13. **§2 Purchase returns written 2026-12-19, approved 2026-12-19 (G1-C6)**, physical design §14–§15 |
| Not in this file | Supplier payments, early discount, allocation by document ref (`SupplierPayments.md`, C6a); job work and the karigar metal account (`KarigarJobWork.md`, C7); purchase register and GST summary (C12); reverse charge and import IGST (plan §1.3) |

---

## 1. Supplier Bills

### 1.1 Purchasing service
The service that holds what the business buys: supplier bills (C5), supplier payments and purchase returns (C6), job work and
the karigar metal account (C7).

#### Workflow / Process
1. Built from the service template like Inventory (Clean Architecture, 4 projects; outbox / inbox, retry + DLQ, migrations and
   seeders at start-up, health, OpenAPI, OpenTelemetry). It runs as the runtime role `nexora_purchasing_app` (no TRUNCATE; DELETE only on the lines of a draft bill, guarded by a
   trigger – as C4 draft stock lines).
2. At start-up it registers its permission and settings catalogues and keeps the organisation projection
   (`OrganizationCreated/Updated/StatusChangedV1`, back-fill through `OrganizationService`).
3. Its service client `nexora-purchasing` (Identity) calls Party (`PartyLookup`), Accounting Configuration (`TaxService`,
   `PeriodService`), Inventory (`CategoryLookup`, `RateService`), User Administration (organisation back-fill) and Configuration
   (settings) with a service token. For user requests the user's token is forwarded where the called service checks the user.
4. Gateway upstream `/api/v1/purchasing/{everything}`. Ports, connection strings, call deadlines and limits come from configuration.
5. gRPC server: `DocumentOwner.CheckAccess` for attachments of supplier bills (§1.6).

### 1.2 Supplier bill (header)

#### Key Entities
- **Supplier bill:** company, branch, supplier / karigar (party), **supplier bill no.** (the supplier's own number), **bill date**,
  due date, receiving location, tax summary, round-off, totals, our **number** (assigned at posting) and draft reference, status,
  approval fields, accounting status and journal, stock receipt reference, attachment count, note, party snapshot (posting).

#### Workflow / Process
1. The *New supplier bill* drawer (client screen) opens a new draft: supplier / karigar, supplier bill no., bill date (default
   today in the company's time zone), **GST %** (shown, see §1.4), **scanned bill** (attach PDF / image), line grid, *Add line*,
   the board-rate hint, the bill total with GST at the bottom, *Cancel*, **Save draft** and **Post bill**.
2. `POST /api/v1/purchasing/bills` creates a draft (`purchasing.bill.create`); `PUT …/bills/{id}` changes it (row version);
   `POST …/bills/{id}/cancel` cancels a draft; `POST …/bills/preview` computes weights, tax and totals without saving.
3. **Post bill** = save + `POST …/bills/{id}/post` (`purchasing.bill.post`). The bill is re-checked (§1.7), submitted for approval
   and posted when the approval is complete (§1.8).
4. Lists (`GET …/bills`, shared list conventions: search, filters by status / branch / supplier / date, sort, paging), detail
   (`GET …/bills/{id}`) and export (`purchasing.bill.export`).

#### Business Rules
- **Supplier:** party type `Supplier` or `Both`, active, allowed for the bill's branch (party branch restriction), and with a
  payable control account → otherwise 400 `purchasing.supplier_invalid` (field `partyId`) or 422 `party.inactive`. Karigars are
  suppliers of type `JobWorker`; the drop-down shows every supplier type and marks karigars.
- **Supplier bill no.:** required, 1–40 characters; unique per company + supplier + financial year of the bill date among bills
  that are not `Cancelled` or `Rejected`, compared ignoring case and spaces → 409 `purchasing.supplier_bill_duplicate`.
- **Bill date:** not in the future (company date); its financial year must exist (`PeriodService`) → 422 `period.not_found`.
  The Accounting Engine refuses posting into a closed period; Purchasing checks the period status at posting and answers
  422 `period.not_open` before anything is numbered.
- **Due date:** default bill date + the supplier's credit days (party terms); editable, not before the bill date.
- **Receiving location:** required when the bill has a stock line (§1.3); an active location of the bill's branch whose type is
  not `Karigar`, `InTransit` or `Melting` → 400 `purchasing.location_invalid`.
- **Round-off:** an amount the user enters so the total equals the supplier's printed total; |round-off| ≤ setting
  `purchasing.bill.max-round-off` (default 1.00) → 400 `purchasing.round_off_invalid`. Not part of any line or stock cost.
- A bill has 1–200 lines. Drafts may be saved incomplete only in the header fields the rules above do not require at save:
  every rule is checked at save; the attachment rule only at posting.
- Branch: the user's branch scope decides which branches may be chosen (`IUnitScoped`); the supplier itself is company-level.

#### Table Design

TableName :purchase_bills

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| organization_id, unit_id | Company, branch | uuid | Yes | | organizations (projection) |
| party_id | Supplier / karigar (Party id = Engine party id) | uuid | Yes | | Party service |
| party_name, party_code | Name and code at the last save (lists) | varchar(200) / varchar(30) | Yes | | |
| party_gstin, party_state_code, party_registration_type, party_address | Snapshot taken at posting (§4.3 of the overview) | varchar(15) / varchar(2) / varchar(20) / varchar(600) | No | | |
| supplier_bill_no, supplier_bill_key | The supplier's number; upper case without spaces for the unique rule | varchar(40) | Yes | | |
| bill_date, due_date | Dates | date | Yes | | |
| year_id | Financial year of the bill date (from `PeriodService` at save) | uuid | Yes | | |
| number, draft_ref | `PB/26-27/0076` (posting); `DRAFT-…` | varchar(40) | No / Yes | | |
| status | `Draft` / `Submitted` / `Posted` / `Rejected` / `Cancelled` | varchar(15) | Yes | `Draft` | |
| location_id | Receiving location | uuid | No | | Inventory locations |
| inter_state, tax_treatment | IGST supply; `Charged` / `NotCharged` (§1.4) | boolean / varchar(15) | Yes | | |
| taxable_amount, tax_amount, round_off, total_amount | Totals | numeric(19,4) | Yes | 0 | |
| tax_overridden | A line's tax code differs from its default | boolean | Yes | false | |
| rate_version_ids | Tax rate versions used at save | uuid[] | Yes | `{}` | |
| attachment_count | Attachments (from Document events) | integer | Yes | 0 | |
| note | Note | varchar(500) | No | | |
| approval_type, approval_submission_id, approved_by, approved_at, rejection_reason | Approval | varchar(40) / uuid / varchar(100) / timestamptz / varchar(300) | No | | |
| accounting_status, journal_id, journal_number, accounting_message | Engine answer | varchar(15) / uuid / varchar(40) / varchar(500) | | `Pending` once posted | |
| stock_status, stock_document_id, stock_document_number | Inventory answer | varchar(15) / uuid / varchar(40) | | `NotRequired` or `Pending` once posted | |
| posted_at, posted_by | Posting | timestamptz / varchar(100) | No | | |
| audit columns, xmin | | | Yes | | |

### 1.3 Lines

#### Key Entities
- **Line:** line no., **category** (Inventory item category), description, purity, weights, amount, HSN / SAC, tax code and
  its components, and – after the stock receipt – the lot created from it.

#### Workflow / Process
1. The category decides the **line kind** (Y5): category kind `Metal` → **Metal** line, `Jewellery` → **Jewellery** line,
   `Stone` → **Stone** line, `Service` → **Service** line (job-work charges, hallmarking, freight and other expenses are Service
   categories with their SAC and tax code). Category options come from `CategoryLookup` (active categories of the company).
2. Columns as on the client screen: *Description*, *Category*, *Gross g*, *Purity %*, *Fine g* (computed), *Amount ₹*; Jewellery
   lines also show *Stone g* and *Net g*; Stone and Service lines show only description, category and amount.
3. **Metal and Jewellery lines are stock lines:** the bill's posting receives them into Inventory (§1.9): a Metal line becomes a
   **metal lot**, a Jewellery line an **untagged jewellery lot** that is tagged later with the C4 *Tagging* document (Y6).
4. **Stone and Service lines are value lines:** they post their amount to the accounts mapped for their category; no stock is
   created (W4 / Y7). Job-work charges are linked to job-work receipts in C7.

#### Business Rules
- Category active; its kind decides which fields are required → 400 `purchasing.line_invalid` with the field (`lines[i].x`).
- **Purity** (Metal / Jewellery): default the category's purity; may be changed to another active purity of the category's metal
  (options from `CategoryLookup.GetPurities`); **purity %** defaults to the purity's percentage and may be changed for measured
  metal (0 < % ≤ 100).
- **Weights:** Metal: gross > 0; fine = round(gross × purity % / 100, 3). Jewellery: gross > 0, stone weight ≥ 0 and < gross, net =
  gross − stone, fine = round(net × purity % / 100, 3). Stone / Service: no weights.
- **Amount:** > 0, 2 decimals; it is the taxable value of the line and, for stock lines, the **cost** of the lot (Y8: GST is input
  tax credit, not cost; the round-off is not cost).
- **Board-rate hint and *Use board rate* (Y21):** for Metal and Jewellery lines the drawer shows the board rate of the **basis
  purity** of the line's metal on the bill date (`RateService.GetRates`, e.g. *24K board rate today ₹14,462/g*). *Use board rate*
  asks the preview for amount = round(fine × basis rate, 2); the amount stays editable (dealers quote their own rate). A missing
  board rate shows *No board rate for {date}* and changes nothing.
- Description ≤ 200 characters (default the category name).

#### Table Design

TableName :purchase_bill_lines

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| bill_id, line_no | Bill, line | uuid / int | Yes | | purchase_bills |
| line_kind | `Metal` / `Jewellery` / `Stone` / `Service` | varchar(10) | Yes | | |
| category_id, category_code | Item category (code sent on the accounting event) | uuid / varchar(30) | Yes | | Inventory categories |
| metal_id, purity_id, purity_percent | Metal, purity, purity % (stock lines) | uuid / uuid / numeric(7,4) | No | | Inventory masters |
| description | Description | varchar(200) | Yes | | |
| gross_weight, stone_weight, net_weight, fine_weight | Weights (g) | numeric(12,3) | No | | |
| amount | Taxable value / cost | numeric(19,4) | Yes | | |
| hsn_code | HSN / SAC of the category | varchar(10) | No | | |
| tax_code_id, tax_code, default_tax_code_id | Tax code used, its code, the category default | uuid / varchar(20) / uuid | No | | Accounting Configuration |
| rate_version_id, tax_rate_percent | Rate version and rate used | uuid / numeric(7,4) | No | | |
| cgst_amount, sgst_amount, utgst_amount, igst_amount, cess_amount, tax_amount | Tax components | numeric(19,4) | Yes | 0 | |
| lot_id, lot_number | Lot created by the stock receipt | uuid / varchar(40) | No | | Inventory lots |

### 1.4 Tax on the bill (GST % – "default by category, confirm with accountant")

#### Workflow / Process
1. Each line's tax code defaults from its **category** (`item_categories.tax_code_id`, else the default tax code of the category's
   HSN / SAC). The header *GST %* shows the rate when every taxed line has the same rate (*3*) and *Mixed* otherwise; the hint
   under it reads *Default by category — confirm with accountant* as on the screen.
2. Tax is resolved by `TaxService.Resolve` (direction `Inward`, seller unit = the bill's branch, counterparty state and registration
   type = the supplier's) at **save and preview**: CGST + SGST (or CGST + UTGST) when the supplier's state is the branch's state,
   IGST otherwise; the rounding level setting of Accounting Configuration applies. The rate versions used are stored.
3. Posting re-resolves; a different result (rate version or amount) → 409 `tax.changed` ("tax rates changed – save the bill again").

#### Business Rules
- **Override (Y9):** a user holding `purchasing.bill.override-tax` may choose another active tax code for a line (the header *GST %*
  applies one code to every taxed line). The bill is marked `tax_overridden`, the change is audited
  (`purchasing.bill.tax-overridden`, old / new code) and the approval goes to the type `purchasing.bill.tax-override` (§1.8).
  Without the permission a changed code → 403.
- **Supplier not charging GST (Y10):** supplier registration type `Composition`, `Unregistered` or `Overseas` → the bill has **no
  GST** (`tax_treatment = NotCharged`, tax components 0, *GST %* shows *Not charged*); Resolve is not called for amounts. Reverse
  charge and import IGST are not part of Phase 4 (plan §1.3).
- A taxed line needs a tax code and the company / branch a registration on the bill date → 422 `tax.registration_missing`
  (from Resolve). Accounting Configuration unavailable → **503 `dependency_unavailable`** at save, preview and posting; nothing changes.
- Totals: taxable = Σ line amounts; tax = Σ components; total = taxable + tax + round-off. The screen's footer
  *Bill total ₹… (GST 3 %: ₹…)* comes from the server preview.

### 1.5 Numbering
- Our number is assigned **at posting**, gapless per company + financial year (+ branch when the format holds `{BRANCH}`), from the
  setting `numbering.purchase-bill.format` (NumberingFormat, default `PB/{FY:yy-yy}/{SEQ:4}` → `PB/26-27/0076`), using the shared
  `DocumentNumber` formatter and the year dates from `PeriodService` (C4).
- Drafts show `DRAFT-` + an id prefix. A failed posting leaves no gap (the sequence row is locked and incremented inside the
  posting transaction).

### 1.6 Scanned bill (attachment)

#### Workflow / Process
1. The drawer saves the draft first (the attachment needs its owner), then uploads through the Document service
   (`POST /api/v1/documents`, owner type **`purchasing.bill`**, owner id = bill id).
2. The Document service asks the **owning service** whether the user may view / attach / remove: owner types starting with
   `purchasing.` go to Purchasing's `DocumentOwner.CheckAccess` (gRPC, user token forwarded); `accounts.` keeps going to the
   Accounting Engine (Y15). Addresses come from configuration.
3. Purchasing counts attachments from `DocumentAttachedV1` / `DocumentRemovedV1` (owner type `purchasing.bill`).

#### Business Rules
- View: `purchasing.bill.view`; attach: `purchasing.bill.create` while `Draft` or `Submitted`, `purchasing.bill.post` also after
  posting; remove: `purchasing.bill.create` while `Draft` only. Bill not found or outside the user's branch scope → not found.
- Setting `purchasing.bill.attachment-required` (Boolean, default **true**): posting a bill without an attachment → 422
  `purchasing.attachment_required`. The check reads the count kept from the Document events (an upload completed a moment before
  is normally counted; otherwise the message asks to try again).

### 1.7 Posting checks (re-check)
Before submission and again when the approval completes, inside the posting transaction:

| Check | Answer |
|---|---|
| Status `Draft` (post) or `Submitted` (approval answer) | 409 `purchasing.status_invalid` |
| Supplier still valid (`PartyLookup`) | 400 `purchasing.supplier_invalid` / 422 `party.inactive` |
| Categories, purities, location still active (`CategoryLookup`) | 400 `purchasing.line_invalid` / `purchasing.location_invalid` |
| Tax unchanged (`TaxService.Resolve`) | 409 `tax.changed` |
| Period of the bill date `Open` (`PeriodService`) | 422 `period.not_open` |
| Attachment when required | 422 `purchasing.attachment_required` |
| Supplier bill no. unique | 409 `purchasing.supplier_bill_duplicate` |

At the approval answer a failed check makes the bill **`Rejected`** with the code as reason (audited, nothing posted; W12 rule).
Party, Inventory or Accounting Configuration unavailable → 503 at the request; at the approval answer the message is retried.

### 1.8 Approval

#### Workflow / Process
1. `post` publishes `ApprovalRequestedV1` (type **`purchasing.bill`**, or **`purchasing.bill.tax-override`** when a tax code was
   overridden; `TransactionId` = bill id; `Amount` = total; `ApprovalRequiredWithoutRule = false`; summary *"PB draft – Supplier –
   3 lines – ₹1,23,456.00"*). The bill becomes `Submitted`.
2. Workflow rules (amount range, branch – configured, not coded) decide; with no matching rule the approval completes at once.
3. `ApprovalCompletedV1` → posting (§1.10) by the system actor, `approved_by` = last approver or `system:workflow`;
   `ApprovalRejectedV1` → `Rejected` with the reason. Both audited.

#### Business Rules
- Segregation of duties: the rule's `RequireIndependentApprover` is honoured (initiator may not approve).
- A `Submitted` bill cannot be changed or cancelled; a `Rejected` bill stays as it is (a new bill is entered).
- Approvers need `purchasing.bill.approve` (Workflow rule levels).

### 1.9 Stock receipt from the bill (Purchasing → Inventory)

#### Workflow / Process
1. Posting publishes the operational event **`PurchaseBillPostedV1`** (bill, number, date, branch, receiving location, stock lines
   with category, purity, purity %, weights, amount).
2. Inventory receives it as a **posted `Receipt` stock document** (number from `numbering.stock-receipt.format`, e.g. `SR/26-27/0003`)
   with **source** = Purchasing / bill id / bill number: one metal lot per Metal line (pool average updated with fine weight and
   cost), one untagged jewellery lot per Jewellery line (specific lot cost), movements `Receipt`, audit, `StockMovementRecordedV1`.
3. Inventory answers **`StockReceiptRecordedV1`** (source document, stock document id and number, lot per source line); Purchasing
   stores it: the bill shows *Stock received SR/26-27/0003* and each line its lot number.

#### Business Rules
- One receipt per bill (unique source in Inventory); a repeated event changes nothing and the answer is published again.
- The receipt publishes **no accounting event** (the bill's event carries the value, Y17); its accounting status is `NotRequired`.
- Masters that became inactive after the bill was posted are accepted (the bill is a posted fact); a location that no longer
  exists sends the message to the dead-letter queue after the retries and the bill keeps *Stock receipt pending* (C11
  reconciliation reports it).
- The receipt's document date is the bill date; its financial year comes from `PeriodService` like every stock document.

### 1.10 Posting and the accounting event

#### Workflow / Process
Posting (one transaction + outbox):
1. bill `FOR UPDATE`, re-check (§1.7);
2. number from `purchase_bill_sequences` (`FOR UPDATE`; renamed `document_sequences`, type `PurchaseBill`, in C6a – SupplierPayments.md AB-5);
3. party snapshot (GSTIN, state, registration type, billing address) from `PartyLookup`;
4. status `Posted`, `posted_at / by`, accounting status `Pending`, stock status `Pending` (or `NotRequired` without stock lines);
5. outbox: `AuditRecordedV1` (`purchasing.bill.posted`), `PurchaseBillPostedV1`, **`PurchaseBillAccountingPostedV1`**
   (event code **`PURCHASE_BILL_POSTED`**, Y3), `purchase_accounting_events` row;
6. one `SaveChangesAsync`.

The Accounting Engine posts one Auto journal and creates the payable **open item** with the bill number as document reference and
the bill's due date. Purchasing consumes `AccountingPostingCompletedV1` / `FailedV1` by source event id (ignoring ids it does not
own): the bill shows *Posted* with the journal number (link to `/accounts/journals/{id}`) or *Failed* with the reason (link to the
posting exception); a reprocessed exception later sends *Completed* and the status follows.

#### Business Rules
- **Event `PURCHASE_BILL_POSTED` v1** (new code; `PURCHASE_INVOICE_POSTED` v1 stays unchanged, Y3), source module `Purchasing`,
  posting policy `AutoPost`, dimensions `branch`, `partyCategory`, `itemCategory`, account role `PartyControl`:

| Component | Sides | Lines | Typical mapping (data, per company – P4-Q8, approved 2026-12-20) |
|---|---|---|---|
| `MetalValue` | Dr | per item category (Metal lines) | Dr Inventory – *category* (bullion) |
| `JewelleryValue` | Dr | per item category (Jewellery lines) | Dr Inventory – *category* |
| `StoneValue` | Dr | per item category (Stone lines) | Dr Inventory – stones, or Purchases – stones |
| `ServiceCharges` | Dr | per item category (Service lines) | Dr Job-work charges / Hallmarking / Freight – by category |
| `CGST`, `SGST`, `UTGST`, `IGST`, `Cess` | Dr | one each | Dr Input CGST / SGST / UTGST / IGST / Cess |
| `RoundOffDebit`, `RoundOffCredit` | Dr / Cr | one | Round-off (positive / negative round-off) |
| `Gross` | Cr | one | Cr **PartyControl** (supplier's payable account) |

- `Document`: source module `Purchasing`, type `SupplierBill`, id, number (`PB/…` = open-item reference), document date = bill
  date, party id, due date, branch; narration *"Supplier bill PB/26-27/0076 – {supplier} – their no. RGP-202611-183"*.
- Amounts positive, 2 decimals; lines with zero amount are left out. Σ Dr = `Gross`.
- A missing mapping or a party without a payable control account is a **posting exception** in the Engine (reprocessable); the
  bill stays posted with accounting status `Failed`.

### 1.11 API, events, permissions, settings, screens

#### Workflow / Process
- REST (gateway `/api/v1/purchasing/{everything}`): `bills` (list, detail, create, update, cancel, post, export), `bills/preview`,
  `form/suppliers?q=` (supplier search with type and state), `form/categories`, `form/purities?metalId=`, `form/locations?unitId=`,
  `form/tax-codes`, `form/board-rates?date=` – option endpoints under `purchasing.bill.view`.
- gRPC server `DocumentOwner` (§1.6).
- Events published: `PurchaseBillPostedV1`, `PurchaseBillAccountingPostedV1` (`PURCHASE_BILL_POSTED`), `ApprovalRequestedV1`,
  `AuditRecordedV1`. Consumed: `ApprovalCompletedV1` / `ApprovalRejectedV1` (types `purchasing.bill`,
  `purchasing.bill.tax-override`), `AccountingPostingCompletedV1` / `FailedV1`, `StockReceiptRecordedV1`, `DocumentAttachedV1` /
  `DocumentRemovedV1`, organisation events.
- Screens (menu **Purchasing**; help per screen):

| Route | Screen | Highlights |
|---|---|---|
| `/purchasing/bills` | Supplier bills | List (number or draft ref, supplier, their no., bill date, due date, total, status, accounting and stock status); **"New supplier bill" drawer = client screen**; detail drawer with lines, lots, tax components, attachment list, approval, journal link and stock receipt |

#### Business Rules
- **Permissions (Y19):** `purchasing.bill.view`, `purchasing.bill.create` (create, edit, cancel drafts, attach), `purchasing.bill.post`,
  `purchasing.bill.export`, `purchasing.bill.override-tax`, `purchasing.bill.approve` (Workflow rule levels).
- **Settings:** `numbering.purchase-bill.format` (NumberingFormat, `PB/{FY:yy-yy}/{SEQ:4}`), `purchasing.bill.attachment-required`
  (Boolean, true), `purchasing.bill.max-round-off` (Decimal, 1.00, 0–10).
- Every figure shown before posting (fine weights, board-rate amounts, tax, totals) comes from `POST …/bills/preview`; the browser
  never computes it.
- **Sensitive data:** the supplier's GSTIN is masked in lists, exports and the audit (`••••1234`); the detail shows it only to holders
  of `parties.taxid.reveal`. GSTINs are never put in events other than the accounting event's party id (none) or logs.
- **Audit:** created, updated, cancelled, tax overridden, submitted, approved, rejected, posted (`Transaction` category; amounts in
  the audit's values).

### 1.12 Acceptance criteria (`PurchaseBills.Tests.ps1`)

| Id | Criterion |
|---|---|
| PB-00 | Schema: tables, checks, indexes, guard triggers, runtime role without DELETE; `purchasing.bill.*` keys and the three settings registered; menu *Purchasing → Supplier bills*; set-up: company with two branches in Kerala (32) and one in Karnataka (29), registrations, categories (bullion `Metal` GST3, necklace `Jewellery` GST3, stone, job-work `Service` GST5), locations, suppliers (registered in-state, out-of-state, composition, karigar), mapping rules, open periods, users |
| PB-01 | Draft: create / update / cancel; fine weights (99.9 % of 100.000 g = 99.900 g; jewellery net and fine); validation codes with field names (supplier type, inactive party, category, purity of another metal, weights, location type / branch, round-off limit, 0 and 201 lines); draft reference; row-version conflict 409 |
| PB-02 | Tax: in-state CGST 1.5 + SGST 1.5; out-of-state IGST 3; mixed GST3 + GST5 lines (header *Mixed*); composition / unregistered supplier → no GST; override without the key 403, with it audited and `tax_overridden`; a rate version added before posting → 409 `tax.changed`, re-save posts |
| PB-03 | Board rate: hint for the basis purity on the bill date; *Use board rate* amount = fine × rate (preview); no board rate → hint absent, amount unchanged |
| PB-04 | Supplier bill no.: duplicate for the same supplier and financial year 409 (ignoring case / spaces); same number for another supplier or another year allowed; a cancelled bill's number reusable |
| PB-05 | Attachment: upload / list / remove through the gateway with owner type `purchasing.bill` (Document asks Purchasing); view / attach / remove permissions; remove after posting refused; post without attachment 422 when required, allowed when the setting is false; journal attachments still work (Engine owner) |
| PB-06 | Posting without a Workflow rule: approved automatically and posted; number `PB/26-27/0001` then `0002` (gapless, also after a refused posting); party snapshot stored; posted bill and lines immutable (direct SQL as the runtime role refused); period not open 422 |
| PB-07 | Approval: an amount rule → `Submitted`, approval posts, rejection → `Rejected` with nothing posted; independent approver; tax-override type with a rule from 0 needs approval; a supplier deactivated before approval → `Rejected` `party.inactive` |
| PB-08 | Accounting: one journal – Dr inventory accounts per category (bullion and necklace lines), Dr job-work charges, Dr Input CGST / SGST, Dr round-off, Cr supplier control = total; payable open item with the bill number and due date (credit days); bill shows *Posted* + journal no.; a missing mapping → *Failed* + posting exception; reprocess → *Posted*; an event delivered twice → one journal |
| PB-09 | Stock receipt: metal lot (fine 99.900 g, cost = amount, pool average updated), untagged jewellery lot (net / fine, cost), no stock for stone / service lines; receipt `SR/…` with source = bill; bill shows receipt number and lot numbers; the event delivered twice → one receipt; the jewellery lot can be tagged with the C4 Tagging document |
| PB-10 | Permissions on every endpoint and RPC (403 / PermissionDenied, audited); branch scope (another branch's bill 404); GSTIN masked without `parties.taxid.reveal`; exports; option endpoints under `purchasing.bill.view`; audit of every step |
| PB-11 (outage) | Accounting Engine stopped: a bill posts with accounting status `Pending`; after the restart the journal exists and the bill shows `Posted` |
| PB-12 (outage) | Inventory stopped: preview / save answer 503 (categories), nothing saved; a bill posted before the stop gets its receipt after the restart (event queued) |
| PB-13 (outage) | Accounting Configuration stopped: save, preview and post answer 503, nothing numbered; after the restart the posting succeeds with the next number |
| PB-14 (outage) | Purchasing stopped: endpoints 503 through the gateway; the Engine's answer and Inventory's receipt answer wait in the queue and are applied after the restart |

Closed suites: **AP-11** (`AutoPosting.Tests.ps1`: `PURCHASE_BILL_POSTED` with category lines and party control; the 2B
`PURCHASE_INVOICE_POSTED` still posts as before) and the attachment cases of `Documents.Tests.ps1` (journal owner unchanged).

## 2. Purchase Returns (debit notes) – C6b

### 2.1 Purchase return (header and lines)

#### Key Entities
- **Purchase return (debit note):** company, branch (= the bill's), the **posted supplier bill** it returns against (one bill per
  return, Z11), supplier (from the bill), return date, reason (required, 3–500), our **number** (`DN/{FY:yy-yy}/{SEQ:4}`, at
  posting) and draft reference, status, approval fields, tax summary (copied shares, §2.3), round-off, totals, accounting status and
  journal, stock status (`NotRequired`, `Pending`, `Issued`, `Failed`) and stock document, party snapshot (from the bill).
- **Return line:** the **bill line** it returns, line kind (from the bill line), returned **gross weight** (Metal / Jewellery) and the
  stock it takes back – the bill line's **lot** or **tagged pieces made from that lot** (tag numbers) – and the **amount** (taxable
  value). Stone and Service lines return **value only** (no weight, no stock – e.g. short supply or a price correction).

#### Business Rules
- The bill must be `Posted` and of the user's branches; return date ≥ bill date, in an Open period.
- Per bill line: Σ returned gross (all returns not `Cancelled` / `Rejected`) ≤ the bill line's gross; Σ returned amount ≤ the bill
  line's amount → 422 `return.exceeds_bill` (the bill row is locked `FOR UPDATE` while a return is saved or posted, so two returns
  cannot both take the last gram).
- Amount: default = bill line amount × returned gross / bill gross (2 decimals); editable down to 0.01 and up to the remaining amount
  (the supplier may agree another value – Z11). Fine weight = gross × the bill line's purity (bill rounding rule).
- Stock (Metal / Jewellery): the bill line's **lot** while it is still open in the bill's branch with enough open gross, or **pieces**
  whose source lot is that lot, `InStock`, in the bill's branch (their gross counts against the line) → 422 `return.stock_unavailable`
  with the line (checked through Inventory `StockService.GetLots` / `GetPieces` at save and posting, Z12). Stock moved to another
  branch, melted or sold cannot be returned against this bill.

### 2.2 Lifecycle and approval
Same as bills: Draft → Submitted (*Post return* = save + submit) → Workflow type `purchasing.return` (no rule → approved) → `Posted`;
`Rejected` (rejection or failed re-check at the answer, reason `code: message`); `Cancelled` from Draft. Posted returns are immutable.
The bill itself never changes; its view lists its returns and the remaining weight / amount per line.

### 2.3 Tax on the debit note (Z13)
- A debit note reverses the input tax **at the bill's rates**: each tax component of a return line = round(bill line component ×
  returned amount / bill line amount, 2); the last return of a line takes the remainder so that the totals never exceed the bill.
  Purchasing does not compute rates and does not call `TaxService` for returns (the bill already holds the resolved components and
  rate versions).
- Round-off: entered by the user to match the supplier's credit note, limited by `purchasing.bill.max-round-off`.
- No-GST bills (`NotCharged`) give no-GST debit notes.

### 2.4 Posting, stock issue and the accounting event (Z12, Z14)

```
Post(return)  [one transaction + outbox]
  re-check (§2.1) → number DN/… → status Posted, stock Pending (stock lines) / NotRequired, accounting Pending
  outbox: PurchaseReturnPostedV1(return id, number, bill id, unit, date, party, lines[return line id, lot id | piece ids, gross, kind])
          (value-only return: no stock event; the accounting event is published at once – stock values are 0)
                                   │
Inventory consumer (inbox, idempotent, unique source)                       ▼
  stock document type PurchaseReturn (PRS/…), Out lines: lot issue (gross) / pieces → status ReturnedToSupplier,
  movement PurchaseReturn, valued as every issue (metal: pool average; jewellery: specific cost share); no accounting event
  outbox: StockReturnRecordedV1(source, stock document id / number, [source line id → cost value])
        or StockReturnRefusedV1(source, reason) when the stock is no longer available (stock status Failed, no accounting)
                                   │
Purchasing answer                                                           ▼
  return stock status Issued, stock value per line → publish PurchaseReturnAccountingPostedV1 (PURCHASE_RETURN_POSTED)
```

| Component (`PURCHASE_RETURN_POSTED` v1) | Side | Account (mapping) | Amount |
|---|---|---|---|
| `Gross` | Dr | role `PartyControl` | debit note total |
| `MetalValue`, `JewelleryValue` (item-category lines) | Cr | inventory account of the category (as the bill) | **Inventory's stock value** of the returned stock |
| `StoneValue`, `ServiceCharges` (item-category lines) | Cr | as the bill | returned amount |
| `PriceVarianceDebit` / `PriceVarianceCredit` | Dr / Cr | fixed rule (*Purchase price variance*) | returned amount − stock value per stock line, summed by sign |
| `CGST`, `SGST`, `UTGST`, `IGST`, `Cess` | Cr | input tax accounts (as the bill) | §2.3 |
| `RoundOffDebit` / `RoundOffCredit` | Dr / Cr | round-off | entered |

- The inventory GL leaves at the value Inventory removes, so the inventory control accounts keep matching Inventory's valuation; the
  difference to the bill price is a variance (for untagged jewellery lots it is normally 0; for metal it is bill price − pool average).
- Document: source `Purchasing` / `PurchaseReturn` / return id / `DN/…`, return date, party, **party open-item kind `CreditNote`**;
  narration *Debit note DN/… – {supplier} – against PB/…*.
- **Allocation:** `[{ DocumentRef: bill number, Amount: Gross }]`, mode `UpToOpen` – the debit note settles the bill's open item as far
  as it is still open; any rest stays an open `CreditNote` item for a later payment or manual allocation (plan §6.4).
- Stock refused (`StockReturnRefusedV1` – a race after the posting re-check, e.g. the lot was transferred in between): the return stays
  `Posted` with stock status `Failed` and the reason; **no accounting event is published** (accounting stays `Pending`, nothing in the GL).
  The drawer shows *Stock return failed – {reason}* and **Retry stock issue** (`purchasing.return.post`), which republishes
  `PurchaseReturnPostedV1` once the stock is back (Inventory created nothing for the refused attempt). The C11 reconciliation lists
  returns with stock `Failed`.

### 2.5 API, permissions, settings, screens

| Endpoint | Permission |
|---|---|
| `GET /api/v1/purchasing/returns` (list, filters), `GET …/{id}`, `GET …/export`, `GET /api/v1/purchasing/bills/{id}/returnable` (remaining weight / amount and available stock per line) | `purchasing.return.view` / `.export` |
| `POST …/returns/preview` | `purchasing.return.view` |
| `POST …/returns`, `PUT …/{id}`, `POST …/{id}/cancel` | `purchasing.return.create` |
| `POST …/{id}/post` | `purchasing.return.post` |
| Workflow levels of type `purchasing.return` | `purchasing.return.approve` |

- Settings: `numbering.purchase-return.format` (`DN/{FY:yy-yy}/{SEQ:4}`); Inventory `numbering.stock-purchase-return.format`
  (`PRS/{FY:yy-yy}/{SEQ:4}`).
- Audit: `purchasing.return.created|updated|cancelled|submitted|posted|rejected`, Inventory `inventory.purchase-return.posted`.
- Screen *Purchasing → Purchase returns* (list) and the *Purchase return* drawer, opened from the list (choose a posted bill) or from
  the bill view (*Return…*): bill summary, lines of the bill with remaining weight / amount, *Return gross g*, stock choice (lot or tag
  numbers), *Amount*, tax shares, round-off, reason, totals, *Save draft*, **Post return**; detail view with stock document, journal link
  and the bill's settlement.

### 2.6 Acceptance criteria (`PurchaseReturns.Tests.ps1`)

| # | Criterion |
|---|---|
| PR-00 | Schema: tables, checks, indexes, guard triggers, grants; `purchasing.return.*` keys; settings; menu item; Inventory type `PurchaseReturn`, piece status `ReturnedToSupplier` |
| PR-01 | Draft against a posted bill: remaining weight / amount per line, proportional amount, tax shares at the bill's rates; > remaining 422 `return.exceeds_bill`; bill not posted 422; validation codes with field names |
| PR-02 | Metal return: lot issued (pool average), `PRS/…` stock document with the return as source, `PURCHASE_RETURN_POSTED`: Dr payable, Cr inventory at stock value, price variance, Cr input CGST / SGST; the bill's open item allocated (`UpToOpen`); number `DN/yy-yy/0001` gapless |
| PR-03 | Jewellery return by tag numbers of pieces tagged from the bill's lot: pieces `ReturnedToSupplier`, specific cost, variance 0 |
| PR-04 | Value-only return of a service line: no stock document, accounting at once |
| PR-05 | Bill already paid in full: the debit note stays an open `CreditNote` item; a later supplier payment of another bill is not affected; manual allocation possible |
| PR-06 | Two returns of the same line: the second limited to the rest; parallel posting of both → one refused (`return.exceeds_bill`) |
| PR-07 | Stock no longer available (lot transferred / melted after the draft) → posting refused 422 `return.stock_unavailable` |
| PR-08 | Approval and rejection (type `purchasing.return`); re-check failure at the answer → Rejected |
| PR-09 | Permissions and scope (viewer, outsider, other branch); GrpcProbe for the additive `StockService` fields |
| PR-10 (outage) | Inventory stopped: save answers 503; a return posted before the stop is issued and accounted after the restart |

Closed suites: **AP-13** (`AutoPosting.Tests.ps1`: `PURCHASE_RETURN_POSTED` with `UpToOpen` allocation and `CreditNote` kind), `Stock`
(unchanged cases green with the new type and status), `PurchaseBills` (bill view lists returns; F-C5-3 jewellery lot fine from net weight).

## As-built (C5, 2026-12-19)

Implemented as planned in `docs/implementation/Phase4_C5_Task_Plan.md` (Y1–Y23, E-C5-1..11 approved at G1-C5). Points where the build
differs from or adds to the plan:

| # | As built | Reason |
|---|---|---|
| AB-1 | REST under `/api/v1/purchasing/bills` (list, `export`, get, create, update, `{id}/cancel`, `{id}/post`, `preview`) and `/api/v1/purchasing/form` (`options`, `suppliers`, `locations`); the gateway route is in `ocelot.Development.json` only | Same as D-C2-3 / D-C3-3: deployment wiring follows with the deployment work |
| AB-2 | Metal lots created from a bill are `Average` lots: the bill amount goes into the company + metal average pool and the receipt movement (`cost_value`); the lot's `cost_received` stays 0. Untagged jewellery lots carry the specific cost | C4 W4 valuation; PB-09 checks the lot, the movement and the specific lot |
| AB-3 | A Receipt created from a bill is a *sourced* document (`source_module`, `source_document_id`, `source_document_number`, unique per source; `source_line_id` per line). Its category, purity and location checks accept records deactivated after the bill was posted | A posted bill must always get its stock; the bill already validated them |
| AB-4 | The Document service finds the owning service by owner-type prefix (`Document:OwnerServices`, e.g. `purchasing.` → Purchasing gRPC); `accounts.` still goes to the Engine without configuration; an unknown prefix answers 404 | No hardcoded service list; journal attachments unchanged (DM suite) |
| AB-5 | Purchasing's `DocumentOwner` gRPC accepts user tokens only; a service token is refused at authentication (`Unauthenticated`), as every user-token service does (EM-02) | The Document service forwards the user's token |
| AB-6 | Removing an attachment of a posted bill is refused by the Document service's owner-status rule: 409 `document.owner_status` (not 403) | Same answer as posted journals (DM suite) |
| AB-7 | A posting refused at approval time (period closed, tax changed, attachment missing, duplicate supplier number, …) turns the bill `Rejected` with the reason `code: message`, nothing numbered or saved | The approver's action cannot be answered with an error; the clerk sees why |
| AB-8 | PB-06 checks the missing financial year (`period.not_found`, 422); a closed period (`period.not_open`) uses the same check and is not run separately | Closing a period in the shared test company would disturb other suites |
| AB-9 | App: the posted bill's journal link opens `/accounts/journals` (there is no journal detail route); the preview button needs `purchasing.bill.view` (the App permission check takes one key); the header GST code is a form default only and is not stored on the bill | No new route or App permission helper in C5; tax stays per line |
| AB-10 | Fix during the build: Wolverine handler classes must be named `…Handler` (singular); the first Purchasing handlers named `…Handlers` were not discovered (500 on every command) | F-C4-1 rule; renamed |
| AB-11 | Environment: with Purchasing, the runtime stack has 15 services and exceeds PostgreSQL's default `max_connections = 100`; the local server was raised to 200 by the user (2026-12-19) | `Local_Development_Setup.md` records the requirement |

## As-built (C6b, 2026-12-20)

Implemented as planned in `docs/implementation/Phase4_C6_Task_Plan.md` (Z1–Z24, E-C6-1..14 approved at G1-C6, C6b steps S6–S9). Points
where the build differs from or adds to the plan:

| # | As built | Reason |
|---|---|---|
| AB-C6b-1 | `purchase_return_lines.net_weight` (metal weight, ≤ gross, > 0 on stock lines) added to §14.4 | The lot holds metal weight (F-C5-3); a *Retry stock issue* must republish exactly the weights checked at posting |
| AB-C6b-2 | Live returns (every status except Cancelled / Rejected, drafts included) count against the bill line. Two returns of the same line are limited at **save**: two parallel saves for more than is left → one 201, the other 422 `return.exceeds_bill` (PR-06); the bill row is locked during save and posting | A draft reserves its quantity, so posting never finds the bill over-returned by another draft |
| AB-C6b-3 | The bill view shows its returns through `GET /api/v1/purchasing/bills/{id}/returnable` (lines with what is left, lots' open weight, the bill's returns), shown with `purchasing.return.view`; `BillDto` is unchanged | No return data in the bill answer for users without the return permission |
| AB-C6b-4 | Extra endpoint `POST /returns/{id}/retry-stock` (`purchasing.return.post`, only when the stock issue is `Failed`) with audit `purchasing.return.stock-retried` | *Retry stock issue* named in §2.4 needed an endpoint |
| AB-C6b-5 | The accounting document of a debit note has no due date (`DueDate` null); its open item is `CreditNote` | A debit note is settled against bills, not paid on a date |
| AB-C6b-6 | A value-only return stores `stock_value` 0 with stock status `NotRequired` | The domain records "no stock" explicitly; the accounting uses the amount for value lines |
| AB-C6b-7 | PR-07 removes the stock after the draft by **tagging** the whole lot (the plan named transfer / melt) | Same check (`return.stock_unavailable`); tagging needs no approval in the test company |
| AB-C6b-8 | Fix during the build: `inventory.stock_pieces.status` widened from 15 to 20 characters (migration `PieceStatusLength`) | `ReturnedToSupplier` has 18 characters; the first piece return was retried and dead-lettered (PR-03 found it) |
| AB-C6b-9 | Fix during the build: User Administration seeds the placeholder permission `purchasing.return.view` for the menu item | The menu item's permission must exist before Purchasing registers its catalogue (same as the bill and payment items) |
| AB-C6b-10 | GrpcProbe command `stock-return` (pieces with source lot, lots by id) for PR-09 | Checks the additive `StockService` fields with the Purchasing service token |
| AB-C6b-11 | The runtime ids PR-xx are also used by the Phase 3 `PasswordReset` suite | Kept as specified in §2.6; the suite heading tells them apart |
| AB-C6b-12 | Fix during the build: the Purchasing answer consumers (Inventory stock receipt / issue, the Engine's posting answers for bills, payments and returns) take a row lock on the document in a transaction before loading it | A bill's receipt and accounting answers arrive together; the loser failed with a concurrency conflict, which the messaging policy does not retry (it is a business failure), and the answer was dead-lettered (seen once in PR-07, a C5 race made visible by C6b's extra traffic) |

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never hardcode accounts, mappings, tax rates, number formats, approval thresholds or limits in business logic; they are mappings, tax codes, Workflow rules and settings
- Purchasing never writes GL and never computes tax itself: it publishes accounting events (the Accounting Engine posts them) and asks `TaxService.Resolve`
- GSTINs are sensitive: masked in lists, exports and the audit, never logged
