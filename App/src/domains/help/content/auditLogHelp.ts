import type { ScreenHelp } from '../models/helpModels';

/** Help of Administration → Audit log. */
export const auditLogHelp: ScreenHelp = {
  screen: 'Audit log',
  summary: 'See who did what, when and with which result in the active organisation – with previous and new values – and prove that the trail is complete and unchanged.',
  purpose: [
    'Every service records security events and business changes (create, edit, deactivate, sign-in, permission denied, exports, …) in one tamper-evident audit trail. Records cannot be edited or deleted.',
    'Each record is linked to the previous one by a cryptographic hash; Verify integrity recalculates the chain and reports the first record that does not match.',
  ],
  permissions: [
    { title: 'View (audit.record.view)', description: 'Search and open audit records of the active organisation. Records without an organisation are visible to System Administrators only.' },
    { title: 'Verify integrity (audit.integrity.verify)', description: 'Run the hash-chain check for a date range.' },
    { title: 'Export (audit.record.export)', description: 'Export the matching records as CSV or PDF.' },
  ],
  features: [
    { title: 'Filters', description: 'Collapsed card at the top (expand with Show filters): date range (up to 93 days), category, outcome, user, action and entity. While collapsed it shows a summary of the applied filters.' },
    { title: 'Record list', description: 'When, user (username; display name on hover), category, action, outcome (Succeeded / Failed / Denied) and summary. Sort by column, table search, column filters.' },
    { title: 'Record details', description: 'Click a row: full record with previous and new values side by side, entity, organisation, service, client (IP address), correlation id and sequence number.' },
    { title: 'Verify integrity', description: 'Checks the chain for a date range and shows Valid, Broken (with the first broken record) or Empty, plus the number of records checked.' },
    { title: 'Export', description: 'CSV or PDF of all records matching the filters (capped by the server limit).' },
  ],
  tasks: [
    { title: 'Find out who changed a record', steps: ['Show filters → set the date range and, if known, the category and entity.', 'Search, then open the record.', 'Compare Previous and New values; the correlation id links all records of the same request.'] },
    { title: 'Investigate failed or denied access', steps: ['Filter Outcome = Denied (missing permission or data scope) or Failed (e.g. wrong password).', 'Filter or search by user to see their attempts.'] },
    { title: 'Verify the trail', steps: ['Click Verify integrity and choose the period.', 'Valid means every record in it is unchanged and none is missing; Broken names the first record that fails the check – report it to the system owner.'] },
    { title: 'Provide evidence', steps: ['Filter the records needed (period, user, category).', 'Export as PDF or CSV; the export itself is recorded in the audit log.'] },
  ],
  workflows: [
    { title: 'Security monitoring', description: 'Review sign-in failures, lockouts and denied actions (category Security, outcomes Failed/Denied) regularly.' },
    { title: 'Change management', description: 'Every administrative change (users, roles, organisations, settings, menu) can be traced back to the person and request.' },
    { title: 'Internal and external audit', description: 'Auditors filter and export the relevant period and verify the integrity of the trail for it.' },
  ],
  insights: [
    { title: 'Activity analysis', description: 'Sort and filter by user, category, action and outcome to see who is active, which changes happen and how often actions are refused.' },
    { title: 'Before/after comparison', description: 'Previous and new values show exactly what changed in each record.' },
    { title: 'Compliance evidence', description: 'Integrity checks prove the trail is complete and untampered; records are kept for the configured retention period (default 7 years).' },
  ],
  tips: [
    'Searching the audit log is itself audited.',
    'Narrow the date range for faster results; one search covers at most 93 days.',
  ],
  related: [
    { path: '/administration/users', label: 'Users' },
    { path: '/administration/roles', label: 'Roles' },
    { path: '/administration/settings', label: 'Settings' },
  ],
};
