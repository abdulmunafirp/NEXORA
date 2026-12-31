import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Vouchers (VoucherManagement.md §1.5). */
export const vouchersHelp: ScreenHelp = {
  screen: 'Vouchers',
  summary: 'Enter receipts, payments and transfers between bank and cash accounts; each voucher type has its own numbering.',
  purpose: [
    'A voucher records money coming in (receipt), going out (payment) or moving between two of the company’s own bank and cash accounts (contra).',
    'You enter only the other side of the entry – who paid or what was paid for. The bank or cash line is added automatically for the full amount, so a voucher always balances.',
    'Vouchers follow the same steps as journals: draft, submit, approval, post, and reverse to correct a posted voucher.',
  ],
  permissions: [
    { title: 'View (accounts.voucher.view)', description: 'Open the screen and the vouchers.' },
    { title: 'Create / edit (accounts.voucher.create, .edit)', description: 'Enter, copy and change draft vouchers.' },
    { title: 'Submit (accounts.voucher.submit)', description: 'Submit for approval and withdraw your own submission.' },
    { title: 'Post / reverse / cancel (accounts.voucher.post, .reverse, .cancel)', description: 'Post approved vouchers, reverse posted ones, cancel drafts and approved vouchers.' },
    { title: 'Export / print (accounts.voucher.export, .print)', description: 'Export a list or print a voucher as PDF.' },
  ],
  features: [
    { title: 'One tab per type', description: 'Receipts, Payments and Contra each list their own vouchers; the Journals tab shows the general journals.' },
    { title: 'Automatic bank / cash line', description: 'Receipt lines are credits and payment lines debits; the matching debit or credit to the chosen bank or cash account is added on save.' },
    { title: 'Customers and suppliers', description: 'Lines on receivable or payable accounts need the customer or supplier; a receipt from a customer settles the invoices chosen in the allocation panel (pre-filled oldest first when the company setting asks for it); the rest stays open as an advance.' },
    { title: 'Control account filled in', description: 'Choosing the customer on a receipt (or the supplier on a payment) fills its default receivable (payable) account and the party on the first empty line, or on a new line. Changing the party updates only that filled-in line; lines you entered or changed are never overwritten. Amounts are always entered by you, and you can split the amount over more lines. A warning appears when the party has no usable control account.' },
    { title: 'Only the party’s accounts', description: 'Once a customer or supplier is chosen, the Account list offers only that party’s own receivable / payable accounts (default first); income, expense and other accounts stay available for split lines.' },
    { title: 'Own numbering', description: 'Posting gives the next number of the type and year, e.g. RCV-FY2026-000001, PAY-…, CON-… (format in Settings: numbering.voucher.format).' },
    { title: 'Print', description: 'A PDF with the company header, lines, amount and who prepared, submitted and posted the voucher.' },
  ],
  tasks: [
    { title: 'Record a customer receipt', steps: ['Open Receipts and click New receipt.', 'Choose the date, the bank or cash account and (optionally) the customer.', 'The customer’s default receivable account is filled in on a line; enter the amount and the invoice number (add more lines to split it, or an income line).', 'Save, then Submit; after approval click Post.'] },
    { title: 'Pay an expense', steps: ['Open Payments → New payment.', 'Choose the bank or cash account and the payee.', 'Add debit lines for the expenses; Save and Submit.'] },
    { title: 'Move money between accounts', steps: ['Open Contra → New contra.', 'Choose From, To and the amount; Save and Submit.'] },
  ],
  workflows: [
    { title: 'Approval', description: 'Approval rules for receipt, payment and contra vouchers are set up in Approval rules; without a rule a voucher is approved automatically unless accounts.voucher.approval-required is on.' },
  ],
  insights: [
    { title: 'Bank book', description: 'Every posted voucher appears in the bank account’s transactions (Bank and cash accounts) and in the general ledger.' },
  ],
  tips: [
    'Bank and cash accounts themselves cannot be voucher lines – use a contra voucher to move money between them.',
    'Create the bank and cash accounts first; vouchers can only use active ones.',
    'A posted voucher is never edited – reverse it and enter a new one.',
  ],
  related: [
    { path: '/accounts/bank-accounts', label: 'Bank and cash accounts' },
    { path: '/masters/customers', label: 'Customers' },
    { path: '/masters/suppliers', label: 'Suppliers and karigars' },
    { path: '/accounts/approval-rules', label: 'Approval rules' },
    { path: '/accounts/journals', label: 'Journals' },
  ],
};
