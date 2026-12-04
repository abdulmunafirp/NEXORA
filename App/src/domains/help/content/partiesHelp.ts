import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Customers and suppliers (ReceivablesPayables.md §1.6). */
export const partiesHelp: ScreenHelp = {
  screen: 'Customers and suppliers',
  summary: 'Keep the company’s customers and suppliers, see what each one owes or is owed, and follow their ledger.',
  purpose: [
    'Every amount on a receivable or payable control account belongs to a customer or supplier. This screen holds those parties.',
    'When a journal or voucher with a customer or supplier line is posted, an open item is created: an invoice, a credit note or an advance. The open items show what is still unpaid.',
  ],
  permissions: [
    { title: 'View (accounts.party.view)', description: 'Open the list, the ledger and the open items.' },
    { title: 'Create / edit (accounts.party.create, .edit)', description: 'Add and change parties; editors may also see the full tax id.' },
    { title: 'Deactivate (accounts.party.deactivate)', description: 'Deactivate and reactivate parties.' },
    { title: 'Export (accounts.party.export)', description: 'Export the list (tax ids are always masked).' },
    { title: 'Allocate (accounts.allocation.manage)', description: 'Allocate open items against each other and reverse allocations; also settles invoices from receipt and payment vouchers.' },
  ],
  features: [
    { title: 'Customer, supplier or both', description: 'Customers need at least one receivable control account, suppliers at least one payable control account; a party that is both has both kinds.' },
    { title: 'Several control accounts', description: 'Click "Add receivable account" / "Add payable account" to give a party more accounts of a kind (up to 20). Mark one as Default: automatic postings use it and receipt / payment vouchers fill it in. Lines may use any of the party’s accounts.' },
    { title: 'Open balance', description: 'The sum of the open items: Dr = the party owes the company, Cr = the company owes the party or holds its advance.' },
    { title: 'Ledger', description: 'All posted lines of the party in a period, with opening balance, running balance and closing balance.' },
    { title: 'Open items', description: 'Invoices, credit notes, advances and opening items with due dates and the amount still open.' },
    { title: 'Allocate', description: 'Match an invoice with a receipt, advance or credit note of the same party and account. "Suggest oldest first" fills the oldest due items. The general ledger does not change.' },
    { title: 'Allocations', description: 'Every allocation with who made it and when; a wrong one can be reversed with a reason (both items get the amount back, the history stays).' },
    { title: 'Masked tax id', description: 'Tax ids are shown as ••••1234 in lists and exports; editors click "Show full tax id" to change it (recorded in the audit log).' },
  ],
  tasks: [
    { title: 'Add a customer', steps: ['Click New party, enter code and name, choose type Customer.', 'Choose the receivable control account (add more with "Add receivable account" and mark the default) and the credit days (they set the default due date of invoices).', 'Add the billing address and Save.'] },
    { title: 'See what a customer owes', steps: ['Open the customer; the Open items tab lists unpaid invoices oldest first.', 'The Ledger tab shows every posting with the running balance.'] },
    { title: 'Settle an invoice with an advance', steps: ['Open the customer → Open items, click Allocate on the advance.', 'Enter the amounts per invoice or click Suggest oldest first, then Allocate.'] },
  ],
  workflows: [
    { title: 'Invoice to receipt', description: 'Post an invoice journal (debit the receivable account with the customer and invoice number) → record the receipt as a voucher → settle the invoice in the allocation panel of the voucher, or allocate the advance later from Open items.' },
  ],
  insights: [
    { title: 'Sub-ledger check', description: 'The open items of all parties always add up to the control account balances; lines without a party (only allowed with the setting Warn) are reported separately.' },
  ],
  tips: [
    'Codes cannot change once a party is used on a journal.',
    'Deactivate parties you no longer use; their history stays complete.',
    'Setting accounts.control-account.manual-lines decides whether a receivable / payable line without a party is refused (Block, default) or allowed with a warning (Warn).',
  ],
  related: [
    { path: '/accounts/vouchers', label: 'Vouchers' },
    { path: '/accounts/journals', label: 'Journals' },
    { path: '/accounts/chart', label: 'Chart of accounts' },
  ],
};
