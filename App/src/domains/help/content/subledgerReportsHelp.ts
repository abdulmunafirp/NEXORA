import type { HelpItem, ScreenHelp } from '../models/helpModels';
import { REPORT_EXPORT_TASK, REPORT_VIEWER_FEATURES } from './reportViewerHelp';

const permissions = (family: string, screens: string) => [
  { title: `View (reports.${family}.view)`, description: `Open the ${screens}.` },
  { title: `Export (reports.${family}.export)`, description: 'Download as CSV.' },
  { title: `Print (reports.${family}.print)`, description: 'Download as PDF or print.' },
];

const AGEING_FEATURES: readonly HelpItem[] = [
  { title: 'Ageing date', description: 'Items open on that date: posted by then, not reversed by then, minus the allocations made by then.' },
  { title: 'Basis', description: 'Due date (an item without due date uses its document date) or document date. Empty uses the company setting.' },
  { title: 'Buckets', description: 'Not due, then the day ranges of the company setting (by default 1–30, 31–60, 61–90, 91–120, over 120).' },
  { title: 'Unallocated', description: 'Advances, credit notes and overpayments are not aged; they are shown in their own column and reduce the balance.' },
  { title: 'Group by', description: 'Party (default), party category or branch. Show open items lists the items under each row.' },
  { title: 'Reconciliation', description: 'Per control account, the open items are compared with the ledger balance. A difference is shown in red and never adjusted. It is shown only without party or category filters.' },
  ...REPORT_VIEWER_FEATURES,
];

const STATEMENT_FEATURES: readonly HelpItem[] = [
  { title: 'Statement', description: 'Opening balance, the transactions of the range with running balance and the closing balance.' },
  { title: 'Allocations', description: 'Payments and credit notes matched with invoices in the range; reversed allocations are marked.' },
  { title: 'Open items', description: 'Items still open at the end date with their age and bucket. Their total equals the closing balance; a difference is shown in red.' },
  { title: 'Both parties', description: 'A party that is customer and supplier has a statement on each ledger; a link opens the other one.' },
  ...REPORT_VIEWER_FEATURES,
];

const TIPS = ['Amounts in parentheses are negative.', 'Click a party in the ageing to open its statement up to the ageing date.', 'The PDF of a statement can be sent to the party.'];

const ageing = (side: 'Receivable' | 'Payable', family: string, party: string, control: string): ScreenHelp => ({
  screen: `${side} ageing`,
  summary: `Open ${party} items at a date in ageing buckets, reconciled with the ${control} control accounts.`,
  purpose: [`Shows how much ${party}s ${side === 'Receivable' ? 'owe' : 'are owed'} and for how long, as of any date.`],
  permissions: permissions(family, `${side.toLowerCase()} ageing and the ${party} statement`),
  features: AGEING_FEATURES,
  tasks: [{ title: 'Ageing at month end', steps: ['Set the ageing date to the last day of the month.', 'Click Run and check the reconciliation.', 'Click a party to see its statement.'] }, REPORT_EXPORT_TASK],
  workflows: [{ title: 'Follow-up', description: `Ageing → ${party} statement → send the statement.` }],
  insights: [{ title: 'Past dates', description: 'An ageing at a past date uses the allocations made by then, so it matches what the books showed on that day.' }],
  tips: TIPS,
  related: [{ path: side === 'Receivable' ? '/reports/customer-statement' : '/reports/supplier-statement', label: `${party.charAt(0).toUpperCase()}${party.slice(1)} statement` }, { path: side === 'Receivable' ? '/masters/customers' : '/masters/suppliers', label: side === 'Receivable' ? 'Customers' : 'Suppliers and karigars' }],
});

const statement = (party: 'Customer' | 'Supplier', family: string, ledger: string): ScreenHelp => ({
  screen: `${party} statement`,
  summary: `A ${party.toLowerCase()}'s opening balance, transactions, allocations, closing balance and open items on the ${ledger} ledger.`,
  purpose: [`The statement to send to a ${party.toLowerCase()} or to agree their balance.`, party === 'Supplier' ? 'Balances are credit-positive (what the company owes).' : 'Balances are debit-positive (what the customer owes).'],
  permissions: permissions(family, `${ledger} ageing and the ${party.toLowerCase()} statement`),
  features: STATEMENT_FEATURES,
  tasks: [{ title: `Print a ${party.toLowerCase()} statement`, steps: [`Search the ${party.toLowerCase()} and choose the dates.`, 'Click Run.', 'Click Export and choose PDF or Print.'] }],
  workflows: [{ title: 'Balance confirmation', description: 'Send the PDF; the open items list what is still unpaid.' }],
  insights: [{ title: 'Default range', description: 'The statement opens for the financial year up to today.' }],
  tips: TIPS,
  related: [{ path: party === 'Customer' ? '/reports/receivable-ageing' : '/reports/payable-ageing', label: `${ledger.charAt(0).toUpperCase()}${ledger.slice(1)} ageing` }, { path: party === 'Customer' ? '/masters/customers' : '/masters/suppliers', label: party === 'Customer' ? 'Customers' : 'Suppliers and karigars' }],
});

/** Help of Reports → Receivable / Payable ageing and Customer / Supplier statement (RegistersAndSubledgerReports.md §1.3, §1.4). */
export const receivableAgeingHelp = ageing('Receivable', 'receivables', 'customer', 'receivable');
export const payableAgeingHelp = ageing('Payable', 'payables', 'supplier', 'payable');
export const customerStatementHelp = statement('Customer', 'receivables', 'receivable');
export const supplierStatementHelp = statement('Supplier', 'payables', 'payable');
