This file defines **Old-Gold Purchase and Exchange** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Phase / checkpoint | 4 – **C14** (P4-Q20, included at G3-C13 on 2026-12-26), sub-checkpoints **C14a** (old-gold receipt / purchase, stock receipt of the old-gold lot, customer metal account, accounting) and **C14b** (old gold applied on the sales invoice by weight, balance returned in cash or gold, revaluation, reconciliation) – `Phase4_C14_Task_Plan.md` V1 |
| Service | **Sales** (old-gold receipts, customer metal ledger, invoice application, balance returns); changes in Inventory (two stock document types), Accounting Configuration (catalogue, mapping-set template v2), Accounting Engine (none in code – catalogue driven), Reporting (operational reconciliation check), User Administration (menu, permissions), Workflow (type `sales.old-gold`); App *Sales → Old gold*, *Old gold* block on the invoice drawer |
| Depends on | `Phase4_Overview.md` §4, `PartyMaster.md` (customers, registration type, KYC), `InventoryMasters.md` (category `OLDGOLD`, kind `Metal`; purities with the rate basis), `BoardRates.md` (`RateService.GetRate`), `StockManagement.md` (metal lots, average pool), `KarigarJobWork.md` (metal issue of the old-gold lot to the karigar, job-work receipt of the new pieces – **unchanged**), `SalesOrders.md` (Custom orders with a karigar, price engine), `SalesInvoices.md` (invoice, tenders, *Invoice order*), `SalesReturnsAndReceipts.md` §4 (KYC rule), `AccountingEventMapping.md`, `ApprovalWorkflow.md` |
| Business process | User's description at G3-C13 (2026-12-26) – §0 |
| Decisions | P4-Q20 (included); C14 decisions V1–V26 in `Phase4_C14_Task_Plan.md` §7 |
| Status | Written 2026-12-26, **approved 2026-12-26 (G1-C14)** |
| Not in this file | Sale of old gold as is (GST on the margin, Rule 32(5)); refining / assay outside melting (C4 melting exists); party statement and Party screen showing the customer metal balance; old-gold register report and dashboard tile; cancelling a posted old-gold document (corrections by a balance return or a stock adjustment, V20); old gold from registered dealers (a supplier bill, C5) |

---

## 0. Business process (as given by the user)

1. The customer brings **old gold**; we **purchase** it and **add it to our inventory**.
2. The old gold is **issued to the karigar** for job work; the issued quantity is **deducted from our inventory**.
3. When the new ornaments weigh **more** than the customer's old gold, the customer is **charged for the additional gold weight**.
4. When the old gold weighs **more** than the new ornaments, the **remaining gold** is returned to the customer **in cash or in gold**, as the
   customer prefers.
5. The karigar delivers the new ornaments; they are **added back to our inventory**.
6. The ornaments are then **available for sale**; the sale is recorded as a **new sales entry** (sales invoice).

### 0.1 Mapping to NEXORA

| Step | Where | New in C14? |
|---|---|---|
| 1 | *Old-gold receipt* `OG/…` in Sales (§1): weights, tested purity, credited fine weight, value; Inventory receives an `OLDGOLD` metal lot (`OldGoldReceipt` stock document); accounting `OLD_GOLD_RECEIVED`. Settlement **PayOut** (bought for money now) or **MetalCredit** (held for the customer by fine weight for an exchange) | **Yes** |
| 2 | *Metal issue* `MI/…` of the old-gold lot to the karigar (`KarigarJobWork.md` §1.3). The lot moves to the karigar's `Karigar` location: it leaves the branch's available stock (it can no longer be sold, issued or melted) and stays our asset in *Stock with job workers* (P4-Q8) | No – unchanged |
| 3 | *Old gold* block on the sales invoice (§2): the customer's credited fine weight covers the metal weight of the invoice lines; the **uncovered net weight is charged** at the invoice rate like any metal | **Yes** |
| 4 | Remainder of the customer's metal balance: *Old-gold balance return* `OGR/…` (§3) in **Cash / Bank** (fine weight × fine rate of the return date) or in **Gold** (a metal lot issued by fine weight) | **Yes** |
| 5 | *Job-work receipt* `JR/…` (tagged pieces with HUID into stock; a linked sales order becomes `Ready`) | No – unchanged |
| 6 | *Sales invoice* `SI/…` – counter invoice or *Invoice order* (`SalesInvoices.md`), with the old gold applied as tender **`OldGold`** | Tender new |

---

## 1. Old-gold receipt (C14a)

### 1.1 Concepts

| Term | Meaning |
|---|---|
| **Old-gold receipt** | Our purchase voucher for used gold bought from a **consumer** (unregistered person). Not a tax invoice; carries the customer's declaration of ownership on the print |
| **Gross / less / net weight** | Gross as weighed; *less* = stones, lac, dirt removed or deducted; net = gross − less (3 dp) |
| **Tested purity %** | Purity measured at the counter (karat meter / touchstone) or after melting; defaults to the declared karat's purity; 0 < purity ≤ 100 (4 dp) |
| **Fine weight** | net × tested purity ÷ 100 (3 dp) |
| **Deduction %** | Melting / testing loss deducted from the fine weight: `sales.old-gold.deduction-percent` (company setting, default 0); a lower value per line needs `sales.oldgold.override` |
| **Credited fine weight** | fine × (100 − deduction %) ÷ 100 (3 dp) – the weight the customer is paid for or credited with |
| **Fine rate** | Rate of pure metal on a date: board rate of the metal's **basis purity** (`RateService.GetRate`) × 100 ÷ basis purity % (2 dp) |
| **Value** | credited fine × fine rate of the receipt date (2 dp) – the amount paid (PayOut) or the money value at which the credit is carried (MetalCredit) |
| **Customer metal ledger** | Append-only fine-weight ledger per company + branch + customer + metal, with the carried value; **credit** = we owe the customer metal |

### 1.2 Key Entities

- **Old-gold receipt:** company, branch, customer (party snapshot: name, code, mobile masked) or walk-in name + mobile (PayOut only), date
  (today, company time zone), **settlement** `PayOut` / `MetalCredit`, sales order (optional, MetalCredit only, the customer's own open
  `Custom` order – information and invoice prefill), payment mode and bank / cash account (PayOut), our number (at posting), draft reference,
  status, approval, stock status, accounting status, note, lines, total credited fine, total value.
- **Old-gold receipt line:** line no., category (kind `Metal`, e.g. `OLDGOLD`), declared purity (karat), description, pieces, gross, less, net,
  tested purity %, fine, deduction %, credited fine, fine rate, value, created lot id / lot number (from Inventory).
- **Customer metal balance / ledger row:** company, branch, customer, metal, fine weight (signed), carried value (signed), source document
  (type, id, number), date.

### 1.3 Workflow / Process

1. *Sales → Old gold* tab *Receipts*: list, **New old-gold receipt** drawer (customer, settlement, order, lines, payment), detail view (lines with
   the lot numbers, ledger effect, approval, stock document, journal, *Retry stock*, *Print*).
2. `POST /api/v1/sales/old-gold` (draft), `PUT …/{id}`, `POST …/{id}/cancel` (draft only), `POST …/preview` (weights, fine rate, values,
   approval reasons – the browser never computes a figure it shows as a total), `POST …/{id}/post`, `GET` list (filters: status, settlement,
   customer, branch, dates; export), `GET …/{id}`, `GET …/{id}/print`.
3. **Post** (one transaction + outbox): KYC and cash-payout checks (§1.4), Workflow `sales.old-gold` when a rule matches (no rule → automatic;
   approval answer resumes the posting), number `OG/26-27/0001`, ledger row (MetalCredit), status `Posted`, stock `Pending`, outbox
   **`OldGoldReceivedV1`**, audit `sales.old-gold.posted`.
4. Inventory posts an **`OldGoldReceipt`** stock document: one **metal lot** per line (category, purity = tested purity, gross = net weight
   received, fine, cost = line value, branch receiving location, average pool of the metal), movement `OldGoldReceipt`; answers
   **`OldGoldStockRecordedV1`** (stock document, lot per line) or **`OldGoldStockRefusedV1`** (reason). Sales stores the lots, sets stock
   `Received` and publishes **`OLD_GOLD_RECEIVED`** (§4.1). A refusal leaves stock `Failed` with no accounting; *Retry stock*
   (`POST …/{id}/retry-stock`) republishes (pattern C6b / C7a).
5. The lot is then issued to the karigar by the existing *Metal issue* (`KarigarJobWork.md` §1.3) – optionally against the job order of the
   customer's sales order.

### 1.4 Business Rules

| Id | Rule |
|---|---|
| OG-R1 | Customer: party type `Customer` / `Both`, active, registration type **`Consumer` or `Unregistered`** (a registered seller issues its own invoice → supplier bill) → 400 `sales.old_gold.customer_invalid` (field `customerId`). Walk-in only for `PayOut` with name and mobile → 400 `sales.old_gold.walk_in_credit` |
| OG-R2 | Lines 1–50; category of kind `Metal`, active; declared purity of the category's metal; gross > 0, 0 ≤ less < gross, tested purity 0 < p ≤ 100, deduction 0 ≤ d ≤ 30 → 400 `sales.old_gold.line_invalid`; one metal per document → 400 `sales.old_gold.metal_mixed` |
| OG-R3 | Deduction below `sales.old-gold.deduction-percent` needs `sales.oldgold.override` → 403; recorded on the line and audited |
| OG-R4 | Fine rate: board rate of the metal's basis purity on the receipt date; missing → 422 `rate.missing` (as invoices) |
| OG-R5 | KYC: value ≥ `sales.kyc.threshold-amount` (0 = off) → named customer with verified KYC, else 422 `sales.kyc_required`; refusal audited `sales.kyc-refused` (isolated audit, AB-C10a-7) |
| OG-R6 | Cash payout: PayOut in cash; Σ cash paid to one customer (walk-in: per mobile) on one day by old-gold receipts and balance returns ≥ `sales.old-gold.cash-payout-limit` (0 = off) → 422 `sales.old_gold.cash_limit` with the total; refusal audited `sales.old-gold.cash-limit-refused` |
| OG-R7 | PayOut: payment mode Cash → a cash account, other modes → a bank account (Engine bank accounts of the branch) → 400 `sales.old_gold.account_invalid`. MetalCredit: no account |
| OG-R8 | Order link (MetalCredit only): the customer's own `Custom` order, not `Cancelled` / `Invoiced` → 400 `sales.old_gold.order_invalid` |
| OG-R9 | Posted receipts, their lines and ledger rows cannot be updated or deleted (repository + DB trigger + grants); no cancel after posting (V20) |
| OG-R10 | Number gapless per company + FY of the date, assigned at posting; `numbering.old-gold.format` `OG/{FY:yy-yy}/{SEQ:4}` |
| OG-R11 | No GST on the receipt (inward supply from an unregistered person; no reverse charge – V12, accountant confirmation O-C14-1) |
| OG-R12 | Customer mobile, KYC numbers are masked in lists, exports, the print (last 4) and the audit; never logged |

### 1.5 Worked example OG-1

| Input | Value |
|---|---|
| Customer | C1 (Consumer, Kerala, verified KYC), settlement **MetalCredit**, linked to Custom order `SO/26-27/0001` |
| Line | `OLDGOLD`, declared 22K, gross **20.000 g**, less **0.500 g**, tested purity **91.60 %**, deduction **1.00 %** |
| Rate | 24K basis 99.9 % board rate **₹14,462.00/g** → fine rate 14,462 × 100 ÷ 99.9 = **₹14,476.48** |

| Result | Value |
|---|---|
| Net | 19.500 g |
| Fine | 19.500 × 91.60 % = **17.862 g** |
| Credited fine | 17.862 × 99 % = **17.683 g** |
| Value | 17.683 × 14,476.48 = **₹2,55,987.60** |
| Ledger | C1 / B1 / gold: credit **17.683 g**, carried **₹2,55,987.60** |
| Lot | `OLDGOLD` lot, 19.500 g at 91.60 %, fine 17.862 g, cost ₹2,55,987.60 (the deduction stays in the lot as weight – a melting gain is shown by the C4 melt, V9) |
| Journal (`OLD_GOLD_RECEIVED`) | Dr inventory – old gold 2,55,987.60 / Cr *Old gold payable – customers* 2,55,987.60 |

PayOut instead: the same value paid; journal Dr inventory – old gold / Cr the bank / cash account; no ledger row.

---

## 2. Old gold on the sales invoice (C14b)

### 2.1 Rule

The customer's credited fine weight **covers the metal weight** of the invoice; making, value addition, stones, hallmarking and GST are always
paid in money (V14). The invoice names the fine weight to apply (≤ the customer's open balance for the invoice's branch and metal, ≤ the fine
weight of the invoice lines of that metal). The server allocates it to the lines in line order:

```
covered_net(line) = min(net_wt, remaining_fine ÷ purity % × 100)            (3 dp; remaining_fine reduced by covered_net × purity % ÷ 100)
covered_value     = metal_value × covered_net ÷ net_wt                       (2 dp – uses the line's own rate: locked or board)
OldGold tender    = Σ covered_value
uncovered metal   = metal_value − covered_value                              (paid by the money tenders = "additional gold weight charged")
```

Totals, GST and the other tenders follow `SalesInvoices.md` unchanged: the old gold is a **tender**, not a discount (GST on the full taxable
value – V13, accountant confirmation O-C14-2). Σ tenders = total (SI-R5).

### 2.2 Worked examples

**EX-1 (ornaments heavier – step 3).** C1's order is invoiced: necklace 22K, net **21.000 g** (fine 19.236 g), 22K rate ₹13,260 → metal value
2,78,460.00. Apply **17.683 g**: covered net 17.683 ÷ 91.6 % = **19.305 g**, covered value 2,78,460.00 × 19.305 ÷ 21.000 = **₹2,55,984.30**
(tender `OldGold`); uncovered **1.695 g = ₹22,475.70** plus value addition, making, hallmarking and GST paid by card / cash. Ledger: debit
17.683 g, carried value released ₹2,55,987.60 → **gain ₹3.30** (the 22K board rate is entered, not derived from the fine rate).

**EX-2 (old gold heavier – step 4).** Same credit, ring 22K net **15.000 g** (fine 13.740 g), metal value 1,98,900.00. Applied **13.740 g**
(capped at the lines' fine weight), tender `OldGold` **₹1,98,900.00**; carried value released 2,55,987.60 × 13.740 ÷ 17.683 =
**₹1,98,906.84** → gain ₹6.84. Remaining balance **3.943 g**, carried **₹57,080.76** → §3.

### 2.3 Business Rules

| Id | Rule |
|---|---|
| OGI-R1 | Named customer only (the walk-in holds no balance) → 400 `sales.invoice.old_gold_invalid` |
| OGI-R2 | Applied fine > 0, ≤ open balance (branch, metal) at save **and** at posting (balance row `FOR UPDATE`) → 409 `sales.old_gold.balance_insufficient`; ≤ Σ fine of the invoice's lines of the metal → 400 `sales.invoice.old_gold_exceeds_metal` |
| OGI-R3 | The tender amount is computed by the server (preview and save); a typed amount is ignored. At most one `OldGold` tender per invoice |
| OGI-R4 | Posting writes the ledger debit (fine, carried value at the balance's average carried value per fine g, 2 dp – the last application of a balance releases exactly the rest) in the posting transaction |
| OGI-R5 | Sales returns (C10b) of an invoice with an `OldGold` tender give the refund in money or credit note as today; the metal balance is **not** restored (V18) |
| OGI-R6 | KYC uses the invoice total (unchanged); the cash limit counts only cash tenders (unchanged) |

---

## 3. Old-gold balance return (C14b)

### 3.1 Process

1. *Sales → Old gold* tab *Balances* (customer metal balances per branch and metal, carried value with `inventory.cost.view`) → **Return
   balance** drawer: customer, branch, metal, fine weight to return (≤ open), mode **Cash / Bank** or **Gold**.
2. `POST /api/v1/sales/old-gold/returns` (draft), `PUT`, `…/cancel`, `…/preview`, `…/post`, `GET` list / detail / export / print.
3. **Cash / Bank:** amount = fine × fine rate of the return date (2 dp); cash-payout rule OG-R6; post → ledger debit, number `OGR/26-27/0001`,
   accounting **`OLD_GOLD_BALANCE_RETURNED`** at once.
4. **Gold:** lines of `Open` metal lots of the metal at the branch (not at a `Karigar` / `InTransit` / `Melting` location), gross × lot purity
   = fine; Σ fine = the fine to return (± 0.001 g) → 400 `sales.old_gold.return_weight_mismatch`. Post → ledger debit, outbox
   **`OldGoldReturnIssuedV1`** → Inventory posts a **`CustomerMetalIssue`** stock document (lot weight issued at average cost) and answers
   **`OldGoldReturnStockRecordedV1`** (cost per line) / **`…RefusedV1`**; then Sales publishes `OLD_GOLD_BALANCE_RETURNED` with the cost.

### 3.2 Worked example (continuing EX-2)

Balance 3.943 g, carried ₹57,080.76. **Cash** on a day with basis rate ₹14,500.00 (fine rate ₹14,514.51): paid **₹57,230.71** → **loss ₹149.95**.
**Gold**: 3.963 g of a 99.5 % bullion lot (fine 3.943 g) at the pool's average cost; difference between carried value and cost → gain / loss.

### 3.3 Business Rules

| Id | Rule |
|---|---|
| OGR-R1 | Customer has an open credit balance for branch + metal; fine > 0, ≤ open → 409 `sales.old_gold.balance_insufficient` (row lock at posting) |
| OGR-R2 | Partial returns allowed; the balance may also stay open for a later invoice (no expiry) |
| OGR-R3 | Approval: Workflow `sales.old-gold` with document kind `Return` (no rule → automatic) |
| OGR-R4 | Posted returns immutable (repository + trigger + grants); number `numbering.old-gold-return.format` `OGR/{FY:yy-yy}/{SEQ:4}` |
| OGR-R5 | Carried value released = average carried value per fine g × fine (2 dp), the whole rest when the balance reaches zero |

---

## 4. Accounting events

Every account is a mapping (fixed accounts in the template v2, §4.4); no account in code.

### 4.1 `OLD_GOLD_RECEIVED` v1 (new; publisher Sales, after the stock answer)

| Component | Side | Account |
|---|---|---|
| `MetalReceived` | Dr | inventory account of the item category (dimension itemCategory) |
| `PaidOut` | Cr | the line's bank / cash account (`BankAccountId`) – PayOut |
| `CustomerMetalPayable` | Cr | *Old gold payable – customers* – MetalCredit |

Document: `SourceModule = Sales`, type `OldGoldReceipt`, number `OG/…`, date; dimensions branch, partyCategory, itemCategory.

### 4.2 `SALES_TAX_INVOICE_POSTED` v1 – components added (optional, additive – V16)

| Component | Side | Account |
|---|---|---|
| `OldGoldApplied` | Dr | *Old gold payable – customers* (carried value released) – the Cr *PartyControl* of the tender is the existing `Tendered` pattern with the tender amount |
| `OldGoldGain` | Cr | *Old gold exchange gain / loss* (carried > tender) |
| `OldGoldLoss` | Dr | *Old gold exchange gain / loss* (carried < tender) |

EX-1: Dr *Old gold payable* 2,55,987.60 / Cr customer 2,55,984.30 / Cr gain 3.30.

### 4.3 `OLD_GOLD_BALANCE_RETURNED` v1 (new)

| Component | Side | Account |
|---|---|---|
| `PayableSettled` | Dr | *Old gold payable – customers* (carried value released) |
| `PaidOut` | Cr | bank / cash account (Cash / Bank mode) |
| `InventoryIssued` | Cr | inventory account of the lot's category at cost (Gold mode) |
| `ReturnGain` / `ReturnLoss` | Cr / Dr | *Old gold exchange gain / loss* |

### 4.4 Mapping-set template `JEWELLERY-RETAIL-IND-AS` **v2**

Added beside v1 (C11a O8 – applying v2 adds only the missing slots): accounts *Old gold payable – customers* (liability) and *Old gold
exchange gain / loss* (other income / expense) and the rules for the components of §4.1–§4.3. Client accountant confirms (O9, O-C14-3).

---

## 5. API, permissions, settings, screens

| Endpoint | Permission |
|---|---|
| `GET old-gold`, `GET old-gold/{id}`, `GET old-gold/returns…`, `GET old-gold/balances` | `sales.oldgold.view` |
| `POST/PUT old-gold`, `…/preview`, `…/cancel`, `…/retry-stock` | `sales.oldgold.create` |
| `POST old-gold/{id}/post` | `sales.oldgold.post` |
| Deduction below the setting | `sales.oldgold.override` |
| `POST/PUT old-gold/returns`, `…/preview`, `…/cancel`, `…/post`, `…/retry-stock` | `sales.oldgold.return` |
| `GET …/export` | `sales.oldgold.export` |
| `GET …/print` | `sales.oldgold.print` |
| `GET form/old-gold-balance?customerId&unitId&metalId` (invoice drawer) | `sales.invoice.view` |

Settings (company, Configuration): `sales.old-gold.deduction-percent` (default 0), `sales.old-gold.cash-payout-limit` (default 10000; 0 = off –
V11), `numbering.old-gold.format`, `numbering.old-gold-return.format`. Workflow type `sales.old-gold` (kinds `Receipt` / `Return`, amount).

Screens: *Sales → Old gold* (menu after *Returns*) with tabs *Receipts*, *Balances*, *Returns*; New old-gold receipt drawer (weights with the
server preview, settlement switch, payment, order picker); Return balance drawer; detail views with lots, ledger, approval, stock document,
journal, print (`sales-old-gold`, `sales-old-gold-return`, logo from `docs/reference`, customer declaration). Invoice drawer: **Old gold**
block (customer's balance per metal, *Apply* fine weight, preview of covered / uncovered weight per line), tender `OldGold` read-only;
*Invoice order* pre-fills it from the order's linked receipts. Help per screen. User ids never shown.

---

## 6. Acceptance criteria (`OldGold.Tests.ps1`)

| Id | Sub | Criterion |
|---|---|---|
| OG-00 | a | Schema (tables, checks, guards, grants), keys, settings, menu *Old gold*, Workflow type `sales.old-gold`; catalogue 21 events; Inventory types `OldGoldReceipt`, `CustomerMetalIssue`; template v2 |
| OG-01 | a | **OG-1** MetalCredit: figures exact (net, fine, credited, fine rate, value), number `OG/…`, lot created (purity, fine, cost), ledger credit, journal Dr inventory / Cr *Old gold payable* |
| OG-02 | a | PayOut by cash and by bank: journal to the account; no ledger row; walk-in PayOut with name and mobile; walk-in MetalCredit 400 |
| OG-03 | a | Validation: registered customer 400, line rules, metal mixed, deduction below the setting without override 403 / with override audited, `rate.missing` 422, order of another customer 400 |
| OG-04 | a | KYC and cash payout limit: ≥ threshold without KYC 422; cash payouts of one customer on one day (receipts + returns) reaching the limit 422 with the total; 0 = off; refusals audited |
| OG-05 | a | Approval: rule matches → pending, approve → posted, reject → draft stays; no rule → automatic |
| OG-06 | a | Immutability by direct SQL as the runtime role (receipt, lines, ledger rows); gapless numbers incl. a failed posting |
| OG-07 | a (outage) | Inventory stopped → stock `Pending`, accounting after restart; refusal → `Failed`, *Retry stock* posts; Engine stopped → accounting *Pending* → *Posted* |
| OG-08 | a | End-to-end step 2: the old-gold lot issued to a karigar by `MI/…`; lot leaves the branch's available stock; JW balance rule holds |
| OG-09 | b | **EX-1**: invoice of the linked order, apply 17.683 g → covered 19.305 g, tender 2,55,984.30, uncovered charged, GST on the full value, gain 3.30, balance 0 |
| OG-10 | b | **EX-2**: applied capped at 13.740 g; gain 6.84; remaining 3.943 g / ₹57,080.76; over-application 400 / 409; walk-in 400; two parallel invoices cannot overdraw the balance |
| OG-11 | b | Balance return **Cash**: amount at the return-date fine rate, loss / gain exact, cash-payout limit applied, number `OGR/…` |
| OG-12 | b | Balance return **Gold**: bullion lot issued (`CustomerMetalIssue`), cost from Inventory, gain / loss; weight mismatch 400; lot at a karigar refused |
| OG-13 | b | Ledger rule: Σ ledger = balance per customer, branch and metal; GL *Old gold payable* = Σ carried value of open balances (operational reconciliation check matched; drift detected) |
| OG-14 | b | Permissions and data scopes: keys 403; a branch user sees only its branch's receipts and balances; masking of mobile / KYC in lists, export, print, audit |
| OG-15 | b (outage) | Inventory stopped during a gold return → *Pending* → recorded after restart; Engine stopped → *Pending* → *Posted* |

Closed suites that change with C14 (reported at G3): `EventMapping` / `SalesInvoices` SI-00 catalogue counts (19 → 21), `Stock` (type list),
`SalesInvoices` tender list, `OperationalReports` / `Phase4Recon` (template v2, the new reconciliation check), suites counting menu items,
permission keys or Workflow types.

---

## 7. As-built C14a (2026-12-26)

| Id | As built |
|---|---|
| AB-C14a-1 | The old-gold lot is a metal lot valued **Average** (the average gold pool, §1.3 step 4): the receipt value is added to the company's gold cost pool, not stored as the lot's own cost (`cost_received` 0, as for every average lot). Worked example OG-1: the pool grows by 17.862 g fine and ₹2,55,987.60; a later metal issue is valued at the pool's average (OG-08) |
| AB-C14a-2 | A rejected receipt goes back to `Draft` with the reason (there is no `Rejected` status); it can be changed and posted again. A posting that fails after the approval (period closed) also returns to `Draft` with the code |
| AB-C14a-3 | `OLD_GOLD_RECEIVED` is published only after Inventory's answer `OldGoldStockRecordedV1`; a refusal (`OldGoldStockRefusedV1`) leaves stock `Failed`, no accounting, *Retry stock* (`sales.oldgold.create`) |
| AB-C14a-4 | Inventory: dedicated document and movement type `OldGoldReceipt`, number format `numbering.stock-old-gold.format` (`OGS/{FY:yy-yy}/{SEQ:4}`); no Inventory accounting event (the value travels on Sales' event) |
| AB-C14a-5 | Template v2 has separate gain (4970) and loss (7897) accounts for the balance return (§4.4 named one exchange gain / loss account); used from C14b |
| AB-C14a-6 | The preview's `kycRequired` is true only when *Post* will refuse: value ≥ threshold and not a named customer with verified KYC |
| AB-C14a-7 | Each accounting contract has its Engine consumer: `OldGoldReceivedAccountingPostedHandler` in the Accounting Engine (the plan said no Engine code) |
| AB-C14a-8 | The Sales reconciliation source reader already includes old-gold receipts (events, documents without event, stock legs); the Reporting check C stays in C14b |
| AB-C14a-9 | Order and invoice drawers' customer look-ups accept `sales.oldgold.view`, so an old-gold clerk without order or invoice rights can pick a customer |

## 8. As-built C14b (2026-12-26)

| Id | As built |
|---|---|
| D-C14b-1 | The invoice carries old gold as its own tender mode `OldGold` and four new optional components of `SALES_TAX_INVOICE_POSTED` (v2): `OldGoldTendered` (Cr party, the covered value settling the invoice item), `OldGoldApplied` (Dr old gold payable, the carried value released), `OldGoldGain` (Cr) / `OldGoldLoss` (Dr). Template **v3** of `JEWELLERY-RETAIL-IND-AS` (112 rules) adds them on 21301 / 4970 / 7897; v1 and v2 stay loaded |
| AB-C14b-1 | Test numbering: C14a used OG-09..OG-11 for branch scope, the cash limit across branches and average cost, so the §6 C14b rows run as OG-12 (schema, invoice mappings, EX-1), OG-13 (EX-2, invoice rules, parallel invoices), OG-14 (cash return), OG-15 (gold return), OG-16 (ledger rule, check C by SQL, immutability), OG-17 (permissions, scope) and OG-18 (outage, `-IncludeOutageTests`) |
| AB-C14b-2 | EX-1 is invoiced as a stock sale of the customer, not through the order: old gold applies on any invoice of the named customer at the branch, and the balance's order link is information only (the order's own invoicing is the C9b flow, unchanged) |
| AB-C14b-3 | The balance check of an invoice runs at save, preview and post; at posting the balance row is locked `FOR UPDATE`, so of two invoices posted at the same moment on one balance one posts and the other answers 409 `sales.old_gold.balance_insufficient` (an approved invoice whose posting fails this way returns to Draft with the reason) |
| AB-C14b-4 | The balance return is the aggregate `OldGoldReturn` (tables `old_gold_returns` / `old_gold_return_lines`, guards and grants as the receipt's), number `OGR/{FY:yy-yy}/{SEQ:4}` (`numbering.old-gold-return.format`), approval through Workflow type `sales.old-gold` (the answer is routed by the submission id); the approval amount of a gold return is the carried value of the fine returned |
| AB-C14b-5 | Returns waiting for approval (`Submitted`) reserve their fine: the available fine of the form and the preview is the balance less those returns; the posting checks the balance again under its row lock |
| AB-C14b-6 | Cash returns count toward the cash payout limit of the customer and day together with cash payouts of old-gold receipts (named customers; `sales.old-gold.cash-payout-limit`), refused 422 `sales.old_gold.cash_limit` at Post and audited `sales.old-gold.cash-limit-refused` |
| AB-C14b-7 | A gold return gives lots of the return's metal at the branch (open weight, not at a karigar, in-transit or melting location, category of kind Metal); the lots' fine must equal the fine returned (± 0.001 g) else 400 `sales.old_gold.return_weight_mismatch`. Inventory issues them as one `CustomerMetalIssue` document (`CMI/{FY:yy-yy}/{SEQ:4}`, `numbering.stock-customer-metal.format`, movement `CustomerMetalIssue`) valued as every issue (pool average); it answers `OldGoldReturnStockRecordedV1` with the cost per return line (reusing `StockSaleLine`) or `OldGoldReturnStockRefusedV1` (*Retry stock*, `sales.oldgold.return`); `OLD_GOLD_BALANCE_RETURNED` is published after the answer |
| AB-C14b-8 | `OLD_GOLD_BALANCE_RETURNED` components: `PayableSettled` (Dr, carried value released), `PaidOut` (Cr, cash / bank account, Cash and Bank) or `InventoryIssued` (Cr, per category at cost, Gold), `ReturnGain` (Cr) / `ReturnLoss` (Dr) for the difference; zero lines are left out |
| AB-C14b-9 | Reporting check **C** (customer old-gold payable ↔ GL): the carried total of Sales' metal balances (service-only gRPC `CustomerMetalLedger.GetBalances`, `reports`-side `accounting.reconcile`) against the GL of the accounts mapped to `Reporting:Operational:CustomerMetalPayableComponents` (`OLD_GOLD_RECEIVED:CustomerMetalPayable:Cr`, `OLD_GOLD_BALANCE_RETURNED:PayableSettled:Dr`). Deviation: no account mapped is not `accounts_missing` (GL counts as zero) so companies without old gold keep running; an account shared with the stock or karigar payable checks ends the run `accounts_ambiguous`. Amended by AB-C14b-13/14 (G3-C14b follow-up): the stock check now includes the optional old-gold stock slots, and an unmapped old-gold slot is a C drift instead of Matched |
| AB-C14b-10 | Return validation codes are 400 on their field: `return_mode_invalid` (mode), `return_lot_invalid` / `return_weight_mismatch` (lines), `return_fine_invalid` (fine weight); the dev harness (Sample) can publish `OldGoldReturnIssuedV1` for OG-18 |
| AB-C14b-11 | Screens: *Sales → Old gold → Returns* (list, export, *Return balance* drawer with the server's figures, detail, voucher `sales-old-gold-return`); the invoice drawer's *Old gold* block; the operational run screens show check C (column, drawer pair, status card, help) |
| AB-C14b-12 | Outage cases (§6 row b) as proved by OG-18: a gold return reads its lots and categories from Inventory on post, so with Inventory **stopped** the post is refused 503 and nothing is numbered; the *Pending* stock state is produced by holding Inventory's consumer back (insert revoked) instead, then *Failed* / *Retry stock* / dead-letter replay. With the Engine stopped a **gold** return posts and is issued with accounting *Pending*, journalled after the restart; a **Cash / Bank** return re-checks its account through the Engine on post and is refused 503, still an unnumbered draft (as SO-12's advance), and posts after the restart |
| AB-C14b-13 | G3-C14b item 1: a gold return posted in Sales but missing in Inventory is check **K** (Sales' `ListStockLegs` lists an `OldGoldReturn` of mode Gold with stock *Failed*, or *Pending* past the pending age; proved by OG-18 through the probe's `legdocs-Sales`); a wrong value is check **S**, whose accounts now include `Reporting:Operational:OldGoldStockComponents` (`OLD_GOLD_RECEIVED:MetalReceived:Dr`, `OLD_GOLD_BALANCE_RETURNED:InventoryIssued:Cr`; optional, never `accounts_missing`), proved by Phase4Recon RC-08c with the old-gold slots mapped to a separate account; a missing or mismatched journal stays check **D** |
| AB-C14b-14 | G3-C14b item 2: when any `CustomerMetalPayableComponents` or `OldGoldStockComponents` slot has no active mapping rule, check C records the difference kind `CustomerMetalMapping` (*Old-gold mapping missing*, naming the slots; migration `OperationalOldGoldMapping`), so C is never Matched without its mapping (Phase4Recon RC-08d). Superseded in part by AB-C14b-18: a company that does not use old gold (no activity, no payable balance) shows C as Not applicable instead of Drift. A mapped account without postings while balances are carried is the existing `CustomerMetalPayable` difference |
| AB-C14b-15 | G3-C14b item 3: the old-gold cash payout limit adds cash payouts of receipts and cash balance returns of the customer and day across every branch of the company (walk-in by mobile); proved in both directions by OG-19 (a B2 purchase blocks a B1 return; a B1 return blocks a B2 purchase; a bank return is not limited) |
| AB-C14b-16 | G3-C14b item 4: CR-08 also proves the sales cash limit across branches (a B2 receipt is refused counting the B1 cash). A cash old-gold payout to a walk-in without name and mobile is refused 400 `sales.old_gold.walk_in_details` (OG-02). Open for decision: a sales-return cash refund to a walk-in is not refused without a mobile; it is bounded by the cash tendered on that invoice |
| AB-C14b-17 | G3-C14b item 5: old gold applied on an invoice made from a sales order (order line linked, order Invoiced, balance and payable released) is proved by OG-20 |
| AB-C14b-18 | Check C for a company that does not use old gold (2026-12-27, amends AB-C14b-14): with an old-gold slot unmapped, no old-gold activity in Sales and no balance on the payable accounts, C is **Not applicable** – information row `CustomerMetalNotApplicable` and run flag `customer_metal_applicable` (migration `OperationalCustomerMetalNotApplicable`; existing runs keep `true`), never drift, never Matched, neutral on the reconciliation screen (card, runs table "n/a", drawer). Message "Old gold is not used by this company." with no slot mapped, "Old-gold set-up is incomplete; not used yet." naming the missing slots when some are. Activity: Sales' `CustomerMetalLedger.GetBalances` field `has_activity` (explicit presence; missing → run Failed `dependency_unavailable`) – any old-gold receipt (paid at once or credited), balance return or invoice with an old-gold tender ever posted (`posted_at` set; later cancellation or reversal keeps it), or any customer metal ledger row. The payable accounts are found through every rule of the payable slots, active or deactivated – no account code in code; **accepted gap:** a balance on an account that no old-gold rule ever targeted is not seen. Tests RC-08d (changed), RC-08e, RC-18. Shown on the reconciliation screen only (no dashboard tile, no export) |

## CLAUDE **Important**

- Never hardcode accounts, mappings, rates, deduction %, KYC or cash thresholds, number formats or approval levels in business logic; they are
  mappings, board rates, settings and Workflow rules.
- Operational services never write GL; only the Accounting Engine posts, from accounting events.
- Posted documents and ledger rows are immutable (repository, DB trigger, grants).
- Customer mobile and KYC numbers are sensitive (masked in lists, exports, prints and the audit; never logged); cost and carried value are
  shown only with `inventory.cost.view`.
- No unit tests (CLAUDE.md §8); runtime suites only.

© 2026 NEXORA · admin@nexroa.com
