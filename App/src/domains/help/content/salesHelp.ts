import type { ScreenHelp } from '../models/helpModels';

/** Help of Sales → Orders (SalesOrders.md §1 – §5). */
export const salesOrdersHelp: ScreenHelp = {
  screen: 'Sales orders',
  summary: 'Books custom, stock reservation and repair orders, estimates them at the day\'s gold rate, takes booking advances and cancels orders with a refund or forfeit.',
  purpose: [
    'A custom order describes the jewellery the customer wants: category, karat, estimated weights, making charge, wastage, stones and design photos.',
    'The estimate comes from the price engine: metal value at the board rate, value addition (wastage), making, stones, hallmarking and output GST.',
    'Confirming a rate-fixed order locks today\'s rate of each karat in Inventory for the estimated net weight plus a tolerance; the lock is never released.',
    'A repair order charges a service on the customer\'s own piece; it has no gold rate and no karigar.',
    'A stock reservation holds tagged pieces in stock for the customer from confirmation until the sale or the cancellation.',
    'A custom order with a karigar gets a draft job order in Purchasing at confirmation; the job order moves the order to In production and Ready.',
    'Booking advances (AR/…) are posted by the Accounting Engine as advances of the customer, without GST.',
  ],
  permissions: [
    { title: 'View (sales.order.view)', description: 'Open the orders of your branches and their design photos.' },
    { title: 'Create (sales.order.create)', description: 'Create, change and cancel draft orders; add design photos to drafts.' },
    { title: 'Confirm (sales.order.confirm)', description: 'Confirm a draft: rate lock, number SO/… and frozen items.' },
    { title: 'Edit (sales.order.edit)', description: 'Change the promised delivery and notes, mark an order ready and add photos after confirmation.' },
    { title: 'Advance (sales.order.advance)', description: 'Receive booking advances, at confirmation or later.' },
    { title: 'Cancel (sales.order.cancel)', description: 'Cancel a confirmed order; with an advance, split it into refund and forfeit (may need approval).' },
    { title: 'Print (sales.order.print)', description: 'Print the order and its advance receipts as PDF.' },
    { title: 'Override pricing (sales.order.override-pricing)', description: 'Enter a making charge or wastage other than the category\'s; every override is audited.' },
    { title: 'Export (sales.order.export)', description: 'Export the list as CSV or PDF (audited).' },
    { title: 'Tax id (parties.taxid.reveal)', description: 'See the customer\'s full GSTIN; without it only the last four characters are shown.' },
  ],
  features: [
    { title: 'Category defaults', description: 'Choosing the category fills in its karat, making charge (per gram, per piece or % of metal) and wastage %.' },
    { title: 'Live estimate', description: 'The estimate updates as you type; the browser never computes a value. GST is IGST for another state, CGST + SGST within the state.' },
    { title: 'Rate lock', description: 'Rate-Fixed orders lock the rate of each karat at confirmation for the estimated net weight plus the tolerance % (company setting).' },
    { title: 'Advances', description: 'Each advance is one receipt AR/… into a bank or cash account of the branch: cash to a cash account, card, UPI, transfer and cheque to a bank account.' },
    { title: 'Job order', description: 'The order shows the job order of the karigar and its status; if Purchasing cannot create it the reason is shown and Retry job order asks again.' },
    { title: 'Stock reservation', description: 'Find the piece by its tag: category, karat and weights come from the piece, which is reserved at confirmation and released if the order is cancelled.' },
    { title: 'Design photos', description: 'Each item has its own photos and sketches, checked for viruses by the Document service. An item with photos cannot be removed.' },
  ],
  tasks: [
    { title: 'Book a custom order', steps: ['Click New order, choose the customer and the promised delivery date.', 'Add the items (category, karat, weights; making and wastage fill in).',
      'Choose Rate-Fixed or Unfixed, save the draft and upload design photos per item.', 'Click Confirm order (numbered SO/…).'] },
    { title: 'Book a repair', steps: ['Click New order and choose the order type Repair.', 'Describe the work, choose a service category and enter the charge and the customer\'s piece.',
      'Click Confirm order.'] },
    { title: 'Change the delivery date', steps: ['Open the order and click Change delivery date.', 'Enter the new date and notes and save (audited).'] },
    { title: 'Deliver', steps: ['When the piece is ready, open the order and click Mark ready.'] },
    { title: 'Take an advance', steps: ['At confirmation: enter the amount, mode and account under Advance at confirmation.', 'Later: open the order and click Receive advance.'] },
    { title: 'Reserve a piece in stock', steps: ['Click New order and choose the order type Stock reservation.', 'Scan or type the tag of each piece and click Find.', 'Click Confirm order: the pieces are reserved.'] },
    { title: 'Cancel an order', steps: ['Open the order and click Cancel order; enter the reason.', 'With an advance held, enter the refund (the rest is forfeited), its mode and the account it is paid from.',
      'Without an approval rule the cancellation is done at once; otherwise it waits for the approver.'] },
  ],
  workflows: [
    { title: 'Order', description: 'Draft → Confirmed (number SO/…, items frozen) → In production (job order open) → Ready → Partly invoiced → Invoiced. An open order not yet invoiced can be cancelled; with an advance it is Cancel pending until approved, and a rejection returns it to its previous status.' },
    { title: 'Invoice order', description: 'From an order in production, ready or partly invoiced, Invoice order opens a sale invoice for its customer: reserved pieces and repairs come from the order, made pieces are scanned and matched to the order lines; each line is invoiced once.' },
    { title: 'Cancellation accounting', description: 'The refund is paid from the chosen account and the forfeit is kept as income; one journal settles the AR advances of the order.' },
    { title: 'Gold rate', description: 'Rate-Fixed: the booking date must be today and the rate is locked at confirmation. Unfixed: the estimate uses today\'s rate; the delivery day\'s rate applies.' },
  ],
  insights: [{ title: 'Locked weight', description: 'The locked weight is the estimated net weight plus the tolerance; a heavier finished piece is charged at the rate of the delivery day for the excess.' }],
  tips: [
    'The walk-in customer cannot place orders: orders need a contactable customer.',
    'A karigar can be assigned to custom orders only; a completed job order is kept when its order is cancelled.',
    'Bank and cash accounts are set up in Accounts → Bank accounts.',
    'Board rates are entered on Inventory → Board rates; without a rate for the karat the order cannot be estimated.',
  ],
  related: [
    { path: '/inventory/board-rates', label: 'Board rates' },
    { path: '/masters/customers', label: 'Customers' },
    { path: '/purchasing/job-work', label: 'Job work' },
  ],
};

/** Help of Sales → Invoices (SalesInvoices.md §1 – §5, Phase 4 C9a). */
export const salesInvoicesHelp: ScreenHelp = {
  screen: 'Sales invoices',
  summary: 'Sells tagged pieces on a GST tax invoice at the day\'s board rate, takes the payment in one or more tenders, issues the stock and posts the revenue and the cost of sales.',
  purpose: [
    'An invoice sells pieces in stock at the counter of a branch: scan the tag of each piece and the price engine values it at the board rate of its karat.',
    'The value of a piece is metal value + value addition (wastage) + making − discount + stones + hallmarking; output GST is IGST for another state, CGST + SGST within the state.',
    'A draft holds its pieces for a short time so another counter cannot sell them; posting numbers the invoice (SI/…) and the pieces become Sold.',
    'Inventory issues the stock (SL/…) at the pieces\' cost and the Accounting Engine posts the revenue journal (with the payment) and the cost-of-sales journal.',
    'A discount or a rate change beyond the company\'s limits sends the invoice for approval; it is posted once approved.',
  ],
  permissions: [
    { title: 'View (sales.invoice.view)', description: 'Open the invoices of your branches.' },
    { title: 'Create (sales.invoice.create)', description: 'Create, change and cancel draft invoices.' },
    { title: 'Post (sales.invoice.post)', description: 'Post invoices and ask Inventory again when the stock issue was refused.' },
    { title: 'Change rate (sales.invoice.override-rate)', description: 'Enter a rate other than the board rate; beyond the tolerance % the invoice needs approval.' },
    { title: 'Discount (sales.invoice.discount)', description: 'Give a discount on the making charge; beyond the limit % the invoice needs approval.' },
    { title: 'Credit (sales.invoice.credit)', description: 'Leave part of the invoice on credit for a registered customer; it is due after the customer\'s credit days.' },
    { title: 'Print (sales.invoice.print)', description: 'Print the GST tax invoice of a posted invoice.' },
    { title: 'Export (sales.invoice.export)', description: 'Export the list as CSV or PDF (audited; mobile numbers masked).' },
    { title: 'Cost (inventory.cost.view)', description: 'See the cost of each sold piece on a posted invoice.' },
  ],
  features: [
    { title: 'Tag scan', description: 'Type or scan a tag; the piece must be of the branch, in stock and, when its category needs one, carry a HUID.' },
    { title: 'Live totals', description: 'Totals come from the server price engine as you type; the same pricing is used when the draft is saved and when it is posted.' },
    { title: 'Walk-in or registered customer', description: 'Walk-in sales are booked to the branch\'s walk-in customer with the buyer\'s name and an optional mobile number.' },
    { title: 'Split payment', description: 'Add tenders until they equal the invoice total: cash to a cash account, card, UPI, transfer and cheque to a bank account of the branch.' },
    { title: 'Stock and accounting', description: 'A posted invoice shows the stock document and the journal; if Inventory refuses the issue the reason is shown and Retry stock asks again.' },
    { title: 'Order invoices', description: 'An order\'s invoice uses the order\'s making and wastage; a rate-fixed order prices its locked weight at the locked rate and any excess at the board rate.' },
    { title: 'Advance adjustment', description: 'For a registered customer, the Advance adjustment tender uses an open advance receipt (AR/…) up to its open amount; the journal settles it against the invoice.' },
  ],
  tasks: [
    { title: 'Invoice an order', steps: ['Open the order and click Invoice order.', 'Scan the made pieces (reserved pieces and repairs are already on the invoice).',
      'Adjust the advance (Advance adjustment), pay the rest or leave it on credit.', 'Click Post invoice.'] },
    { title: 'Sell at the counter', steps: ['Click New sale invoice and enter the walk-in name (or choose a registered customer).', 'Scan the tag of each piece.',
      'Check the totals, enter the payment (Split payment for more than one mode).', 'Click Post invoice.'] },
    { title: 'Give a discount', steps: ['Enter the discount on the item (making charge only).', 'If the totals say the invoice needs approval, post it: it waits for the approver.'] },
    { title: 'Print the tax invoice', steps: ['Open the posted invoice and click Print tax invoice.'] },
    { title: 'Cancel a draft', steps: ['Open the draft and click Cancel draft; its pieces are released.'] },
  ],
  workflows: [
    { title: 'Invoice', description: 'Draft → Posted (number SI/…, frozen) or Draft → Pending approval → Posted. A rejection returns the invoice to Draft with the reason. Only drafts can be cancelled.' },
    { title: 'Stock and cost', description: 'Posting asks Inventory to issue the pieces (SL/…); Inventory posts the cost of sales against the inventory account of each category.' },
  ],
  insights: [{ title: 'Board rate', description: 'The rate is the board rate of the karat at the moment of posting; a draft saved earlier is priced again when it is posted.' }],
  tips: [
    'Board rates are entered on Inventory → Board rates; without a rate for the karat the piece cannot be priced.',
    'The walk-in customer of each branch is set up in Masters → Customers (code WALKIN…).',
    'Posted invoices cannot be changed or deleted.',
  ],
  related: [
    { path: '/sales/orders', label: 'Sales orders' },
    { path: '/inventory/board-rates', label: 'Board rates' },
    { path: '/masters/customers', label: 'Customers' },
  ],
};

/** Help of Sales → Receipts and refunds (SalesReturnsAndReceipts.md §2 – §4, Phase 4 C10a). */
export const salesReceiptsHelp: ScreenHelp = {
  screen: 'Receipts and refunds',
  summary: 'Records money received from registered customers against their open invoices (the rest stays on account as an advance) and refunds of open advances and credit notes.',
  purpose: [
    'A receipt takes money from a registered customer into a cash or bank account of the branch and settles the customer\'s open invoices you allocate it to.',
    'What is not allocated stays on account: the Accounting Engine keeps it as an advance of the customer that a later invoice can adjust or a refund can pay back.',
    'A refund pays money back against open advances (AR/…), on-account receipts or credit notes; the amounts refunded must equal the refund amount and a reason is required.',
    'Posting goes through the approval workflow: the document is numbered (CR/… or RF/…) and posted once approved; Sales never writes the ledger, the Accounting Engine posts the journal.',
    'The cash limit of the company applies to cash received from one customer in a day (invoices, advances and receipts together); the KYC rule applies to large advances and invoices.',
  ],
  permissions: [
    { title: 'View (sales.receipt.view)', description: 'Open the receipts and refunds of your branches and the customer\'s open items.' },
    { title: 'Create (sales.receipt.create)', description: 'Create, change and cancel draft receipts.' },
    { title: 'Post (sales.receipt.post)', description: 'Post receipts (through the approval workflow).' },
    { title: 'Discount (sales.receipt.discount)', description: 'Give a settlement discount on an invoice when receiving the money.' },
    { title: 'Refund (sales.receipt.refund)', description: 'Create, change, cancel and post refunds.' },
    { title: 'Print (sales.receipt.print)', description: 'Print the receipt or the refund voucher of a posted document.' },
    { title: 'Export (sales.receipt.export)', description: 'Export the receipt list as CSV or PDF (audited).' },
  ],
  features: [
    { title: 'Open invoices', description: 'Choosing the customer lists the open invoices of the branch from the accounts, oldest due first, with the days overdue.' },
    { title: 'Allocate all', description: 'Fills the grid oldest due first until the amount received is used up; without an amount every invoice is settled in full.' },
    { title: 'On account', description: 'The footer shows what is allocated, the discount and what stays on account.' },
    { title: 'Cheques', description: 'For the Cheque mode enter the cheque number (masked in lists and the audit) and its date.' },
    { title: 'Refunds', description: 'The Refunds tab lists the customer\'s open advances and credit notes; an advance of a sales order shows the order.' },
  ],
  tasks: [
    { title: 'Receive money', steps: ['Click New receipt and choose the customer.', 'Enter the amount, mode and account.', 'Allocate it to the invoices (or click Allocate all).', 'Click Post receipt.'] },
    { title: 'Refund an advance', steps: ['Open the Refunds tab and click New refund.', 'Choose the customer, enter the amount, mode, account and the reason.', 'Enter the amount refunded against each advance.', 'Click Post refund.'] },
    { title: 'Print', steps: ['Open the posted receipt or refund and click Print receipt / Print refund voucher.'] },
  ],
  workflows: [
    { title: 'Receipt and refund', description: 'Draft → Being posted (approval workflow) → Posted (numbered, frozen) or Rejected with the reason. Only drafts can be changed or cancelled.' },
    { title: 'Accounting', description: 'The Accounting Engine posts Dr bank / cash, Cr the customer (receipt) or Dr the customer, Cr bank / cash (refund) and settles the items exactly.' },
  ],
  insights: [{ title: 'Credit limit', description: 'Credit sales check the customer\'s exposure (balance + credit of invoices not yet posted in the accounts) against the credit limit: the company warns, blocks or asks for approval.' }],
  tips: [
    'Bank and cash accounts are set up per branch in Accounts → Bank and cash accounts.',
    'If the open items cannot be loaded, the accounts service is not answering; try again shortly.',
    'Posted receipts and refunds cannot be changed or deleted.',
  ],
  related: [
    { path: '/sales/invoices', label: 'Sales invoices' },
    { path: '/sales/orders', label: 'Sales orders' },
    { path: '/masters/customers', label: 'Customers' },
  ],
};

/** Help of Sales → Returns (SalesReturnsAndReceipts.md §5 – §6, Phase 4 C10b). */
export const salesReturnsHelp: ScreenHelp = {
  screen: 'Sales returns',
  summary: 'Takes pieces back against a posted invoice: a GST credit note at the invoice\'s own figures, refunded or kept as credit, and the pieces back in stock.',
  purpose: [
    'A return takes back one or more pieces of one posted invoice. The credit note uses the figures stored on the invoice: nothing is priced again.',
    'The tax of a partial return is the invoice\'s tax in proportion to the taxable value returned; the last return of an invoice takes what is left, so the returns never exceed the invoice.',
    'The credit note is settled by refunds (from a bank or cash account of the branch) and the rest kept as credit on a registered customer\'s account; a walk-in is refunded in full.',
    'If something is still owed on a credit invoice, the credit note settles it first: refunds are allowed only up to what the customer paid, and cash only up to the cash received on the invoice.',
    'Posting goes through the approval workflow: the credit note is numbered (CN/…) and posted once approved. Inventory takes the pieces back at their sale cost and the Accounting Engine reverses the revenue, the GST and the cost of goods sold.',
    'Returns are taken within the company\'s return window (setting sales.return.max-days; 0 = no window). The credit note is dated the day it is posted, and the window and the open period are checked again on that day: a draft saved inside the window cannot be posted once the window has closed.',
  ],
  permissions: [
    { title: 'View (sales.return.view)', description: 'Open the returns of your branches and the returnable lines of an invoice.' },
    { title: 'Create (sales.return.create)', description: 'Create, change and cancel draft returns.' },
    { title: 'Post (sales.return.post)', description: 'Post returns (through the approval workflow) and retry the stock return after a refusal.' },
    { title: 'Print (sales.return.print)', description: 'Print the GST credit note of a posted return.' },
    { title: 'Export (sales.return.export)', description: 'Export the return list as CSV or PDF (audited).' },
  ],
  features: [
    { title: 'Returnable lines', description: 'The invoice\'s lines with a tick each; a line held by another return shows which one, and service lines cannot be returned.' },
    { title: 'Figures from the server', description: 'Ticking lines shows the credit note figures and the refund limits as the server computes them.' },
    { title: 'Settled by', description: 'One or more refunds and the credit kept; they must add up to the credit note total.' },
    { title: 'Credit notes on invoices', description: 'A credit kept on account appears among the customer\'s advances on a new invoice (tender Advance adjustment) and can be refunded in Receipts and refunds.' },
    { title: 'Retry stock', description: 'If Inventory refused to take the pieces back, the reason is shown and Retry stock asks again once it is solved.' },
  ],
  tasks: [
    { title: 'Return pieces', steps: ['Open the posted invoice in Sales → Invoices and click Return… (or click New return here and choose the invoice).', 'Tick the pieces returned.', 'Check the figures, enter the refunds and the credit, and the reason.', 'Click Post return.'] },
    { title: 'Print the credit note', steps: ['Open the posted return and click Print credit note.'] },
  ],
  workflows: [
    { title: 'Return', description: 'Draft → Being posted (approval workflow) → Posted (numbered, frozen) or Rejected with the reason. Only drafts can be changed or cancelled; a cancelled or rejected return frees its lines.' },
    { title: 'Stock and accounting', description: 'Posting asks Inventory to take the pieces back (SRN/… document, cost of goods sold reversed) and the Accounting Engine to post the credit note journal.' },
  ],
  insights: [{ title: 'The invoice never changes', description: 'The invoice stays as posted and lists its returns; a returned piece can be sold again.' }],
  tips: [
    'If the figures changed because another return of the same invoice was posted or cancelled, open the draft and save it again.',
    'The walk-in mobile number is shown in full only on the return itself; lists and exports mask it.',
    'Posted returns cannot be changed or deleted.',
  ],
  related: [
    { path: '/sales/invoices', label: 'Sales invoices' },
    { path: '/sales/receipts', label: 'Receipts and refunds' },
  ],
};

export const salesOldGoldHelp: ScreenHelp = {
  screen: 'Old gold',
  summary: 'Buys old gold from customers at today\'s fine rate: paid out, or kept as metal credit for a new order or invoice; the old gold is received into stock as lots, and open balances can be returned.',
  purpose: [
    'An old-gold receipt records the old ornaments a customer sells or gives in exchange: one line per category and purity, with the gross and less weight, the tested purity and the melting deduction.',
    'Every figure comes from the server: the fine weight is the net weight at the tested purity, the deduction is taken off it, and the value is the credited fine weight at the fine rate of today\'s board rate.',
    'Pay out: the shop pays the customer now from a cash or bank account of the branch. Cash payouts are limited per customer and day (setting sales.old-gold.cash-payout-limit).',
    'Metal credit: the credited fine gold stays on the registered customer\'s metal balance, optionally for one of their Custom orders, and is used when the new ornaments are invoiced.',
    'Posting goes through the approval workflow and re-reads today\'s rate. The receipt is numbered (OG/…), Inventory receives the old gold into the chosen location (OGS/… document, one lot per line) and the Accounting Engine posts the purchase.',
    'A value at or above the KYC threshold (setting sales.kyc.threshold-amount) needs the customer\'s verified KYC when the receipt is posted.',
    'On a sales invoice the Old gold block applies a registered customer\'s balance as a tender: the fine weight covers the metal value of the items at today\'s rate; the difference to the value carried on the balance is the shop\'s gain or loss.',
    'Returns: a customer\'s open balance (or part of it) is given back in cash, by bank at today\'s fine rate, or in gold from open lots of the branch whose fine equals the weight returned. The return is numbered OGR/…; a gold return is given out of stock by Inventory (CMI/… document) at its stock cost.',
  ],
  permissions: [
    { title: 'View (sales.oldgold.view)', description: 'Open the old-gold receipts and the metal balances of your branches.' },
    { title: 'Create (sales.oldgold.create)', description: 'Create, change and cancel draft receipts, and retry the stock receipt after a refusal.' },
    { title: 'Post (sales.oldgold.post)', description: 'Post receipts (through the approval workflow).' },
    { title: 'Override (sales.oldgold.override)', description: 'Use a melting deduction below the company\'s default (setting sales.old-gold.deduction-percent).' },
    { title: 'Print (sales.oldgold.print)', description: 'Print the purchase voucher with the seller\'s declaration.' },
    { title: 'Export (sales.oldgold.export)', description: 'Export the receipts, the metal balances and the returns as CSV or PDF (audited).' },
    { title: 'Return (sales.oldgold.return)', description: 'Create, post and cancel balance returns, and retry the stock issue of a gold return. Cash returns count toward the cash payout limit.' },
  ],
  features: [
    { title: 'Figures from the server', description: 'The rate basis, each line\'s fine and credited weight and the value are shown as the server computes them.' },
    { title: 'Walk-in sellers', description: 'A walk-in is paid out only; metal credit needs a registered customer.' },
    { title: 'Metal balances', description: 'The fine gold held for each customer by branch, with the ledger of every credit and use.' },
    { title: 'Retry stock', description: 'If Inventory refused the receipt, the reason is shown and Retry stock asks again once it is solved; the accounting is posted after the stock is received.' },
    { title: 'Returns', description: 'The Returns tab lists the balances given back; the server shows the available fine (less returns waiting for approval), the fine rate and amount, or the lots\' fine, and with inventory.cost.view the carried value released and the gain or loss.' },
  ],
  tasks: [
    { title: 'Buy old gold', steps: ['Click New receipt.', 'Choose the seller, the location it is received into and Pay out or Metal credit.', 'Enter each line: category, gross and less weight, tested purity.', 'Check the figures and click Post receipt.'] },
    { title: 'Print the voucher', steps: ['Open the posted receipt and click Print voucher; have the seller sign it.'] },
    { title: 'Return a balance', steps: ['Open the Returns tab and click Return balance.', 'Choose the customer, the balance and the fine weight.', 'Choose Cash, Bank (mode, account, reference) or In gold (the lots and their weights).', 'Check the figures and click Post return; print the voucher for the customer to sign.'] },
  ],
  workflows: [
    { title: 'Receipt', description: 'Draft → Being posted (approval workflow) → Posted (numbered, frozen). A rejection returns the receipt to Draft with the reason; only drafts can be changed or cancelled.' },
    { title: 'Stock and accounting', description: 'Posting asks Inventory to receive the old gold (OGS/… lots at their value) and then the Accounting Engine to post the purchase against the payout account or the customer\'s metal payable.' },
  ],
  insights: [{ title: 'Rate changed', description: 'If today\'s rate changed since the draft was saved, posting stops: open the draft, check the new figures and post again.' }],
  tips: [
    'The walk-in mobile number is shown in full only on the receipt itself; lists, exports and the voucher mask it.',
    'Posted receipts cannot be changed or deleted.',
  ],
  related: [
    { path: '/sales/orders', label: 'Sales orders' },
    { path: '/sales/invoices', label: 'Sales invoices' },
  ],
};
