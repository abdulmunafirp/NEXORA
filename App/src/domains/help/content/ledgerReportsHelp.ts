import type { ScreenHelp } from '../models/helpModels';
import { REPORT_EXPORT_TASK, REPORT_TIPS, REPORT_VIEWER_FEATURES } from './reportViewerHelp';

const LEDGER_PERMISSIONS = [
  { title: 'View (reports.ledger.view)', description: 'Open the General ledger and the Account ledger.' },
  { title: 'Export (reports.ledger.export)', description: 'Download the ledger lines as CSV.' },
  { title: 'Print (reports.ledger.print)', description: 'Download the ledger as PDF or print it.' },
];

const LEDGER_FEATURES = [
  { title: 'Periods or dates', description: 'A range of whole periods, or any two dates.' },
  { title: 'Running balance', description: 'Every line shows the account balance after it (Dr / Cr); opening and closing balances are listed per account.' },
  { title: 'Journal', description: 'Click a journal number to open the journal (Journals permission needed).' },
  { title: 'Large ranges', description: 'More lines than the on-screen limit are refused with a message; narrow the range or the accounts.' },
];

/** Help of Reports → General ledger (FinancialReports.md §1.6). */
export const reportGeneralLedgerHelp: ScreenHelp = {
  screen: 'General ledger',
  summary: 'Postings of every account, or of the chosen ones, with opening, running and closing balances.',
  purpose: ['Lists the posted lines of a range in ledger order.', 'It replaces the Accounting Engine general ledger; old links open this screen.'],
  permissions: LEDGER_PERMISSIONS,
  features: [{ title: 'Accounts', description: 'Leave empty for every account with postings or an opening balance, or pick accounts.' }, ...LEDGER_FEATURES, ...REPORT_VIEWER_FEATURES],
  tasks: [{ title: 'Review the postings of a month', steps: ['Choose the period.', 'Optionally pick accounts and branches.', 'Click Run and page through the lines.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Audit trail', description: 'Statement → Account ledger → journal: every figure can be traced to its posting.' }],
  insights: [{ title: 'Export', description: 'An export contains every line of the range (all pages), with an opening and a closing row per account.' }],
  tips: REPORT_TIPS,
  related: [{ path: '/reports/account-ledger', label: 'Account ledger' }, { path: '/reports/trial-balance', label: 'Trial balance' }, { path: '/accounts/journals', label: 'Journals' }],
};

/** Help of Reports → Account ledger (FinancialReports.md §1.6). */
export const accountLedgerHelp: ScreenHelp = {
  screen: 'Account ledger',
  summary: 'Postings of one account, optionally of one customer or supplier, with running balance.',
  purpose: ['Shows how the balance of one account came about; the statements and the trial balance open it when you click an account.'],
  permissions: LEDGER_PERMISSIONS,
  features: [{ title: 'Party', description: 'Search a customer or supplier to see only their lines on a control account.' }, ...LEDGER_FEATURES, ...REPORT_VIEWER_FEATURES],
  tasks: [{ title: 'Explain a balance', steps: ['Choose the account and the range (or click it in a statement).', 'Click Run.', 'Open journals from the lines as needed.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Drill-down', description: 'Back in the browser returns to the statement with its parameters.' }],
  insights: [{ title: 'Placeholders', description: 'An account not yet synchronised still shows its lines under a placeholder name.' }],
  tips: REPORT_TIPS,
  related: [{ path: '/reports/general-ledger', label: 'General ledger' }, { path: '/masters/customers', label: 'Customers' }, { path: '/masters/suppliers', label: 'Suppliers and karigars' }],
};
