import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Bank and cash accounts (CashAndBank.md §1.4). */
export const bankAccountsHelp: ScreenHelp = {
  screen: 'Bank and cash accounts',
  summary: 'Describe where the company holds money; vouchers receive into and pay from these accounts.',
  purpose: [
    'Each bank or cash account is linked to one bank or cash control account of the chart. Vouchers choose the bank account; the general ledger uses its ledger account.',
    'The bank details (bank, branch, account number, IFSC / SWIFT) are printed on vouchers.',
  ],
  permissions: [
    { title: 'View (accounts.bank.view)', description: 'Open the list, the book balances and the transactions.' },
    { title: 'Configure (accounts.bank.configure)', description: 'Create, edit, deactivate accounts and see full account numbers.' },
  ],
  features: [
    { title: 'Book balance', description: 'The balance of the ledger account from all posted entries.' },
    { title: 'Transactions', description: 'Every posting of the account in a period with the running balance.' },
    { title: 'Masked account number', description: 'Shown as ••••1234; configurers click "Show full number" to edit it (recorded in the audit log).' },
  ],
  tasks: [
    { title: 'Add a bank account', steps: ['Make sure the chart has a ledger account with control kind Bank.', 'Click New account, choose Bank and that ledger account, enter name and bank details, Save.'] },
    { title: 'Add petty cash', steps: ['Choose kind Cash and a ledger account with control kind Cash, enter a name, Save.'] },
  ],
  workflows: [
    { title: 'Daily cash and bank', description: 'Create the accounts here → record receipts, payments and transfers in Vouchers → check the transactions and book balance here.' },
  ],
  insights: [
    { title: 'One account per ledger account', description: 'Each bank or cash ledger account has at most one bank account; the ledger account cannot change once vouchers use it.' },
  ],
  tips: [
    'Deactivated accounts can no longer be chosen on vouchers; their history stays.',
    'Reconcile an account with its bank statement in Bank reconciliation; cleared entries show their cleared date on the Transactions tab.',
  ],
  related: [
    { path: '/accounts/vouchers', label: 'Vouchers' },
    { path: '/accounts/bank-reconciliation', label: 'Bank reconciliation' },
    { path: '/accounts/chart', label: 'Chart of accounts' },
    { path: '/reports/general-ledger', label: 'General ledger' },
  ],
};
