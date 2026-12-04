import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Opening balances (OpeningBalances.md §1.4). */
export const openingBalancesHelp: ScreenHelp = {
  screen: 'Opening balances',
  summary: 'Enter the balances the company starts with: one opening journal dated on the first day of the first financial year.',
  purpose: [
    'When the company moves to NEXORA, the balances of the old books are entered once as the opening journal.',
    'Customer and supplier balances are entered per open invoice or advance, so they appear as open items with due dates.',
  ],
  permissions: [
    { title: 'View (accounts.opening.view)', description: 'Open this screen.' },
    { title: 'Edit (accounts.opening.edit)', description: 'Enter and change the draft.' },
    { title: 'Finalise (accounts.opening.finalise)', description: 'Add the difference line and submit for approval.' },
    { title: 'Post / reverse (accounts.journal.post, .reverse)', description: 'Post the approved journal, or reverse a posted one to start again.' },
  ],
  features: [
    { title: 'Balance-sheet accounts only', description: 'Assets, liabilities and equity. Income and expense accounts start at zero in the first year.' },
    { title: 'Difference account', description: 'If the lines do not balance, finalising posts the difference to the account flagged as Opening balance difference in the Chart of accounts. It stays highlighted in the trial balance until it is cleared.' },
    { title: 'Approval and number', description: 'The journal goes through approval like any journal (type Opening) and gets an OB number when posted.' },
  ],
  tasks: [
    {
      title: 'Enter opening balances',
      steps: [
        'Flag an Equity account as Opening balance difference in the Chart of accounts (once).',
        'Add a line per account balance; for receivables and payables one line per open invoice with the customer or supplier and the invoice number.',
        'Save draft as often as needed, then click Finalise and submit. After approval, Post.',
      ],
    },
    { title: 'Clear the difference', steps: ['Find the missing balances.', 'Post ordinary journals from the difference account to the right accounts until its balance is zero.'] },
  ],
  workflows: [
    { title: 'Cut-over', description: 'Create the first financial year → flag the difference account → enter and post the opening balances → start daily work.' },
  ],
  insights: [
    { title: 'One opening journal', description: 'A company has one opening journal. To correct a posted one, reverse it and enter a new one, or post correcting journals in the first year.' },
  ],
  tips: [
    'The date is fixed by the system to the first day of the earliest financial year; that period must be open.',
    'Bank and cash balances are entered on their ledger accounts.',
  ],
  related: [
    { path: '/accounts/chart', label: 'Chart of accounts' },
    { path: '/accounts/periods', label: 'Years and periods' },
    { path: '/reports/trial-balance', label: 'Trial balance' },
  ],
};
