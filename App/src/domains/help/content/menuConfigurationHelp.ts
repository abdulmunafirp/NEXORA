import type { ScreenHelp } from '../models/helpModels';

/** Help of Administration → Menu configuration. */
export const menuConfigurationHelp: ScreenHelp = {
  screen: 'Menu configuration',
  summary: 'Arrange the navigation menu: groups, items, order, icons, target screens and the permission that controls each item.',
  purpose: [
    'The side navigation of every user is built from this menu. A user only sees the items whose controlling permission they hold, and only active items.',
    'Items can point only to screens that exist in the application (the route registry), so the menu can never link to a missing page.',
  ],
  permissions: [
    { title: 'Configure the menu (admin.menu.configure)', description: 'Open this screen and change the menu. Changes apply to every user.' },
  ],
  features: [
    { title: 'Menu tree', description: 'Groups and items with their icons, routes and status. Drag an item onto another to move it below it, or between items to reorder.' },
    { title: 'Item editor', description: 'Code (stable identifier), title, icon, parent, screen (route), controlling permission and sort order, with Move up / Move down.' },
    { title: 'Activate / deactivate', description: 'Deactivated items disappear from every user’s menu but stay configured for later.' },
  ],
  tasks: [
    { title: 'Add a menu item', steps: ['Click Add item.', 'Enter a code (letters, digits, "." and "-", starting with a letter; kept as typed, unique ignoring letter case), a title and an icon.', 'Choose the parent group, the screen and the controlling permission.', 'Save item; it appears in the menu of every user who holds the permission.'] },
    { title: 'Reorder the menu', steps: ['Drag items within the tree, or select an item and use Move up / Move down.', 'The new order is saved immediately.'] },
    { title: 'Hide an item', steps: ['Select the item and click Deactivate, then confirm.', 'Reactivate it later to show it again.'] },
  ],
  workflows: [
    { title: 'Navigation design', description: 'Group screens by business area (e.g. Administration, Accounting) and order them by how often they are used.' },
    { title: 'Access control', description: 'The controlling permission links each item to Roles: users get the menu item only through a role that holds that permission.' },
    { title: 'Module roll-out', description: 'When a new screen is released, add its menu item and grant its permission to the right roles.' },
  ],
  insights: [
    { title: 'Navigation map', description: 'The tree shows the complete menu, including inactive items, and which permission opens each screen.' },
    { title: 'Permission coverage', description: 'Compare item permissions with the Roles screen to see which roles reach which screens.' },
    { title: 'Change history', description: 'Every menu change is recorded in the Audit log (category UserAdministration).' },
  ],
  tips: [
    'An item without a controlling permission is visible to every signed-in user.',
    'A group with no visible items is hidden automatically.',
  ],
  related: [
    { path: '/administration/roles', label: 'Roles' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
