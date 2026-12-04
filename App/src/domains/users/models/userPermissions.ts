/**
 * Permission keys of the user screens (User Administration and Identity catalogues). Used only to show or hide
 * actions; the API enforces each of them.
 */
export const UserPermissions = {
  view: 'admin.user.view',
  export: 'admin.user.export',
  create: 'admin.user.create',
  edit: 'admin.user.edit',
  deactivate: 'admin.user.deactivate',
  resetPassword: 'admin.user.reset-password',
  revokeSessions: 'admin.session.revoke',
  assignRoles: 'admin.user.assign-roles',
  viewDataScope: 'admin.data-scope.view',
  editDataScope: 'admin.data-scope.edit',
} as const;
