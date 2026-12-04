import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Posting exceptions (AccountingEventMapping.md §1.8). */
export const postingExceptionsHelp: ScreenHelp = {
  screen: 'Posting exceptions',
  summary: 'Accounting events from other modules that could not be posted automatically, and how to fix them.',
  purpose: [
    'Sales, purchasing and other modules send accounting events; the accounting system posts them automatically as journals of type Auto.',
    'When an event cannot be posted – a mapping is missing, the period is closed, the customer is unknown – it stops here instead of being lost.',
  ],
  permissions: [
    { title: 'View (accounts.posting-exception.view)', description: 'See the exceptions and their event data.' },
    { title: 'Reprocess (accounts.posting-exception.reprocess)', description: 'Post exceptions again after the cause is fixed.' },
    { title: 'Discard (accounts.posting-exception.discard)', description: 'Give up an event with a reason; the source module is told.' },
    { title: 'Reconciliation (accounts.posting-reconciliation.view)', description: 'Compare events, automatic journals and exceptions.' },
  ],
  features: [
    { title: 'Reason', description: 'Why the event was not posted, for example "Mapping missing" or "Period not open".' },
    { title: 'Reprocess', description: 'Runs the posting again with the stored event; on success the exception becomes Reprocessed and links to the journal.' },
    { title: 'Bulk reprocess', description: 'Select several open exceptions and reprocess them at once; each one gets its own result.' },
    { title: 'Period close', description: 'A period cannot be closed while an open exception is dated in it.' },
  ],
  tasks: [
    { title: 'Fix a missing mapping', steps: ['Open Accounting event mappings and add the missing rule.', 'Come back, select the exceptions and click Reprocess selected.'] },
    { title: 'Discard a wrong event', steps: ['Open the exception, click Discard and give the reason (at least 10 characters).'] },
  ],
  workflows: [
    { title: 'Daily check', description: 'Look at open exceptions → fix the cause (mapping, period, customer) → reprocess → check the Reconciliation tab.' },
  ],
  insights: [
    { title: 'Posted once', description: 'An event is posted at most once, even if it arrives several times.' },
  ],
  tips: [
    'Automatic journals appear in Journals with the type Auto and can be reversed there.',
    'Temporary outages are retried automatically and do not create exceptions.',
  ],
  related: [
    { path: '/accounts/event-mappings', label: 'Accounting event mappings' },
    { path: '/accounts/periods', label: 'Years and periods' },
    { path: '/accounts/journals', label: 'Journals' },
  ],
};
