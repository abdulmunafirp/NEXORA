import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → My approvals (ApprovalWorkflow.md §1.5). */
export const approvalsHelp: ScreenHelp = {
  screen: 'My approvals',
  summary: 'Decide the journals waiting for your approval level and look back at the approvals you decided.',
  purpose: [
    'Submitted journals are approved level by level according to the approval rules of the company. A journal appears here when its current level is decided by a role you hold.',
    'The list never shows what you may not decide: journals you submitted yourself (when the rule requires an independent approver), levels after one you already decided, and journals of branches outside your data access.',
    'System Administrators see every waiting journal of the company that segregation of duties lets them decide, whatever the level role or branch; such decisions are marked "System Administrator override" in the trail and the Audit log.',
  ],
  permissions: [
    { title: 'View (workflow.approval.view)', description: 'Open the screen, see your pending approvals, your decisions and approval trails.' },
    { title: 'Decide (workflow.approval.decide)', description: 'Approve or reject. You still need the approver role of the level; it is checked at the moment you decide.' },
  ],
  features: [
    { title: 'Pending', description: 'Journal reference, date, branch, amount, narration, the level waiting for you (n of m with its role) and since when it waits. Approve and Reject buttons on every row; tick rows to approve several at once.' },
    { title: 'Decided', description: 'Every approval in which you decided a level, with its current status.' },
    { title: 'Journal view', description: 'Click a row to open the journal read-only: lines, totals and the approval trail, with Approve and Reject buttons at the top.' },
    { title: 'Bulk approval', description: 'Tick the rows (or the header box for the whole page) and click Approve selected. Each item is approved on its own with the usual checks; a result list shows which were approved and why others failed.' },
  ],
  tasks: [
    { title: 'Approve a journal', steps: ['Open the journal from the Pending tab and check lines and totals.', 'Click Approve, add a comment if useful and confirm.', 'If more levels follow, the journal moves on to the next role; after the last level it is Approved and can be posted.'] },
    { title: 'Approve several journals', steps: ['On the Pending tab, tick the journals to approve (up to 100).', 'Click Approve selected, add one comment for all if useful and confirm.', 'Read the result: approved items leave the list; failed items stay with their reason (for example decided meanwhile by someone else).'] },
    { title: 'Reject a journal', steps: ['Click Reject on the row or in the journal view.', 'Explain the reason (at least 5 characters) and confirm.', 'The journal becomes Rejected – final; the submitter copies it to start again.'] },
  ],
  workflows: [
    { title: 'Levels', description: 'Each level names one role. Any active holder of the role may decide it; a decision of one holder completes the level.' },
    { title: 'Segregation of duties', description: 'With independent approval (the default) the submitter cannot decide and one user decides at most one level. The posting step checks this again.' },
    { title: 'Withdraw', description: 'The submitter can withdraw a waiting journal; it disappears from your list and your earlier decisions stay in its trail.' },
  ],
  insights: [
    { title: 'Approval trail', description: 'Every submission of a journal keeps its rule, levels, decisions, comments and times; the journal view shows them.' },
    { title: 'Audit', description: 'Every decision is recorded in the Audit log (category Transaction).' },
  ],
  tips: [
    'Two approvers of the same level deciding at the same moment: one decision wins, the other gets a message to reload.',
    'A role granted to you works at once – no new sign-in is needed.',
    'Notifications of new approvals arrive with Phase 3; until then check this screen.',
  ],
  related: [
    { path: '/accounts/journals', label: 'Journals' },
    { path: '/accounts/approval-rules', label: 'Approval rules' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
