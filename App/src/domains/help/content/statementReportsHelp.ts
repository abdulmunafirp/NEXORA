import type { ScreenHelp } from '../models/helpModels';
import { REPORT_EXPORT_TASK, REPORT_TIPS, REPORT_VIEWER_FEATURES } from './reportViewerHelp';

const STATEMENT_PERMISSIONS = [
  { title: 'View (reports.statements.view)', description: 'Open the Trial balance, Profit and loss, Balance sheet and Cash flow.' },
  { title: 'Export (reports.statements.export)', description: 'Download the statements as CSV.' },
  { title: 'Print (reports.statements.print)', description: 'Download the statements as PDF or print them.' },
];

const RELATED = [
  { path: '/reports/account-ledger', label: 'Account ledger' },
  { path: '/reports/layouts', label: 'Statement layouts' },
  { path: '/reports/projections', label: 'Reporting data status' },
];

/** Help of Reports → Trial balance (FinancialReports.md §1.3). */
export const reportTrialBalanceHelp: ScreenHelp = {
  screen: 'Trial balance',
  summary: 'Debit and credit balances of every account as of a date or for a range of whole periods.',
  purpose: ['The trial balance proves that total debits equal total credits and is the starting point of every statement.', 'It replaces the Accounting Engine trial balance; old links open this screen.'],
  permissions: STATEMENT_PERMISSIONS,
  features: [
    { title: 'As of or periods', description: 'As of a date shows closing balances; a range of periods adds the opening balance and the movement of the range.' },
    { title: 'Level', description: 'Accounts, or account groups up to a chosen depth.' },
    { title: 'Per branch', description: 'Adds the closing balance of each branch as extra columns.' },
    { title: 'Balanced flag', description: 'Green when total debits equal total credits; red otherwise.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Check the books at month end', steps: ['Choose Periods and the month.', 'Click Run and check the Balanced banner.', 'Click an account to see its postings.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Month-end review', description: 'Trial balance → Profit and loss and Balance sheet → drill into unusual balances in the Account ledger.' }],
  insights: [{ title: 'Opening difference', description: 'The opening balance difference account is highlighted while it has a balance – the opening balances are not complete yet.' }],
  tips: REPORT_TIPS,
  related: RELATED,
};

/** Help of Reports → Profit and loss (FinancialReports.md §1.5). */
export const profitAndLossHelp: ScreenHelp = {
  screen: 'Profit and loss',
  summary: 'Income and expenses over whole periods, arranged by the company\'s statement layout.',
  purpose: ['Shows the result of a range of periods line by line, as the statement layout defines.'],
  permissions: STATEMENT_PERMISSIONS,
  features: [
    { title: 'Detail', description: 'Lines only, or lines with the accounts under each line (expand a line to see them).' },
    { title: 'Per branch', description: 'One amount column per branch (not together with a comparative).' },
    { title: 'Comparative', description: 'Previous period or previous year with the variance and the variance in %. When there is nothing to compare, a note explains why.' },
    { title: 'Unclassified', description: 'Accounts the layout does not place on any line are listed and shown on the Unclassified line until the layout is completed.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Compare with last year', steps: ['Choose the periods.', 'Set Comparative to Previous year.', 'Click Run; read the Variance columns.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Layouts', description: 'The lines come from the company layout or the standard one (Statement layouts).' }],
  insights: [{ title: 'Net profit', description: 'Shown above the table and on its own line; the same figure flows into the Balance sheet as current profit.' }],
  tips: REPORT_TIPS,
  related: RELATED,
};

/** Help of Reports → Balance sheet (FinancialReports.md §1.4). */
export const balanceSheetHelp: ScreenHelp = {
  screen: 'Balance sheet',
  summary: 'Assets, liabilities and equity as of a date; the check line is never adjusted.',
  purpose: ['Shows the financial position on a date, arranged by the company\'s statement layout.'],
  permissions: STATEMENT_PERMISSIONS,
  features: [
    { title: 'Check banner', description: 'Green "Balanced" when assets equal liabilities and equity; red with the difference otherwise. The difference is never hidden or plugged.' },
    { title: 'Current profit', description: 'The profit of the year not yet closed into retained earnings, marked "not yet closed".' },
    { title: 'Comparative', description: 'The end of the previous period or of the previous year, with variances.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Investigate a difference', steps: ['Look at the Unclassified notice – unplaced accounts are the usual cause.', 'Open Statement layouts and place the accounts on a line.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Year end', description: 'After the year is closed, current profit becomes part of retained earnings.' }],
  insights: [{ title: 'Branch filter', description: 'A branch-filtered balance sheet may not balance when inter-branch postings are involved.' }],
  tips: REPORT_TIPS,
  related: RELATED,
};

/** Help of Reports → Cash flow (FinancialReports.md §1.5a). */
export const cashFlowHelp: ScreenHelp = {
  screen: 'Cash flow',
  summary: 'Cash flow by the indirect method over whole periods; the check line is never adjusted.',
  purpose: ['Explains the change in cash and bank balances: net profit, non-cash items and the movement of working capital, investing and financing accounts.'],
  permissions: STATEMENT_PERMISSIONS,
  features: [
    { title: 'Cash block', description: 'Opening cash + cash movement = closing cash, with a tick when it reconciles.' },
    { title: 'Check banner', description: 'Shows whether the statement explains the whole cash movement.' },
    { title: 'Not in cash flow', description: 'Accounts of the cash-flow category None that moved; a cash effect of theirs shows as a check difference.' },
    ...REPORT_VIEWER_FEATURES,
  ],
  tasks: [{ title: 'Find a check difference', steps: ['Look at Not in cash flow and the Unclassified list.', 'Give those accounts a cash-flow category or place them in the layout.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Categories', description: 'Each balance-sheet account has a cash-flow category (Cash, Operating, Investing, Financing or None) in the chart of accounts.' }],
  insights: [{ title: 'Opening entries', description: 'Opening balance entries inside the range count as opening cash, not as movement.' }],
  tips: REPORT_TIPS,
  related: RELATED,
};
