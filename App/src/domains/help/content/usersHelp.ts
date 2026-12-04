import type { ScreenHelp } from '../models/helpModels';

/** Help of Administration → Users. */
export const usersHelp: ScreenHelp = {
  screen: 'Users',
  summary: 'Manage the people who sign in to NEXORA: their details, organisations, roles, data access and sign-in security.',
  purpose: [
    'Users is where administrators create and maintain user accounts. A user is the business identity of a person; the password itself is kept only by the sign-in (Identity) service and never shown here.',
    'Every user works in one or more organisations (companies). What a user may do is decided by the roles held in each organisation, and which records they may see by their data access scope.',
  ],
  permissions: [
    { title: 'View users (admin.user.view)', description: 'Open this screen, search the list and open a user.' },
    { title: 'Create / Edit users', description: 'admin.user.create adds users; admin.user.edit changes details and organisation assignments.' },
    { title: 'Deactivate users (admin.user.deactivate)', description: 'Deactivate and reactivate users from the row icons.' },
    { title: 'Assign roles (admin.user.assign-roles)', description: 'Change the roles of a user per organisation (Roles tab).' },
    { title: 'Data access (admin.data-scope.view / .edit)', description: 'See or change which units and records a user may access.' },
    { title: 'Security actions', description: 'admin.user.reset-password sets a temporary password and unlocks accounts; admin.session.revoke signs a user out everywhere.' },
    { title: 'Export (admin.user.export)', description: 'Export the filtered list as CSV or PDF.' },
  ],
  features: [
    { title: 'User list', description: 'Photo, username, name, email, status (Active / Inactive), identity status (Login ready / Pending) and last login. Sort by any column header; search the whole table or a single column; filter by status and identity.' },
    { title: 'Photo preview', description: 'Hover a profile picture to see it larger.' },
    { title: 'Row actions', description: 'Deactivate (red) or Reactivate (green) a user directly from the list; clicking an icon does not open the user.' },
    { title: 'User drawer', description: 'Click a row to open the user: Details, Organisations, Roles, Data access and Security tabs.' },
    { title: 'Security panel', description: 'Shows whether a password is set, lock status, failed attempts, active sessions and the login history, with Set temporary password, Unlock and Revoke sessions.' },
    { title: 'Export', description: 'CSV or PDF of all rows matching the current search, filters and sort (capped by the server limit; you are warned when the result was cut off).' },
  ],
  tasks: [
    { title: 'Create a user', steps: ['Click New user.', 'Enter username (3–100 characters: letters, digits, ".", "_" or "-"; it cannot be changed later), email, first and last name.', 'Choose one or more organisations and mark the default one.', 'Save. The status is Active and the identity status Pending until the sign-in service has created the account (usually seconds) – then it shows Login ready.', 'Open the user → Security → Set temporary password (it becomes available by itself as soon as the login account exists – no reload needed), and give the password to the person; they must change it at the first sign-in.'] },
    { title: 'Give a user roles', steps: ['Open the user → Roles tab.', 'Choose the organisation.', 'Select the roles for that organisation and save. Inactive roles cannot be newly assigned.'] },
    { title: 'Limit what a user can see', steps: ['Open the user → Data access tab and choose the organisation.', 'Choose Whole organisation, or tick the units (optionally with everything below them).', 'Optionally add Own records and/or Assigned records, then save.'] },
    { title: 'Deactivate or reactivate a user', steps: ['Click the red stop icon in the row and enter a reason (10–500 characters).', 'The user can no longer sign in and all their sessions end immediately.', 'Use the green icon to reactivate; organisations and roles are kept.'] },
    { title: 'Help a locked-out user', steps: ['After 5 wrong passwords an account is locked for 15 minutes.', 'Open the user → Security → Unlock, or set a temporary password if the password is forgotten.'] },
  ],
  workflows: [
    { title: 'Onboarding', description: 'Organisation exists (Organisations) → create the user here → assign roles per organisation → set data access → set a temporary password → the user signs in and changes it.' },
    { title: 'Leaver / offboarding', description: 'Deactivate the user with a reason: sign-in stops and sessions are revoked at once; the history stays in the audit log.' },
    { title: 'Access review', description: 'Filter by status and review each user’s roles and data access; Roles shows how many users hold each role.' },
  ],
  insights: [
    { title: 'Account status overview', description: 'Filter Inactive or Pending to find accounts that are deactivated or not yet able to sign in.' },
    { title: 'Activity', description: 'Sort by Last login to find dormant accounts; the Security tab lists each sign-in with IP address, browser and result.' },
    { title: 'Exports for audits', description: 'CSV/PDF exports of the filtered list support periodic access reviews; every export is itself recorded in the audit log.' },
  ],
  tips: [
    'A change made by someone else meanwhile is refused with “changed by someone else” – reload and repeat.',
    'You cannot deactivate yourself, and the last active System Administrator cannot lose that role.',
  ],
  related: [
    { path: '/administration/roles', label: 'Roles' },
    { path: '/administration/organizations', label: 'Organisations' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
