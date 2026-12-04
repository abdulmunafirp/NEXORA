import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Bank reconciliation (CashAndBank.md §1.3–§1.4). */
export const bankReconciliationHelp: ScreenHelp = {
  screen: 'Bank reconciliation',
  summary: 'Compare a bank statement with the books: tick the entries that appear on the statement until the difference is zero.',
  purpose: [
    'The books and the bank statement rarely agree on a given day: cheques issued may not be presented yet, deposits may not be credited yet.',
    'Reconciliation marks which book entries the bank has cleared. When book balance − uncleared entries = statement balance, the reconciliation completes.',
  ],
  permissions: [
    { title: 'Reconcile (accounts.bank.reconcile)', description: 'Open this screen, start, save, complete, cancel and re-open reconciliations.' },
    { title: 'Company-level access', description: 'A reconciliation sees the entries of every branch, so it needs access to the whole company; branch-limited users are refused.' },
  ],
  features: [
    { title: 'Book entries', description: 'The postings of the account up to the statement date that no earlier reconciliation cleared. Tick a row and set the date it cleared on the statement.' },
    { title: 'Live summary', description: 'Book balance, uncleared, adjusted balance, statement balance and the difference (red until 0).' },
    { title: 'Statement-only lines', description: 'Note bank charges or interest that are on the statement but not booked yet. They do not change the difference.' },
    { title: 'Re-open', description: 'The latest completed reconciliation can be set back to Draft with a reason to fix a wrong tick.' },
  ],
  tasks: [
    {
      title: 'Reconcile a statement',
      steps: [
        'Choose the bank account, click New reconciliation, enter the statement date and closing balance, Start.',
        'Tick each book entry that appears on the statement (adjust the cleared date if needed). Save as often as you like.',
        'When the difference is 0, click Complete.',
      ],
    },
    { title: 'Book a bank charge', steps: ['Note it as a statement-only line.', 'Record it with a payment voucher.', 'Tick it in the next reconciliation.'] },
  ],
  workflows: [
    { title: 'Monthly close', description: 'Post all receipts and payments → reconcile each bank account to the month-end statement → book charges found → close the period.' },
  ],
  insights: [
    { title: 'Cleared once', description: 'A book entry is cleared by exactly one reconciliation; completed reconciliations are read-only.' },
    { title: 'Books unchanged', description: 'Reconciliation never changes postings; it only records which entries the bank has cleared.' },
  ],
  tips: [
    'Each account has at most one draft; each new statement date must be after the last completed one.',
    'The Transactions tab of Bank and cash accounts shows the cleared date of each entry.',
  ],
  related: [
    { path: '/accounts/bank-accounts', label: 'Bank and cash accounts' },
    { path: '/accounts/vouchers', label: 'Vouchers' },
  ],
};
