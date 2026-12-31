# C14a – Old gold at weighted average cost: worked example (D-C14a-7)

**Purpose:** for the client accountant to confirm the valuation of old gold bought from customers.
**Status:** awaiting the accountant's confirmation (G3-C14a item 4).
**Source of the figures:** runtime test `OldGold.Tests.ps1` OG-11, test company, 26-12-2026. The figures are taken from the system's own records (Inventory gold pool and the general ledger), not calculated by hand.

---

## 1. The rule being confirmed

1. Inventory values gold of the same metal at **weighted average cost** in one pool per company (Ind AS 2.25: the weighted average cost formula). The pool holds a fine weight in grams and a value.
2. Old gold bought from a customer **enters the pool at the price paid**:
   - pool fine weight + fine grams bought;
   - pool value + price paid.
3. Gold that **leaves the pool** (issued to a karigar, melted, sold as metal) is valued at the **pool average at that moment**, not at the price paid for that lot:
   - issue value = pool value × fine issued ÷ pool fine weight (rounded to the paisa).
4. No gain or loss is recognised when old gold is bought or issued. A purchase below or above the average changes the average of all gold in the pool.
5. The general ledger stock account always equals the Inventory pool value, because every pool movement is journalled at the same amount.

## 2. Worked example

Gold pool of the company (22K / 24K gold, all as fine gold):

| Step | Event | Fine weight (g) | Value (₹) | Average (₹ per fine g) |
|---|---|---:|---:|---:|
| 0 | Pool before the purchase | 22.326 | 3,21,837.85 | 14,415.38 |
| 1 | **Old gold bought** from customer C2: 6.000 g of 22K at 91.60 %, 10 % deduction, paid by bank transfer | + 5.496 | + 71,600.67 | price paid 13,027.78 |
| | Pool after the purchase | 27.822 | 3,93,438.52 | 14,141.27 |
| 2 | **The same lot issued** to the karigar (5.496 g fine), valued at the pool average | − 5.496 | − 77,720.44 | 14,141.27 |
| | Pool after the issue | 22.326 | 3,15,718.08 | 14,141.27 |

The price paid (₹13,027.78 per fine g) is lower than the pool average (₹14,415.38). So:

- the lot leaves the pool at **₹77,720.44**, not at the **₹71,600.67** paid for it;
- the difference of **₹6,119.77** is spread over the gold still in the pool. The 22.326 g remaining are now carried at ₹3,15,718.08 instead of ₹3,21,837.85: ₹6,119.77 less, an average of ₹14,141.27 instead of ₹14,415.38.

## 3. Journals

Accounts of the client's mapping set (JEWELLERY-RETAIL-IND-AS v2). The test company posts the same lines on stand-in accounts of its test chart (1131 / 1112 / 1141); the amounts are those of the test.

**Step 1 – old gold bought (event `OLD_GOLD_RECEIVED`, posted by the Accounting Engine)**

| Account | Debit (₹) | Credit (₹) |
|---|---:|---:|
| 1114 Stock-in-trade | 71,600.67 | |
| Bank account used for the payment | | 71,600.67 |

**Step 2 – lot issued to the karigar (event `JOBWORK_METAL_ISSUED`)**

| Account | Debit (₹) | Credit (₹) |
|---|---:|---:|
| 1116 Stock with job workers | 77,720.44 | |
| 1114 Stock-in-trade | | 77,720.44 |

When the customer is given a metal credit instead of a payment (settlement *MetalCredit*), step 1 credits **21301 Old gold payable – customers** instead of the bank. The stock side is the same.

## 4. Stock equals the general ledger

The test checks that the Inventory gold pool value equals the balance of the stock account (stand-in 1131) at each point:

| Point | Inventory pool value (₹) | GL stock balance (₹) | Equal |
|---|---:|---:|---|
| Before the purchase | 3,21,837.85 | 3,21,837.85 | Yes |
| After the purchase | 3,93,438.52 | 3,93,438.52 | Yes |
| After the issue | 3,15,718.08 | 3,15,718.08 | Yes |

In the client's set, the same holds for the whole inventory: Inventory's stock value equals GL 1114 + 1116. This is check S of the operational reconciliation.

## 5. Questions for the accountant

1. Is weighted average cost per metal per company the agreed cost formula for old gold, or should old gold be kept at its own purchase cost until it is refined or sold (specific identification)?
2. Is it right that no gain or loss is recognised when the issue value differs from the price paid for that lot?
3. Are the accounts used (stock, bank or customer metal payable, gold with karigars) the ones the client wants in the mapping set?

---

© 2026 NEXORA · admin@nexroa.com
