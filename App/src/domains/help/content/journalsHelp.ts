import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Journals (JournalManagement.md §1.6). */
export const journalsHelp: ScreenHelp = {
  screen: 'Journals',
  summary: 'Enter manual journals for the active company, submit them for approval, post them to the general ledger and reverse posted ones.',
  purpose: [
    'A journal records a business event as debits and credits to ledger accounts. Every journal must balance: total debits equal total credits.',
    'Journals start as drafts you can save at any time, even unbalanced. Submitting checks the journal and hands it to approval; approved journals are posted to the general ledger by an explicit Post.',
    'The working reference of a draft (DR-…) is not the accounting number. The accounting number is assigned when the journal is posted, without gaps.',
  ],
  permissions: [
    { title: 'View (accounts.journal.view)', description: 'Open the screen, see journals of your branches and their details.' },
    { title: 'Create (accounts.journal.create)', description: 'Start new journals and copy existing ones.' },
    { title: 'Edit (accounts.journal.edit)', description: 'Change drafts.' },
    { title: 'Submit (accounts.journal.submit)', description: 'Submit drafts for approval and withdraw your own submissions.' },
    { title: 'Cancel (accounts.journal.cancel)', description: 'Cancel drafts and approved journals that are not posted.' },
    { title: 'Post (accounts.journal.post)', description: 'Post approved journals; the accounting number is assigned at that moment.' },
    { title: 'Reverse (accounts.journal.reverse)', description: 'Reverse posted journals with a posted reversal journal.' },
    { title: 'Export (accounts.journal.export)', description: 'Export the journal list as CSV or PDF.' },
  ],
  features: [
    { title: 'Journal list', description: 'Number (or draft reference), date, status, branch, narration and amount, with search, status filter (including "Pending"), sorting, paging and export.' },
    { title: 'Entry grid', description: 'Account search by code or name, debit and credit (typing one clears the other), description and – when switched on – a branch per line. Running totals show the difference until the journal balances.' },
    { title: 'Period check', description: 'Next to the date the screen shows the financial period and its status. Journals can be submitted only for dates in an Open period.' },
    { title: 'Control-account warning', description: 'Lines on cash, bank, receivable or payable control accounts are allowed; submitting shows a warning naming those lines.' },
    { title: 'Read-only view', description: 'Submitted, under approval, approved, rejected, cancelled and posted journals show their lines, totals, the rejection comment and the full status history. Who created, submitted and posted the journal and who made each status change is shown by name.' },
  ],
  tasks: [
    { title: 'Enter a journal', steps: ['Click New journal.', 'Pick the date (check that its period is Open), the branch and write the narration.', 'Enter the lines: choose the account, type the debit or the credit and a description. Press Enter on the last description for a new line.', 'Save draft to keep working later, or Submit when the difference is zero.'] },
    { title: 'Correct a draft', steps: ['Open the draft from the list.', 'Change the header or lines; Ctrl+Delete removes the line you are in.', 'Save draft or Submit.'] },
    { title: 'Cancel a journal', steps: ['Open the draft or approved journal and click Cancel.', 'An approved journal needs a reason. Cancelled journals cannot be reopened; use Copy to start again.'] },
    { title: 'Post a journal', steps: ['Open an Approved journal and click Post.', 'Check the date and its period (it must be Open) and confirm.', 'The journal gets its accounting number (e.g. JV-FY2026-000001) and its general ledger rows; it can no longer change.'] },
    { title: 'Reverse a posted journal', steps: ['Open the posted journal and click Reverse.', 'Leave the date empty for the company default (original date or today) or pick a date in an Open period; adjust the narration if needed.', 'A reversal journal (RV-…) with debit and credit swapped is posted at once; the original becomes Reversed and both link to each other.'] },
    { title: 'Withdraw a submission', steps: ['Open your journal while it is Submitted or Under approval and click Withdraw.', 'The journal is a draft again; correct it and submit it once more. Decisions already taken stay in the approval history.'] },
    { title: 'Repeat a journal', steps: ['Open any journal and click Copy.', 'A new draft dated today opens with the same branch, narration and lines; adjust and submit it.'] },
  ],
  workflows: [
    { title: 'Journal lifecycle', description: 'Draft → Submitted → (Under approval) → Approved → Posted. The submitter can withdraw a journal that waits for approval; a rejected journal is final (copy it to start again). Drafts and approved journals can be cancelled; a posted journal is corrected by a reversal.' },
    { title: 'Approval', description: 'Approval rules (by branch and amount) decide which roles approve a journal, level by level; the submitter never approves their own journal when the rule requires an independent approver. When no rule applies the journal is approved automatically, unless the company setting accounts.journal.approval-required asks for a rule – then it is rejected.' },
    { title: 'Month-end', description: 'Before a period is closed every journal dated in it must be posted, rejected or cancelled; use the Pending filter to find them.' },
  ],
  insights: [
    { title: 'Pending work', description: 'The Pending filter lists journals waiting for approval or posting.' },
    { title: 'Audit', description: 'Creation, every edit, submission, approval, cancellation and copy are recorded in the Audit log (category Transaction).' },
  ],
  tips: [
    'Drafts can be saved unbalanced and without accounts – only submitting checks everything.',
    'Accounting numbers have no gaps per company, journal type and financial year. The format comes from the settings numbering.journal.format and numbering.reversal.format (fixed for a year at its first posting) and must contain {FY} or {YYYY}; a failed posting never uses up a number.',
    'A posted journal shows its general ledger rows; posted and reversed journals can only be corrected by a reversal or a new journal.',
    'You see and enter journals only for the branches in your data access; company-level journals need access to the whole company.',
    'If the accounting configuration service is briefly unavailable, drafts still save; try submitting again shortly.',
  ],
  related: [
    { path: '/accounts/chart', label: 'Chart of accounts' },
    { path: '/accounts/periods', label: 'Years and periods' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
