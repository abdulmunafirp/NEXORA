import type { ScreenHelp } from '../models/helpModels';

/** Help of Reports → Operational reconciliation (OperationalAccountingEvents.md §3–§4). */
export const operationalReconciliationHelp: ScreenHelp = {
  screen: 'Operational reconciliation',
  summary: 'Checks that every sale, purchase and stock movement reached the accounts, and that stock, karigar metal and open items agree with the general ledger.',
  purpose: [
    'Sales, Purchasing and Inventory send an accounting event for every document that needs accounting; the Accounting Engine posts the journal from it.',
    'This screen compares the documents and their events with the journals, the stock value with the stock accounts, the metal owed to karigars with the metal payable account, and the open items with the control accounts.',
  ],
  permissions: [
    { title: 'View (reports.reconciliation.view)', description: 'See the result per check, the runs and their differences. Needs access to every branch of the company.' },
    { title: 'Run (reports.reconciliation.run)', description: 'Start a run now with a document-date window. Needs access to every branch of the company; the run is audited.' },
  ],
  features: [
    { title: 'Documents ↔ journals (D)', description: 'Every document dated in the window: a document without an accounting event, an event the Engine has not processed, an answer that did not come back, a different journal or outcome, a journal for a document the module does not know, or two journals for one document.' },
    { title: 'Stock ↔ GL (S)', description: 'Inventory\'s total stock value (pieces at cost, lots at their open cost or metal pool value, every location) against the balance of the stock accounts (including the accounts mapped to old gold received into stock and old gold given back from stock). Splits per account and per location type are shown as information.' },
    { title: 'Karigar metal payable ↔ GL (M)', description: 'The value of metal owed to karigars in Purchasing against the balance of the metal payable account.' },
    { title: 'Customer old-gold payable ↔ GL (C)', description: 'The carried value of the customers\' open old-gold metal balances in Sales against the balance of the account mapped to the old-gold payable (the account of any old-gold payable rule, active or not; none: GL counts as zero). When every old-gold mapping (payable, receipt into stock, gold return out of stock) has an active rule the values are compared. When a mapping is missing: if the company has never posted old gold (no receipt – also paid immediately in cash or bank –, balance return or invoice credit, cancelled or reversed ones included) and the payable account has no balance, the check is "Not applicable" (neutral: neither a difference nor Matched; "Old gold is not used by this company", or "Old-gold set-up is incomplete; not used yet" naming the missing mappings when some are mapped); otherwise it shows an "Old-gold mapping missing" difference naming them. A payable account that no old-gold rule has ever targeted is not seen by this check.' },
    { title: 'Open items ↔ control accounts (O)', description: 'For every account with party lines, the party lines against the open items, and lines without a party.' },
    { title: 'Stock legs (K)', description: 'Posted documents whose stock answer from Inventory failed or is still pending after the waiting time.' },
    { title: 'Job-work accrual (J)', description: 'Information only: job work accrued by job receipts and not yet billed by the karigar, beside the accrual account balance.' },
  ],
  tasks: [
    { title: 'Check the accounts after the day', steps: ['Click Run now and keep the default window (start of the financial year to today).', 'Wait for the outcome Matched.'] },
    { title: 'Investigate drift', steps: ['Open the run with the outcome Drift.', 'Choose a check tab to see its differences; open a journal from its number.', 'Fix the cause (for example reprocess a posting exception or retry a stock leg), then run again.'] },
  ],
  workflows: [
    { title: 'Normal operation', description: 'Documents are posted → events reach the Engine within seconds → the daily scheduled run confirms Matched.' },
  ],
  insights: [
    { title: 'Work in progress is not drift', description: 'Events younger than the waiting time are skipped, and only differences that are still there in a second pass shortly after count.' },
    { title: 'Failed on both sides is counted, not drift', description: 'A document the Engine could not post has an open posting exception; it is counted under open exceptions with a link to Posting exceptions.' },
    { title: 'Nothing is changed', description: 'The reconciliation only reads. Differences need an accountant.' },
  ],
  tips: [
    'Stock and metal payable are compared as one company total each; balances are current, whatever the window.',
    'If a service cannot be reached the run fails with the reason and no drift is claimed.',
    'Runs of the last 90 days are kept.',
  ],
  related: [
    { path: '/accounts/posting-exceptions', label: 'Posting exceptions' },
    { path: '/accounts/event-mappings', label: 'Event mappings' },
    { path: '/reports/projections', label: 'Reporting data status' },
  ],
};
