import type { ScreenHelp } from '../models/helpModels';

const view = { title: 'View (inventory.stock.view)', description: 'Open the stock screens and documents of your branches.' };
const exportList = { title: 'Export (inventory.stock.export)', description: 'Export the lists as CSV or PDF (audited).' };
const cost = { title: 'Cost (inventory.cost.view)', description: 'See cost and values. Without it the cost columns and values are hidden.' };
const stockLink = { path: '/inventory/stock', label: 'Stock' };
const approvalRules = { path: '/accounts/approval-rules', label: 'Approval rules' };
const postingExceptions = { path: '/accounts/posting-exceptions', label: 'Posting exceptions' };
const previewTip = 'Weights, fine weights and values shown before posting come from the server preview: press Preview after changing lines.';
const numberTip = 'A document gets its number (for example SR/26-27/0001) only when it is posted; until then it has a draft reference.';

/** Help of Inventory → Stock (StockManagement.md §1.2–§1.4). */
export const stockHelp: ScreenHelp = {
  screen: 'Stock',
  summary: 'Every tagged piece and lot of your branches, with weights from the stock ledger.',
  purpose: [
    'Tagged pieces are single items with their own tag number, weights and cost. Lots hold untagged jewellery or metal by weight.',
    'Every change of stock is a movement in the stock ledger; the summary per location, category and karat always equals the ledger.',
  ],
  permissions: [view, exportList, cost, { title: 'Print labels (inventory.tag.print)', description: 'Print tag labels with the Code 128 barcode.' }],
  features: [
    { title: 'Pieces', description: 'Search by tag no. or description, filter by status; click a piece to see its facts, HUID and movement history.' },
    { title: 'Lots', description: 'Untagged jewellery lots (own cost) and metal lots (company average cost) with their open weight.' },
    { title: 'Summary', description: 'Pieces and weights per location, category and karat, and the metal pools (average cost per fine gram).' },
    { title: 'Tag input', description: 'Scan or type a tag number to open the piece directly.' },
  ],
  tasks: [
    { title: 'Print tag labels', steps: ['Open the Pieces tab.', 'Tick the pieces.', 'Click Print labels; a PDF with three labels per row opens.'] },
    { title: 'Record a HUID', steps: ['Open the piece.', 'Enter the six-character HUID and save. A melted or sold piece cannot be changed.'] },
  ],
  workflows: [{ title: 'Stock life', description: 'Opening stock or purchase → tagging → transfers → sale, adjustment or melting.' }],
  insights: [{ title: 'Stock value', description: 'With the cost permission the summary shows the value per location and the metal pools.' }],
  tips: ['Use the branch filter to look at one branch; you only see the branches you work in.'],
  related: [{ path: '/inventory/receipts', label: 'Opening stock' }, { path: '/inventory/transfers', label: 'Transfers' }, { path: '/inventory/counts', label: 'Stock counts' }],
};

/** Help of Inventory → Opening stock (StockManagement.md §1.5). */
export const receiptsHelp: ScreenHelp = {
  screen: 'Opening stock',
  summary: 'Records the stock on hand when the company starts using NEXORA.',
  purpose: [
    'Each line is a new tagged piece or a new lot with its weights and cost.',
    'The value is already in the opening balances of the accounts, so posting a receipt creates no journal.',
  ],
  permissions: [view, exportList, cost, { title: 'Create and post (inventory.receipt.create)', description: 'Create, change, cancel and post receipts.' }],
  features: [
    { title: 'Lines', description: 'Piece or lot, category, design, purity, gross and stone weight, HUID and costs.' },
    { title: 'Preview', description: 'Shows the net and fine weight and value of every line before posting.' },
  ],
  tasks: [{ title: 'Enter opening stock', steps: ['Click New receipt and choose the branch and date.', 'Add the lines.', 'Click Preview and check the weights.', 'Save the draft and click Post.'] }],
  workflows: [{ title: 'Receipt', description: 'Draft → Post (number, pieces and lots created, metal pool updated).' }],
  insights: [{ title: 'Value received', description: 'The posted receipt shows its total value (cost permission).' }],
  tips: [numberTip, previewTip, 'The date must fall in a financial year set up in Financial periods.'],
  related: [stockLink, { path: '/accounts/opening-balances', label: 'Opening balances' }, { path: '/accounts/periods', label: 'Financial periods' }],
};

/** Help of Inventory → Tagging (StockManagement.md §1.6). */
export const taggingsHelp: ScreenHelp = {
  screen: 'Tagging',
  summary: 'Turns weight of an untagged jewellery lot into tagged pieces.',
  purpose: ['Each piece takes its share of the lot cost by fine weight; the lot weight goes down by the weight tagged.'],
  permissions: [view, exportList, cost, { title: 'Create and post (inventory.tag.create)', description: 'Create, change, cancel and post taggings.' }],
  features: [
    { title: 'Source lot', description: 'Choose the untagged lot; each line is one new piece with its weights.' },
    { title: 'Tag numbers', description: 'Generated from the tag number format when the tagging is posted.' },
  ],
  tasks: [{ title: 'Tag pieces', steps: ['Click New tagging.', 'Choose the lot and add one line per piece.', 'Click Preview, then save and Post.', 'Print the labels from Stock.'] }],
  workflows: [{ title: 'Tagging', description: 'Draft → Post (pieces created, lot reduced).' }],
  insights: [{ title: 'Cost per piece', description: 'The preview shows each piece’s share of the lot cost (cost permission).' }],
  tips: [previewTip, 'The weight tagged cannot exceed the open weight of the lot.'],
  related: [stockLink],
};

/** Help of Inventory → Transfers (StockManagement.md §1.8). */
export const transfersHelp: ScreenHelp = {
  screen: 'Transfers',
  summary: 'Moves pieces and lot weight to another location or branch.',
  purpose: [
    'A move within the branch posts at once. A transfer to another branch is dispatched (in transit) and received by a user of that branch.',
    'Stock stays in the same company at the same cost, so no journal is posted.',
  ],
  permissions: [view, exportList, { title: 'Create and dispatch (inventory.transfer.create)', description: 'Create, change, cancel and dispatch transfers.' }, { title: 'Receive (inventory.transfer.receive)', description: 'Receive transfers dispatched to your branch.' }],
  features: [
    { title: 'Incoming only', description: 'Shows the transfers dispatched to your branches and waiting to be received.' },
    { title: 'Receive', description: 'Puts the stock at the target location; received transfers are final.' },
  ],
  tasks: [
    { title: 'Send stock to another branch', steps: ['Click New transfer and choose the target location.', 'Add the pieces and lot weights.', 'Save and click Dispatch.'] },
    { title: 'Receive a transfer', steps: ['Switch on Incoming only.', 'Open the transfer and click Receive.'] },
  ],
  workflows: [{ title: 'Transfer', description: 'Draft → Dispatch → (in transit) → Receive.' }],
  insights: [{ title: 'In transit', description: 'Pieces dispatched and not yet received show the status In transit.' }],
  tips: ['A wrong transfer is corrected by sending the stock back with a new transfer.'],
  related: [stockLink],
};

/** Help of Inventory → Adjustments (StockManagement.md §1.9). */
export const adjustmentsHelp: ScreenHelp = {
  screen: 'Adjustments',
  summary: 'Write-offs and found stock, approved and then posted to the accounts.',
  purpose: [
    'Out lines write pieces off or take weight out of a lot; in lines add found pieces or weight.',
    'Submitting sends the adjustment for approval under the Approval rules (type Stock adjustment). Without a matching rule it is approved at once.',
  ],
  permissions: [view, exportList, cost,
    { title: 'Create (inventory.adjustment.create)', description: 'Create, change and cancel drafts.' },
    { title: 'Submit (inventory.adjustment.post)', description: 'Submit adjustments for approval.' }],
  features: [
    { title: 'Reason', description: 'Required, 10–300 characters.' },
    { title: 'Accounts', description: 'After posting, the accounting status and the journal number; a failure is listed in Posting exceptions.' },
  ],
  tasks: [{ title: 'Write off a piece', steps: ['Click New adjustment, enter the reason.', 'Add the piece as an out line.', 'Preview, save and Submit.'] }],
  workflows: [{ title: 'Adjustment', description: 'Draft → Submitted (approval) → Posted (journal) or Rejected.' }],
  insights: [{ title: 'Value', description: 'The submitted value decides which approval rule applies.' }],
  tips: [previewTip, 'If a line no longer holds at approval time (piece sold, location closed), the adjustment is rejected as a whole.'],
  related: [stockLink, approvalRules, postingExceptions],
};

/** Help of Inventory → Melting (StockManagement.md §1.10). */
export const meltingHelp: ScreenHelp = {
  screen: 'Melting',
  summary: 'Melts pieces and lot weight into a new metal lot at the measured purity.',
  purpose: ['The loss of fine weight is valued at the input cost and posted to the accounts after approval.'],
  permissions: [view, exportList, cost,
    { title: 'Create (inventory.melt.create)', description: 'Create, change and cancel drafts.' },
    { title: 'Submit (inventory.melt.post)', description: 'Submit melts for approval.' }],
  features: [
    { title: 'Inputs', description: 'Pieces and lot weights of one metal.' },
    { title: 'Output', description: 'Metal category, purity, measured purity %, gross weight and location.' },
    { title: 'Loss', description: 'The preview shows input and output fine weight, the loss and its value.' },
  ],
  tasks: [{ title: 'Melt old stock', steps: ['Click New melt and enter the reason.', 'Add the inputs and the output.', 'Preview the loss, save and Submit.'] }],
  workflows: [{ title: 'Melt', description: 'Draft → Submitted (approval) → Posted (new lot, journal of the loss) or Rejected.' }],
  insights: [{ title: 'Metal loss', description: 'Loss value = input value × loss fine ÷ input fine.' }],
  tips: [previewTip, 'The output fine weight may exceed the input only within the assay tolerance setting.'],
  related: [stockLink, approvalRules, postingExceptions],
};

/** Help of Inventory → Stock counts (StockManagement.md §1.11). */
export const countsHelp: ScreenHelp = {
  screen: 'Stock counts',
  summary: 'Counts one location by scanning its pieces and weighing its lots.',
  purpose: ['Closing compares the count with the stock at that moment and drafts an adjustment for the differences.'],
  permissions: [view, exportList, { title: 'Manage (inventory.count.manage)', description: 'Open, scan, close and cancel counts.' }],
  features: [
    { title: 'Scan', description: 'Each tag is answered Found, Misplaced (it belongs to another location) or Unknown. Scanning twice changes nothing.' },
    { title: 'Lots', description: 'Record the weighed gross weight of each lot.' },
    { title: 'Close', description: 'Lists missing and misplaced pieces and creates the draft adjustment.' },
  ],
  tasks: [{ title: 'Count a showroom', steps: ['Click New count and choose the location.', 'Scan every piece and weigh the lots.', 'Click Close count.', 'Review the draft adjustment in Adjustments.'] }],
  workflows: [{ title: 'Count', description: 'Open → scans → Close → draft adjustment (approval) → posted.' }],
  insights: [{ title: 'Variances', description: 'Missing pieces, misplaced pieces and lot weight differences.' }],
  tips: ['Only one count can be open per location. Misplaced pieces are moved with a transfer, not adjusted.'],
  related: [stockLink, { path: '/inventory/adjustments', label: 'Adjustments' }],
};
