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
    { title: 'Apply mapping set (accounts.event.apply-template)', description: 'Apply a seeded mapping set: the accounts it needs and a company-wide rule for every amount in one step. Viewing the preview needs only View.' },
  ],
  features: [
    { title: 'Components and sides', description: 'Each event has named amounts (for example Gross, Net, Tax). A rule maps one amount on one side (debit or credit) to an account.' },
    { title: 'Fixed account or role', description: 'A rule names a ledger account, or a role filled from the event: the customer / supplier control account, or the bank account of the event.' },
    { title: 'Conditions', description: 'A rule can apply only to one item category (Inventory events), branch, party category or payment method. The most specific matching rule wins: item category counts most, then branch, then party category, then payment method. Inventory events carry one line per item category, and each line is mapped on its own, so each category can post to its own inventory account.' },
    { title: 'Completeness', description: 'An event is complete when every required amount has a company-wide rule on each side it needs.' },
    { title: 'Simulate', description: 'Enter sample amounts and see the journal lines; nothing is saved.' },
    { title: 'Mapping sets', description: 'A mapping set is a ready-made set of accounts and company-wide rules for a kind of business, for example "Jewellery retail (Ind AS)" for a company on the Ind AS standard chart. The preview lists the accounts to create, the existing accounts used, the rules to add, your own rules kept and any conflicts, and the sets applied before.' },
  ],
  tasks: [
    {
      title: 'Map every event with a mapping set',
      steps: [
        'Apply the standard chart for your accounting standard first (Chart of accounts).',
        'Choose "Apply mapping set", pick the set and read the preview: Accounts, Rules and History.',
        'If a row says Conflict (for example an account code used for a different kind of account), fix it in the chart or the rules and open the preview again.',
        'Choose Apply. Every event of the set becomes complete; add branch, party-category, payment-method or item-category rules afterwards if you need them.',
      ],
    },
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
    { title: 'Safe to apply again', description: 'A mapping set only fills gaps: it never changes or removes your rules and never touches conditional rules. Applying it again adds what is missing, and any conflict stops the whole apply with nothing written.' },
  ],
  tips: [
    'Rules never hold amounts or formulas; the amounts come from the event.',
    'Deactivate a rule instead of deleting it; changes are recorded in the audit log.',
    'A mapping set does not create customer, supplier or bank accounts: give each party its control account and each bank or cash account its ledger account.',
  ],
  related: [
    { path: '/accounts/chart', label: 'Chart of accounts' },
    { path: '/accounts/journals', label: 'Journals' },
  ],
};
