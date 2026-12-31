import type { ScreenHelp } from '../models/helpModels';

/** Help of Purchasing → Supplier bills (SupplierBills.md §1.2–§1.11). */
export const supplierBillsHelp: ScreenHelp = {
  screen: 'Supplier bills',
  summary: 'Records the bills of suppliers and karigars: metal, jewellery, stones and services with GST, then posts them to stock and the accounts.',
  purpose: [
    'A supplier bill is entered as the supplier printed it: their bill number and date, one line per item with category, weights and amount.',
    'Metal and jewellery lines are received into stock as lots when the bill is posted; stone and service lines post only their value.',
    'Posting creates the journal (inventory, input GST, supplier payable) automatically and an open item due on the due date.',
  ],
  permissions: [
    { title: 'View (purchasing.bill.view)', description: 'Open the list and the bills of your branches.' },
    { title: 'Create (purchasing.bill.create)', description: 'Create, change and cancel drafts and attach the scanned bill.' },
    { title: 'Post (purchasing.bill.post)', description: 'Send a draft for approval; it is posted when the approval is complete.' },
    { title: 'Export (purchasing.bill.export)', description: 'Export the list as CSV or PDF (audited; GSTINs masked).' },
    { title: 'Override tax (purchasing.bill.override-tax)', description: 'Choose another GST code than the category default (audited, separate approval).' },
  ],
  features: [
    { title: 'Line grid', description: 'Description, category, gross, purity %, fine, amount; jewellery lines also stone and net weight.' },
    { title: 'Board-rate hint', description: 'Shows the board rate of the metal on the bill date; "Use board rate" sets amount = fine × rate (still editable).' },
    { title: 'GST %', description: 'Defaults by category — confirm with your accountant. Suppliers on composition, unregistered or overseas charge no GST.' },
    { title: 'Scanned bill', description: 'Attach the supplier\'s PDF or image after saving the draft; it is required before posting when the company setting says so.' },
  ],
  tasks: [
    {
      title: 'Enter a supplier bill',
      steps: ['Click New supplier bill.', 'Choose the supplier or karigar, enter their bill number and date.', 'Add the lines; the totals update from the server.',
        'Choose the receiving location for metal and jewellery.', 'Save the draft, attach the scanned bill and click Post bill.'],
    },
    { title: 'Match the printed total', steps: ['Open More.', 'Enter the round-off (at most the company limit, usually ₹1.00) so the bill total equals the supplier\'s total.'] },
  ],
  workflows: [
    { title: 'Bill', description: 'Draft → Submitted (approval) → Posted (number, journal, stock receipt) or Rejected with the reason.' },
    { title: 'After posting', description: 'The accounts show Posted with the journal link; the stock shows the receipt number and a lot per line.' },
  ],
  insights: [{ title: 'Bill total', description: 'Taxable value + GST + round-off, as computed by the server preview.' }],
  tips: [
    'Every figure shown before posting (fine weights, board-rate amounts, GST, totals) comes from the server; nothing is computed in the browser.',
    'The same supplier bill number cannot be entered twice for one supplier in one financial year.',
    'If tax rates change after saving, posting asks you to save the bill again.',
  ],
  related: [
    { path: '/masters/suppliers', label: 'Suppliers and karigars' },
    { path: '/inventory/stock', label: 'Stock' },
    { path: '/accounts/journals', label: 'Journals' },
    { path: '/accounts/approvals', label: 'My approvals' },
  ],
};

/** Help of Purchasing → Supplier payments (SupplierPayments.md §1.1–§1.7). */
export const supplierPaymentsHelp: ScreenHelp = {
  screen: 'Supplier payments',
  summary: 'Pays suppliers and karigars: settles their open bills (with the early payment discount of their terms) or pays an advance, then posts to the accounts.',
  purpose: [
    'A payment is made from a bank or cash account and settles one or more open bills of the supplier; the part not allocated stays as an advance.',
    'Posting creates the journal automatically (supplier payable to bank, early discount to discount received) and settles the chosen bills.',
  ],
  permissions: [
    { title: 'View (purchasing.payment.view)', description: 'Open the list, the payments of your branches and the supplier\'s open bills.' },
    { title: 'Create (purchasing.payment.create)', description: 'Create, change and cancel drafts.' },
    { title: 'Post (purchasing.payment.post)', description: 'Send a draft for approval; it is posted when the approval is complete.' },
    { title: 'Discount (purchasing.payment.discount)', description: 'Change the proposed early payment discount (audited).' },
    { title: 'Export (purchasing.payment.export)', description: 'Export the list as CSV or PDF (audited).' },
  ],
  features: [
    { title: 'Balance', description: 'Shown under the supplier: open bills minus advances and credit notes, from the accounts.' },
    { title: 'Open bills', description: 'Our bill number with the supplier\'s number below, due date and outstanding; only bills of your branches.' },
    { title: 'Early discount', description: 'Proposed when a bill is paid in full within the supplier\'s discount days (terms on the supplier).' },
    { title: 'Allocate all', description: 'Fills the bills oldest due first until Paying is used up; with Paying empty it settles every bill.' },
    { title: 'Cash limit', description: 'Cash paid to one supplier on one day is limited by the company setting; a payment over it is refused and audited.' },
    { title: 'Fine gold weight', description: 'With purchasing.metal.settle, a new payment can switch to Fine gold weight: metal owed to a karigar (shown as Owed on the karigar) is settled with metal from stock and sent for approval (see Karigar metal).' },
  ],
  tasks: [
    {
      title: 'Pay a supplier',
      steps: ['Click New supplier payment.', 'Choose the supplier, the date, the mode and the account to pay from (cheque: number and date).',
        'Enter the amounts to allocate, or click Allocate all.', 'Check the totals and click Post payment.'],
    },
    { title: 'Pay an advance', steps: ['Enter Paying without allocating any bill (or more than the allocations); the rest is an advance.'] },
  ],
  workflows: [
    { title: 'Payment', description: 'Draft → Submitted (approval) → Posted (number PP/…, journal, bills settled) or Rejected with the reason.' },
    { title: 'Bill already settled', description: 'If a bill was settled elsewhere meanwhile, posting is refused (allocation.exceeds_open); change the allocation and post again.' },
  ],
  insights: [{ title: 'Paying', description: 'Money leaving the bank = allocated money + advance; the early discount settles bills without money.' }],
  tips: [
    'Every figure shown before posting (discounts, totals, advance) comes from the server; nothing is computed in the browser.',
    'A posted payment is never changed; a wrong payment is reversed in the accounts.',
    'The early discount does not adjust GST; confirm the treatment with your accountant.',
  ],
  related: [
    { path: '/purchasing/bills', label: 'Supplier bills' },
    { path: '/accounts/journals', label: 'Journals' },
    { path: '/accounts/approvals', label: 'My approvals' },
    { path: '/accounts/posting-exceptions', label: 'Posting exceptions' },
  ],
};

/** Help of Purchasing → Purchase returns (SupplierBills.md §2). */
export const purchaseReturnsHelp: ScreenHelp = {
  screen: 'Purchase returns',
  summary: 'Returns goods or value to a supplier against a posted bill: a debit note that sends the stock back and reduces what you owe, with the GST reversed.',
  purpose: [
    'A purchase return (debit note) is made against one posted supplier bill; each line returns part of a bill line.',
    'Metal and jewellery lines take back weight from the bill\'s lot, or jewellery pieces tagged from that lot; stone and service lines return a value only.',
    'Posting issues the stock back to the supplier in Inventory and then creates the journal automatically (supplier payable, inventory at stock value, input GST reversed).',
  ],
  permissions: [
    { title: 'View (purchasing.return.view)', description: 'Open the list, the returns of your branches and what a bill can still return.' },
    { title: 'Create (purchasing.return.create)', description: 'Create, change and cancel drafts.' },
    { title: 'Post (purchasing.return.post)', description: 'Send a draft for approval (posted when approved) and retry a failed stock issue.' },
    { title: 'Export (purchasing.return.export)', description: 'Export the list as CSV or PDF (audited).' },
  ],
  features: [
    { title: 'Can return', description: 'Per bill line: gross weight and amount left after the other returns (drafts included), and the open weight of its lot.' },
    { title: 'Amount', description: 'Blank = in proportion to the returned weight; enter another value if the supplier agreed one (up to what is left).' },
    { title: 'GST', description: 'Reversed at the bill\'s own rates, in proportion to the amount; the return that takes the rest of a line takes the rest of its tax.' },
    { title: 'Tag numbers', description: 'For jewellery tagged after receipt: enter the tag numbers of the pieces made from the bill\'s lot.' },
  ],
  tasks: [
    {
      title: 'Return goods to a supplier',
      steps: ['Click New purchase return and choose the posted bill (or open the bill and click Return…).', 'Tick the lines to return and enter the gross weight or the tag numbers.',
        'Enter the reason; check the debit note total.', 'Click Post return.'],
    },
    { title: 'Stock return failed', steps: ['When Inventory could not issue the stock, bring the stock back to the bill\'s branch and click Retry stock issue.'] },
  ],
  workflows: [
    { title: 'Return', description: 'Draft → Submitted (approval) → Posted (number DN/…, stock issued, journal) or Rejected with the reason.' },
    { title: 'Settlement', description: 'The debit note settles the bill as far as it is still open; any rest stays a credit note for a later payment.' },
  ],
  insights: [{ title: 'Price variance', description: 'The difference between the returned amount and the stock value Inventory removes is posted as purchase price variance.' }],
  tips: [
    'Every figure shown before posting (amounts, GST shares, totals) comes from the server; nothing is computed in the browser.',
    'Stock moved to another branch, melted or sold cannot be returned against the bill.',
    'A posted return is never changed; the bill itself never changes either.',
  ],
  related: [
    { path: '/purchasing/bills', label: 'Supplier bills' },
    { path: '/purchasing/payments', label: 'Supplier payments' },
    { path: '/inventory/stock', label: 'Stock' },
    { path: '/accounts/journals', label: 'Journals' },
  ],
};

/** Help of Purchasing → Job work (KarigarJobWork.md §2). */
export const jobWorkHelp: ScreenHelp = {
  screen: 'Job work',
  summary: 'Orders jewellery from karigars, issues them metal, takes metal back and receives the finished pieces into stock.',
  purpose: [
    'A job order tells a karigar what to make: category, purity, pieces, the agreed wastage % and making charge per gram.',
    'Metal issued to a karigar stays our stock at the karigar\'s location; the karigar\'s fine balance shows how much they hold.',
    'A receipt takes the finished pieces into stock (tagged by Inventory) and consumes their fine weight plus the wastage allowance from what the karigar holds.',
    'Posting moves the stock in Inventory first; the journal follows automatically with the values Inventory answers.',
  ],
  permissions: [
    { title: 'View (purchasing.jobwork.view)', description: 'Open the job orders, metal documents and receipts of your branches.' },
    { title: 'Create (purchasing.jobwork.create)', description: 'Create, confirm, complete and cancel job orders.' },
    { title: 'Issue (purchasing.jobwork.issue)', description: 'Draft and post metal issues and returns; retry a refused stock movement.' },
    { title: 'Receive (purchasing.jobwork.receive)', description: 'Draft and post receipts of finished pieces; retry a refused stock movement.' },
    { title: 'Export (purchasing.jobwork.export)', description: 'Export the lists as CSV or PDF (audited).' },
    { title: 'Stock cost (inventory.cost.view)', description: 'See the stock values Inventory answered; without it they are hidden.' },
  ],
  features: [
    { title: 'Consumption', description: 'Per piece: fine of the net weight (gross − stones) plus the allowance (net × wastage % ÷ 100).' },
    { title: 'Owed metal', description: 'When a receipt consumes more than the karigar holds, the excess is metal owed to the karigar, valued at the day\'s board rate of the basis purity.' },
    { title: 'Charges', description: 'Making (net × rate per gram), stone values and hallmarking are accrued to the karigar with the receipt.' },
    { title: 'HUID', description: 'Six letters or digits; required for categories that need hallmarking, and never used twice.' },
  ],
  tasks: [
    { title: 'Order from a karigar', steps: ['Click New job order, choose the branch and karigar.', 'Add the lines (wastage and making fill in from the category).', 'Click Confirm order (numbered JO/…).'] },
    { title: 'Issue metal', steps: ['Open the order and click Issue metal (or Issue metal on the Metal tab).', 'Choose the metal and the lots and enter the gross weight.', 'Check the karigar balance and click Post issue.'] },
    { title: 'Receive pieces', steps: ['Open the order and click Receive pieces.', 'For each piece choose the order line, enter gross and stone weight, stones, hallmarking and HUID.',
      'Check the consumption and any owed metal, then click Post receipt.'] },
    { title: 'Stock refused', steps: ['When Inventory refused the movement (for example the lot was used meanwhile), correct the stock and click Retry stock.'] },
  ],
  workflows: [
    { title: 'Job order', description: 'Draft → Open (confirmed) → Completed when every piece is received or when closed by hand; Cancelled while no piece is received.' },
    { title: 'Metal and receipts', description: 'Draft → Posted (number MI/…, MR/… or JR/…); no approval. A posted document is never cancelled.' },
  ],
  insights: [{ title: 'Owed metal blocks issues', description: 'While metal is owed to a karigar, no new metal can be issued to them until it is settled.' }],
  tips: [
    'Every weight and value before posting comes from the server preview; nothing is computed in the browser.',
    'One job order is for one metal.',
    'The karigar\'s ledger on Karigar metal shows every issue, return and receipt with the running balance.',
  ],
  related: [
    { path: '/purchasing/karigar-metal', label: 'Karigar metal' },
    { path: '/inventory/stock', label: 'Stock' },
    { path: '/accounts/journals', label: 'Journals' },
  ],
};

/** Help of Purchasing → Karigar metal (KarigarJobWork.md §2.4). */
export const karigarMetalHelp: ScreenHelp = {
  screen: 'Karigar metal',
  summary: 'The fine metal each karigar holds or is owed, by branch and metal, with the full ledger, and the fine-gold settlements of owed metal.',
  purpose: [
    'Dr: the karigar holds our metal (issued and not yet consumed or returned).',
    'Cr: the karigar used more metal than they held; the owed metal is shown with its value.',
  ],
  permissions: [
    { title: 'View (purchasing.metal.view)', description: 'Open the balances and ledgers of your branches.' },
    { title: 'Export (purchasing.metal.export)', description: 'Export balances, ledgers and settlements as CSV or PDF (audited).' },
    { title: 'Settle (purchasing.metal.settle)', description: 'Settle metal owed to a karigar with metal from stock (here or in the payment modal) and submit it for approval.' },
    { title: 'Approve (purchasing.metal.approve)', description: 'Approve fine-gold settlements in the approvals inbox, as the approval rules route them.' },
  ],
  features: [
    { title: 'Ledger', description: 'Click a row for the karigar\'s movements: opening balance, each document and the running balance.' },
    { title: 'Settled karigars', description: 'Switch on Show settled karigars to include zero balances.' },
    { title: 'Settlements', description: 'The Settlements tab lists fine-gold settlements: the fine given, the payable relieved and, after posting, the stock cost and the gain or loss (money only with inventory.cost.view).' },
  ],
  tasks: [{ title: 'Check a karigar', steps: ['Choose the branch (optional).', 'Search the karigar and click the row.', 'Export the ledger if needed.'] },
    { title: 'Settle owed metal', steps: ['Open Settlements and choose New settlement (or Supplier payments → New → Fine gold weight).', 'Choose the branch, karigar and owed metal.', 'Add the metal lots and gross weights; check owed fine before and after.', 'Submit for approval; it posts once approved.'] }],
  workflows: [{ title: 'Fine-gold settlement', description: 'Draft → submitted for approval → approved and posted: the metal leaves stock, the owed metal and the payable fall; Inventory values the metal and the accounts record any gain or loss.' }],
  insights: [],
  tips: ['The ledger is append-only: corrections are made with new documents, never by changing a posted one.'],
  related: [{ path: '/purchasing/job-work', label: 'Job work' }],
};
