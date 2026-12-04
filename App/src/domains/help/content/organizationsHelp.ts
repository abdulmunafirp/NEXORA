import type { ScreenHelp } from '../models/helpModels';

/** Help of Administration → Organisations. */
export const organizationsHelp: ScreenHelp = {
  screen: 'Organisations',
  summary: 'Build and maintain the company structure – enterprise, legal entities, companies, branches, departments and warehouses – and the unit types it is made of.',
  purpose: [
    'Organisations holds the hierarchy every other part of NEXORA relies on: users are assigned to companies, roles are granted per company, data access is limited to units, and accounting will post per company.',
    'The Hierarchy tab shows the tree and the details of the selected unit. The Unit types tab defines the levels of the tree and which level may sit under which.',
  ],
  permissions: [
    { title: 'View (admin.organization.view)', description: 'Open the screen, browse the tree and the unit details.' },
    { title: 'Create (admin.organization.create)', description: 'Add a root unit or a child unit.' },
    { title: 'Edit (admin.organization.edit)', description: 'Change names, legal name, registration number, base currency and addresses.' },
    { title: 'Deactivate (admin.organization.deactivate)', description: 'Deactivate and reactivate units.' },
    { title: 'Configure unit types (admin.organization.configure)', description: 'Add and change unit types and their allowed parents.' },
    { title: 'Export (admin.organization.export)', description: 'Export the unit-type list as CSV or PDF.' },
  ],
  features: [
    { title: 'Hierarchy tree', description: 'Every unit with its code and an Inactive tag where applicable. Select a unit to see and edit it on the right (below the tree on small screens).' },
    { title: 'Unit details', description: 'Code and type (fixed after creation), name, legal name, registration / tax number, base currency (companies only; locked once accounting data exists), status and audit information.' },
    { title: 'Addresses', description: 'Typed addresses per unit – Registered, Billing, Shipping, Correspondence – at most one of each type, with lines, city, state/region, postal code and country.' },
    { title: 'Add child unit', description: 'Creates a unit under the selected one; only the types allowed under it are offered.' },
    { title: 'Unit types', description: 'List of levels (code, name, allowed parents, financial entity, status) with search, sort, filters, edit and deactivate icons, and export.' },
  ],
  tasks: [
    { title: 'Add a branch to a company', steps: ['Select the company in the tree.', 'Click Add child unit.', 'Choose the unit type (e.g. Branch), enter a code (letters, digits, "-" and "_"; kept exactly as typed, unique ignoring letter case, cannot be changed) and a name.', 'Optionally add addresses, then Create.'] },
    { title: 'Create a company', steps: ['Select the legal entity it belongs to and click Add child unit.', 'Choose the Company type – it is the financial entity, so a base currency is required.', 'Enter code, name, legal name and registration number; add the Registered address; Create.'] },
    { title: 'Maintain addresses', steps: ['Select the unit → Addresses → Add address.', 'Choose the type and fill in at least line 1; the country is a two-letter code (e.g. AE).', 'Remove an entry to delete that address; Save changes.'] },
    { title: 'Deactivate a unit', steps: ['Deactivate its active child units first, and remove it from active users’ organisations.', 'Select the unit and choose Deactivate. Reactivating later requires an active parent.'] },
    { title: 'Add a unit type', steps: ['Open the Unit types tab → New type.', 'Enter code and name, choose the allowed parent types and whether it is a financial entity.', 'Save. The financial-entity flag and used parent links are protected once units of the type exist.'] },
  ],
  workflows: [
    { title: 'Company set-up', description: 'Enterprise → legal entity → company (base currency) → branches / departments / warehouses. Companies then appear in user assignments and the organisation switcher.' },
    { title: 'User onboarding', description: 'A user can only be assigned to active companies; their roles and data access are defined per company and unit.' },
    { title: 'Restructuring', description: 'Add new units and deactivate old ones (units are never deleted, so history and reports stay complete).' },
  ],
  insights: [
    { title: 'Structure at a glance', description: 'The tree shows the complete, current structure including inactive units.' },
    { title: 'Change history', description: 'Every create, edit, address change and status change is recorded with previous and new values in the Audit log (category Organization).' },
    { title: 'Reference for reporting', description: 'The hierarchy is the basis for consolidation and per-branch reporting in the accounting and reporting modules.' },
  ],
  tips: [
    'Only one active root unit is allowed.',
    'An edit made by someone else meanwhile is refused with “changed by someone else” – the details reload so you can repeat it.',
  ],
  related: [
    { path: '/administration/users', label: 'Users' },
    { path: '/administration/settings', label: 'Settings' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
