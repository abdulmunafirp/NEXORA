import type { ScreenHelp } from '../models/helpModels';

/** Help of Reports → Reporting data status (ReportingProjections.md §1.8). */
export const reportingStatusHelp: ScreenHelp = {
  screen: 'Reporting data status',
  summary: 'Shows how current and complete the reporting data of the active company is, and lets authorised users reconcile or rebuild it.',
  purpose: [
    'Reports read a separate reporting copy of the ledger, filled automatically from the Accounting Engine after every posting.',
    'This screen shows whether that copy is loaded, how current it is and whether it still matches the Accounting Engine.',
  ],
  permissions: [
    { title: 'View (reports.projection.view)', description: 'See the status, the freshness and the history of reconciliations and rebuilds.' },
    { title: 'Reconcile and rebuild (reports.projection.rebuild)', description: 'Start a reconciliation or a rebuild. Both need access to every branch of the company.' },
  ],
  features: [
    { title: 'Load state', description: 'Live means the reporting data is complete. A new company is loaded automatically; while it loads, reports are not available yet.' },
    { title: 'Freshness', description: 'Data as of is the newest posting already in the reporting data. Postings waiting are postings the Accounting Engine has that reporting has not applied yet; Not current appears when they wait longer than the configured limit.' },
    { title: 'Reconciliation', description: 'Every 30 minutes, and on request, balances, the number of ledger lines and every open item are compared with the Accounting Engine, and the chart of accounts, financial years and periods and parties with the services that own them. Only differences that are still there a minute later count as drift. Reference-data differences start a re-read of that data automatically; the next reconciliation confirms the repair.' },
    { title: 'Rebuild', description: 'Copies the ledger again from the Accounting Engine and replaces the reporting data in one step. Reports keep working and postings made meanwhile are kept. If it fails, the previous data stays.' },
    { title: 'Operational data', description: 'The copies of the posted sales and purchase documents and the confirmed orders behind the Sales register, Purchase register, GST summary and Order book. They are loaded when one of those reports is first opened and kept current by the documents as they are posted. The reconciliation also compares their counts and totals with Sales and Purchasing and re-reads what differs; Rebuild operational data reads everything again and removes rows the services no longer have.' },
    { title: 'History', description: 'Reconciliation and rebuild runs of the last 90 days. Open a run to see its differences with account, branch, period and party names.' },
  ],
  tasks: [
    { title: 'Check the data after an outage', steps: ['Look at Freshness: postings waiting should go back to 0.', 'Click Reconcile now and wait for the result Matched.'] },
    { title: 'Repair drift', steps: ['Open the run with the result Drift to see what differs.', 'Click Rebuild, give the reason (at least 10 characters) and confirm.', 'Wait until the rebuild is Completed, then click Reconcile now.'] },
  ],
  workflows: [
    { title: 'Normal operation', description: 'Postings reach the reporting data within seconds → the scheduled reconciliation confirms Matched → nothing to do.' },
  ],
  insights: [
    { title: 'Nothing is changed automatically', description: 'Drift is shown and audited; a person decides whether to rebuild.' },
    { title: 'Every posting counts once', description: 'A posting delivered twice, or included in a rebuild and delivered again, is never counted twice.' },
  ],
  tips: [
    'The screen refreshes itself every few seconds while a load or run is in progress.',
    'If the Accounting Engine cannot be reached, the last successful check time stays visible and no drift is reported.',
    'Reconciliations and rebuilds are audited in the audit log.',
  ],
  related: [
    { path: '/accounts/posting-exceptions', label: 'Posting exceptions' },
    { path: '/accounts/journals', label: 'Journals' },
  ],
};
