/** Permission keys of the role screens (User Administration catalogue). UI hints only; the API enforces them. */
export const RolePermissions = {
  view: 'admin.role.view',
  export: 'admin.role.export',
  create: 'admin.role.create',
  edit: 'admin.role.edit',
  deactivate: 'admin.role.deactivate',
  assignPermissions: 'admin.role.assign-permissions',
  viewCatalogue: 'admin.permission.view',
} as const;
