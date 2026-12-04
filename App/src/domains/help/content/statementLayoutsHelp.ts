import type { ScreenHelp } from '../models/helpModels';

/** Help of Reports → Statement layouts (FinancialReports.md §1.1; C6 plan §2.3). */
export const statementLayoutsHelp: ScreenHelp = {
  screen: 'Statement layouts',
  summary: 'The lines of the balance sheet, profit and loss and cash flow, and which accounts each line takes.',
  purpose: [
    'Every statement is built from a layout: headings, account lines, totals and the check line.',
    'The company uses the standard layout of its accounting standard until it customises its own copy.',
  ],
  permissions: [
    { title: 'View (reports.layout.view)', description: 'See the layouts and their validation.' },
    { title: 'Configure (reports.layout.configure)', description: 'Customise, edit and reset layouts. Needs access to every branch of the company.' },
  ],
  features: [
    { title: 'Line kinds', description: 'Heading (caption only), Accounts (takes accounts by selector), Total and Check (formula of other lines), Current profit (balance sheet), Net profit and Cash movement (cash flow).' },
    { title: 'Selector', description: 'An Accounts line takes accounts by classification, cash-flow category, contra flag, account group (and the groups below) or single accounts, minus excluded accounts. Each account may land on one line only.' },
    { title: 'Formula', description: 'Totals and the check line add and subtract other lines: +CURRENT_ASSETS -CURRENT_LIABILITIES. Codes are suggested while typing; the formula is checked at once.' },
    { title: 'Validation', description: 'Errors (red) prevent saving; warnings (amber) list accounts that are on no line – they appear as Unclassified in the statements.' },
    { title: 'Standard and company layouts', description: 'Standard layouts are read-only. Customise copies the standard to the company; Reset to standard deletes the company copy.' },
  ],
  tasks: [
    { title: 'Place an unclassified account', steps: ['Open the tab of the statement and click Customise (once).', 'Click Edit and select the line that should take the account.', 'Add its classification, group or the account itself; Save.'] },
    { title: 'Add a subtotal', steps: ['Edit, select the line after which it belongs and click Add line.', 'Set the kind to Total, the label and the formula; Save.'] },
  ],
  workflows: [{ title: 'Change control', description: 'Every customise, edit and reset is recorded in the audit log. If someone else saved meanwhile, you are asked to reload.' }],
  insights: [{ title: 'Effect', description: 'Statements use the changed layout from the next Run; posted figures are never changed.' }],
  tips: ['Use Validate after chart of accounts changes to see new unclassified accounts.', 'Move, indent and outdent lines with the arrow buttons; the tree may be six levels deep.'],
  related: [{ path: '/reports/balance-sheet', label: 'Balance sheet' }, { path: '/reports/profit-and-loss', label: 'Profit and loss' }, { path: '/reports/cash-flow', label: 'Cash flow' }],
};
