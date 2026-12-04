import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Accounting event mappings (AccountingEventMapping.md §1.8). */
export const eventMappingsHelp: ScreenHelp = {
  screen: 'Accounting event mappings',
  summary: 'Decide which ledger accounts the automatic postings of other modules (sales, purchasing) use.',
  purpose: [
    'Other modules report business events such as "customer advance received" or "sales invoice posted". The accounting system turns each event into a journal using these rules.',
    'The event catalogue is the same for every company; each company maps the amounts of an event to its own accounts.',
  ],
  permissions: [
    { title: 'View (accounts.event.view)', description: 'See the catalogue, the rules and whether each event is completely mapped.' },
    { title: 'Configure (accounts.event.configure)', description: 'Create, change, deactivate and reactivate rules.' },
    { title: 'Simulate (accounts.event.simulate)', description: 'Try a sample payload and see the lines that would be posted.' },
  ],
  features: [
    { title: 'Components and sides', description: 'Each event has named amounts (for example Gross, Net, Tax). A rule maps one amount on one side (debit or credit) to an account.' },
    { title: 'Fixed account or role', description: 'A rule names a ledger account, or a role filled from the event: the customer / supplier control account, or the bank account of the event.' },
    { title: 'Conditions', description: 'A rule can apply only to one branch, party category or payment method. The most specific matching rule wins: branch counts most, then party category, then payment method.' },
    { title: 'Completeness', description: 'An event is complete when every required amount has a company-wide rule on each side it needs.' },
    { title: 'Simulate', description: 'Enter sample amounts and see the journal lines; nothing is saved.' },
  ],
  tasks: [
    {
      title: 'Map customer advances',
      steps: [
        'Choose "Customer advance received".',
        'New rule: Amount, Debit, Role "Bank / cash account of the event". New rule: Amount, Credit, Role "Customer / supplier control account".',
        'Simulate with an amount to check the two lines balance.',
      ],
    },
  ],
  workflows: [
    { title: 'Automatic accounting', description: 'Map the events → other modules send events → the accounting system posts them automatically → events that cannot be posted appear as posting exceptions.' },
  ],
  insights: [
    { title: 'No ties', description: 'Two active rules with the same conditions for the same amount and side are refused, so the result is always clear.' },
  ],
  tips: [
    'Rules never hold amounts or formulas; the amounts come from the event.',
    'Deactivate a rule instead of deleting it; changes are recorded in the audit log.',
  ],
  related: [
    { path: '/accounts/chart', label: 'Chart of accounts' },
    { path: '/accounts/journals', label: 'Journals' },
  ],
};
