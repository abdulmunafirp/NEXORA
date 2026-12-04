import type { ScreenHelp } from '../models/helpModels';

/** Help of Administration → Roles. */
export const rolesHelp: ScreenHelp = {
  screen: 'Roles',
  summary: 'Define roles as bundles of permissions; users receive roles per organisation.',
  purpose: [
    'A permission allows one action (for example "view users" or "export audit records"). The services register their permissions automatically; Roles groups them into job-oriented roles such as AP clerk or Auditor.',
    'Roles are assigned to users per organisation on the Users screen. Permissions are never stored in the sign-in token, so a change takes effect within moments without signing out.',
  ],
  permissions: [
    { title: 'View (admin.role.view)', description: 'Open the screen, the role list and the role details.' },
    { title: 'Create / Edit (admin.role.create / admin.role.edit)', description: 'Create, copy and rename roles.' },
    { title: 'Assign permissions (admin.role.assign-permissions)', description: 'Change the permissions of a role in the permission matrix.' },
    { title: 'Deactivate (admin.role.deactivate)', description: 'Deactivate and reactivate roles from the row icons.' },
    { title: 'Export (admin.role.export)', description: 'Export the role list as CSV or PDF.' },
  ],
  features: [
    { title: 'Role list', description: 'Code, name (System roles are marked), number of users holding the role, and status. Search, sort and filter in the browser.' },
    { title: 'Permissions row', description: 'The Permissions icon of a row expands it to list the role’s permissions grouped by module, with the menu path each controls.' },
    { title: 'Role drawer', description: 'Details (name, description, Copy) and Permissions (matrix grouped by module with select-all per group).' },
    { title: 'Retired permissions', description: 'Permissions no longer declared by their service are tagged “No longer used”; they can be removed from roles but not added.' },
    { title: 'System Administrator', description: 'Holds every permission automatically; it cannot be edited or deactivated.' },
  ],
  tasks: [
    { title: 'Create a role', steps: ['Click New role.', 'Enter a code (starts with a letter; letters, digits, "-" and "_"; kept as typed, unique ignoring letter case, cannot be changed later) and a unique name.', 'Create, then open the role → Permissions, tick what the role may do and Save permissions.'] },
    { title: 'Start from an existing role', steps: ['Open the role → Details → Copy.', 'Enter the new code and name; the permissions are copied.', 'Adjust the permissions and save.'] },
    { title: 'Review a role', steps: ['Click the Permissions icon in the row to expand its permissions, or open the role.', 'Check the Users column to see how many users hold it.'] },
    { title: 'Retire a role', steps: ['Click the red Deactivate icon in the row and confirm.', 'Users keep the assignment but lose the role’s permissions until it is reactivated.'] },
  ],
  workflows: [
    { title: 'Access design', description: 'Create roles per job → assign permissions → assign roles to users per organisation (Users → Roles tab) → limit data with data access scopes.' },
    { title: 'Segregation of duties', description: 'Keep conflicting permissions (e.g. create and approve) in different roles and review holders regularly.' },
    { title: 'New module release', description: 'New services register new permissions automatically; add them to the right roles here.' },
  ],
  insights: [
    { title: 'Who can do what', description: 'The expanded Permissions row and the matrix show exactly which actions a role allows; the Users column shows how widely it is held.' },
    { title: 'Access reviews', description: 'Export the role list (CSV/PDF) with the number of permissions and users for periodic reviews.' },
    { title: 'Change trail', description: 'Role creation, renames, permission changes and status changes are in the Audit log (category UserAdministration).' },
  ],
  tips: [
    'Permission changes apply to every holder within moments – review before saving.',
    'A change made by someone else meanwhile is refused; the list reloads with the current state.',
  ],
  related: [
    { path: '/administration/users', label: 'Users' },
    { path: '/administration/menu', label: 'Menu configuration' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
