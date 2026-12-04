import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Years and periods (FinancialPeriods.md §1.5). */
export const financialPeriodsHelp: ScreenHelp = {
  screen: 'Years and periods',
  summary: 'Create the financial years of the active company and control which monthly periods accept postings.',
  purpose: [
    'Every journal belongs to the period of its date. A period has one of four statuses: Future (not yet open), Open (postings allowed), Soft-closed (no new postings while the period is being closed) and Closed.',
    'A financial year is twelve consecutive months starting in any month. Years follow each other without gaps or overlaps.',
  ],
  permissions: [
    { title: 'View (accounts.year.view)', description: 'Open the screen, see years, periods, history and export the period list.' },
    { title: 'Create years (accounts.year.create)', description: 'Create the next financial year.' },
    { title: 'Open periods (accounts.period.open)', description: 'Open a future period, or undo a soft close.' },
    { title: 'Close periods (accounts.period.close)', description: 'Soft-close and close periods.' },
    { title: 'Re-open periods (accounts.period.reopen)', description: 'Re-open a closed period with a reason.' },
    { title: 'Close years (accounts.year.close)', description: 'Run the year-end close of an open year from its checklist.' },
    { title: 'Re-open years (accounts.year.reopen)', description: 'Re-open the latest closed year with a reason; its closing journal is reversed.' },
  ],
  features: [
    { title: 'Year selector', description: 'Choose a year to see its date range and how many periods are open, soft-closed, closed or future.' },
    { title: 'Period table', description: 'The twelve periods with dates, status tag and last change; actions appear only when the status allows them and you hold the permission. Search, filter by status and export CSV / PDF.' },
    { title: 'History', description: 'Every status change of a period with time, user and – for re-opens – the reason.' },
    { title: 'Two-step close', description: 'Soft-close first: new postings are refused. Close when every earlier period is closed and no journal of the period is still waiting for approval or posting.' },
    { title: 'Year status', description: 'Next to the selected year: Open, Closing... (the closing journal is being posted or reversed; the page refreshes every few seconds until it finishes) or Closed with the closing journal number (click it to open the journal) and the time of the close.' },
    { title: 'Close checklist', description: 'Close year lists every precondition with a pass / fail icon and a link to fix it: the year is open, periods 1-11 are closed and period 12 is soft-closed, no pending journals or open posting exceptions, the next year exists, a Retained earnings account is flagged in the chart of accounts, and every earlier year is closed. Close is enabled only when all pass.' },
  ],
  tasks: [
    { title: 'Create the first year', steps: ['Click Create year.', 'Choose the first month (any month) – the code is suggested as FY + the year of the last month.', 'Create. Twelve periods are created; the first is opened.'] },
    { title: 'Create the next year', steps: ['Click Create year: the first month is fixed to the day after the latest year ends.', 'Check the code and Create.'] },
    { title: 'Open the next month', steps: ['Find the Future period and click Open (green). Several periods may be open at the same time.'] },
    { title: 'Close a month', steps: ['Click Soft-close on the period – postings into it are refused from now on.', 'Make sure every journal of the period is posted, rejected, withdrawn or cancelled.', 'Click Close. Earlier periods must already be closed.'] },
    { title: 'Re-open a closed month', steps: ['Re-open later closed periods first (periods are re-opened from the latest backwards).', 'Click Re-open, enter the reason and confirm. The reason is kept in the history and the audit log.'] },
    { title: 'Close a year', steps: ['Close periods 1-11 and soft-close period 12; create the next year; flag the Retained earnings account in the chart of accounts.', 'Select the year and click Close year. Fix any failing checklist item with its link.', 'Click Close year in the dialog. The year shows Closing... while the Accounting Engine posts the closing journal (CL-...), which moves every income and expense balance per branch to Retained earnings.', 'When it finishes, period 12 and the year are Closed. The next year opens with the balance-sheet balances; check them with the opening check of the trial balance (opening snapshot).'] },
    { title: 'Re-open a closed year', steps: ['Only the latest closed year can be re-opened.', 'Click Re-open year and enter the reason (10-500 characters).', 'The closing journal is reversed, the opening snapshot of the next year is superseded and the year becomes Open again; it can be closed again later.'] },
  ],
  workflows: [
    { title: 'Month-end', description: 'Soft-close → finish approvals and postings → close → open the next month if not already open.' },
    { title: 'Journal entry', description: 'Journals are accepted only for dates in Open periods; the journal screen shows the period of the date and its status.' },
    { title: 'Year-end', description: 'Close the months -> soft-close the last month -> Close year (checklist) -> Closing... -> Closed with the closing journal CL-...; profit or loss now sits in Retained earnings and the next year starts with income and expense at zero. While a year is Closing or Closed its periods cannot change status.' },
  ],
  insights: [
    { title: 'Status overview', description: 'The year selector counts the periods per status; the table shows who changed each period and when.' },
    { title: 'Audit', description: 'Year creation and every period change are recorded in the Audit log (category Configuration).' },
  ],
  tips: [
    'Undo a soft close with Open if you closed a period too early – no reason is needed.',
    'Closing becomes available once the Accounting Engine reports pending journals; until then periods can be soft-closed.',
    'Periods close in date order and re-open from the latest backwards, so the books never have a closed month after an open one by accident.',
  ],
  related: [
    { path: '/accounts/chart', label: 'Chart of accounts' },
    { path: '/accounts/journals', label: 'Journals' },
    { path: '/reports/trial-balance', label: 'Trial balance' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
