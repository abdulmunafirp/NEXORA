import type { HelpItem, HelpTask } from '../models/helpModels';

/** Parts shared by the help of every report screen (C6 plan §2.1, §2.4). */

export const REPORT_VIEWER_FEATURES: readonly HelpItem[] = [
  { title: 'Parameters', description: 'Choose the range, branches and options, then click Run. The parameters are kept in the address, so a report can be bookmarked or shared and the browser Back button returns to it.' },
  { title: 'Data as of', description: 'Reports read the reporting copy of the ledger. The line above the report shows the newest posting it contains; an amber notice appears while postings are still on their way.' },
  { title: 'Still being prepared', description: 'While the reporting data of the company is loaded or upgraded, the report is tried again automatically every few seconds; after six tries a Retry button appears.' },
  { title: 'Reconciliation notice', description: 'A red notice means the last reconciliation found differences with the Accounting Engine. Users with access can open Reporting data status from the notice.' },
  { title: 'Branches', description: 'Without a branch choice the report covers every branch you may see. A branch-limited user only ever sees the branches of their data scope.' },
  { title: 'Export and print', description: 'CSV, PDF and Print are offered with the report family\'s export and print permissions. Every export is recorded in the audit log; PDF and print are limited to the configured number of lines – use CSV for more.' },
];

export const REPORT_EXPORT_TASK: HelpTask = {
  title: 'Export or print the report',
  steps: ['Run the report with the parameters you need.', 'Click Export and choose CSV, PDF or Print.', 'Print opens the PDF in a new tab; use the browser\'s print dialog there.'],
};

export const REPORT_TIPS: readonly string[] = [
  'Amounts in parentheses are negative.',
  'Click an account to open its Account ledger for the same range and branches.',
  'Accounts marked "not synchronised" were posted to before their names reached the reporting data; they are named after the next synchronisation.',
];
