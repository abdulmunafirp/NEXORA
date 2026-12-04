/** Permission keys of the organisation screens (User Administration catalogue). UI hints only; the API enforces them. */
export const OrganizationPermissions = {
  view: 'admin.organization.view',
  create: 'admin.organization.create',
  edit: 'admin.organization.edit',
  deactivate: 'admin.organization.deactivate',
  configure: 'admin.organization.configure',
  export: 'admin.organization.export',
} as const;
