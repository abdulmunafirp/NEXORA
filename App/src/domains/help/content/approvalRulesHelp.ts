import type { ScreenHelp } from '../models/helpModels';

/** Help of Accounts → Approval rules (ApprovalWorkflow.md §1.2, §1.5). */
export const approvalRulesHelp: ScreenHelp = {
  screen: 'Approval rules',
  summary: 'Decide which roles approve the journals of the active company, by branch and amount, level by level.',
  purpose: [
    'An approval rule applies to journals of the whole company or of one branch (and the units below it) within an amount range. It lists the levels to approve in order, one role per level.',
    'When a journal is submitted, the Workflow picks one rule; running approvals keep the rule as it was when they started, so later changes never affect them.',
  ],
  permissions: [
    { title: 'View (workflow.rule.view)', description: 'Open the screen, see every rule, export the list.' },
    { title: 'Configure (workflow.rule.configure)', description: 'Create, edit, deactivate and reactivate rules.' },
  ],
  features: [
    { title: 'Rules list', description: 'Name, branch, amount range, levels, independence, priority and status; search, sort, filter and CSV / PDF export.' },
    { title: 'Organization Name', description: 'Searchable list of the organization units of the company you may access; type part of the code or name. Empty means the whole company.' },
    { title: 'Level editor', description: 'Add, remove and reorder up to five levels and choose the role of each. A warning tag marks roles without an active holder.' },
  ],
  tasks: [
    { title: 'Create a rule', steps: ['Click New rule.', 'Name it, leave Organization Name empty for the whole company or type to search and pick an organization unit (zone, branch …).', 'Enter the amount range (the upper bound is exclusive; empty means no limit) and the priority.', 'Add the levels with their roles and save.'] },
    { title: 'Retire a rule', steps: ['Open the rule and click Deactivate.', 'Rules are never deleted; Reactivate brings one back.'] },
  ],
  workflows: [
    { title: 'Selection order', description: 'Active rules of the company and type → the branch matches (the rule\'s branch is the journal\'s branch or above it; company-wide rules match all) → the amount is in the range → the deepest branch wins, then the lowest priority, then the oldest rule.' },
    { title: 'No rule applies', description: 'The journal is approved automatically and an "approved automatically" entry is kept for the trail – unless the company setting accounts.journal.approval-required is on; then the journal is rejected with "No approval rule applies".' },
    { title: 'Independence', description: 'On (default): the submitter never approves their own journal and one user decides at most one level. Off: small companies may let a submitter holding the role approve.' },
    { title: 'System Administrator', description: 'Holders of the system-defined System Administrator role see and change every rule and may decide any level of any branch, even without the level\'s role. Independence still applies to them.' },
  ],
  insights: [
    { title: 'Ambiguity', description: 'Two active rules of the same branch with overlapping amounts and the same priority are refused, so the selection always has one answer.' },
    { title: 'Audit', description: 'Every rule change is recorded in the Audit log (category Configuration) with previous and new values.' },
  ],
  tips: [
    'Amounts are in the company\'s base currency (the journal total debit).',
    'A rule whose role has no holder still starts approvals – they wait until someone holds the role, or the submitter withdraws.',
    'Use a branch rule for exceptions and a company-wide rule as the default.',
  ],
  related: [
    { path: '/accounts/approvals', label: 'My approvals' },
    { path: '/administration/roles', label: 'Roles' },
    { path: '/administration/settings', label: 'Settings' },
  ],
};
