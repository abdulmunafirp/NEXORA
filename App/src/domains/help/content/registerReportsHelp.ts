import type { ScreenHelp } from '../models/helpModels';
import { REPORT_EXPORT_TASK, REPORT_VIEWER_FEATURES } from './reportViewerHelp';

const REGISTER_PERMISSIONS = [
  { title: 'View (reports.registers.view)', description: 'Open the Journal register, Voucher register and Transaction summary.' },
  { title: 'Export (reports.registers.export)', description: 'Download the registers as CSV.' },
  { title: 'Print (reports.registers.print)', description: 'Download the registers as PDF or print them.' },
];

const REGISTER_TIPS = [
  'The figures are in the company\'s base currency.',
  'Click a journal or voucher number to open it (Journals permission needed).',
  'More journals than the on-screen limit are refused with a message; narrow the dates or the filters.',
];

const RELATED = [{ path: '/reports/general-ledger', label: 'General ledger' }, { path: '/accounts/journals', label: 'Journals' }, { path: '/accounts/vouchers', label: 'Vouchers' }];

/** Help of Reports → Journal register (RegistersAndSubledgerReports.md §1.1). */
export const journalRegisterHelp: ScreenHelp = {
  screen: 'Journal register',
  summary: 'Every posted journal of a date range, in date and number order, with its status and totals.',
  purpose: ['Lists the journals posted in a range – general, receipt, payment, contra, opening, closing, automatic and reversal journals – so the books can be reviewed journal by journal.'],
  permissions: REGISTER_PERMISSIONS,
  features: [
    { title: 'Filters', description: 'Journal types, source modules, a number range and branches. A journal belongs to the branch of its header.' },
    { title: 'Status', description: 'Posted, or Reversed with the number and date of the reversing journal. A reversal shows the number of the journal it reverses.' },
    { title: 'Totals', description: 'The count and the debit and credit totals cover the whole filtered range, not only the page shown.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Review the journals of a month', steps: ['Choose the dates.', 'Optionally pick journal types or a number range.', 'Click Run and open journals from the list.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Audit trail', description: 'Journal register → journal → Account ledger of its accounts.' }],
  insights: [{ title: 'Reversals', description: 'A reversed journal and its reversal both stay in the register; together they net to zero.' }],
  tips: REGISTER_TIPS,
  related: RELATED,
};

/** Help of Reports → Voucher register (RegistersAndSubledgerReports.md §1.2). */
export const voucherRegisterHelp: ScreenHelp = {
  screen: 'Voucher register',
  summary: 'Receipt, payment and contra vouchers of a date range with bank or cash account, instrument, payee and party.',
  purpose: ['Shows the money in and out of the bank and cash accounts, voucher by voucher, with totals per account and type.'],
  permissions: REGISTER_PERMISSIONS,
  features: [
    { title: 'Filters', description: 'Voucher types, bank / cash accounts, mode (bank or cash), a customer or supplier and branches.' },
    { title: 'Totals', description: 'Per bank / cash account and voucher type, plus the total receipts and payments of the range.' },
    { title: 'Contra', description: 'A contra voucher names both accounts: the account money leaves and the counter account it goes to.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'List the cheques of a month', steps: ['Choose the dates and the bank account.', 'Click Run; the Instrument column shows cheque numbers and dates.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Bank reconciliation', description: 'Compare the register of a bank account with the bank statement before reconciling.' }],
  insights: [{ title: 'Accounts', description: 'Bank and cash accounts are named from the chart of accounts (code and name of their ledger account).' }],
  tips: REGISTER_TIPS,
  related: [...RELATED, { path: '/accounts/bank-reconciliation', label: 'Bank reconciliation' }],
};

/** Help of Reports → Transaction summary (RegistersAndSubledgerReports.md §1.5). */
export const transactionSummaryHelp: ScreenHelp = {
  screen: 'Transaction summary',
  summary: 'Debits, credits, net and line count of the posted lines of a range, grouped by one or two dimensions.',
  purpose: ['Summarises activity: which accounts moved, which journal types or source modules produced the postings, and how activity spreads over the periods.'],
  permissions: REGISTER_PERMISSIONS,
  features: [
    { title: 'Group by', description: 'Account, journal type, source module or period, optionally followed by a second dimension.' },
    { title: 'Accounts', description: 'Limit the summary to some accounts.' },
    { title: 'Drill-down', description: 'Grouped by account, an account opens its Account ledger for the same dates and branches.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'See postings by journal type', steps: ['Choose the dates.', 'Set Group by to Journal type.', 'Click Run.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Period activity', description: 'Group by period, then by account, to compare activity month by month.' }],
  insights: [{ title: 'Totals', description: 'Total debits equal total credits for any range without an account filter.' }],
  tips: REGISTER_TIPS,
  related: RELATED,
};
