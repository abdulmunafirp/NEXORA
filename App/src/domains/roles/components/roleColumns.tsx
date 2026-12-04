import type { ReactNode } from 'react';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import type { RoleSummary } from '../models/roleModels';
import { RoleName } from './RoleCells';

const CODE_AND_NAME: readonly DataColumn<RoleSummary>[] = [
  { key: 'code', title: 'Code', value: (r) => r.code, sortable: true, searchable: true, width: 220 },
  {
    key: 'name', title: 'Name', value: (r) => r.name, sortable: true, searchable: true,
    exportValue: (r) => (r.isSystem ? `${r.name} (System)` : r.name), render: (r) => <RoleName role={r} />,
  },
];

const USERS_AND_STATUS: readonly DataColumn<RoleSummary>[] = [
  { key: 'holders', title: 'Users', value: (r) => r.holderCount, sortable: true, width: 110, responsive: ['md'] },
  activeColumn<RoleSummary>(),
];

/**
 * Columns of the role grid. The list is loaded completely and sorted/filtered in the browser. Permissions are not a
 * grid column: they open in the row's expanded area from its Permissions button.
 */
export const ROLE_COLUMNS: readonly DataColumn<RoleSummary>[] = [...CODE_AND_NAME, ...USERS_AND_STATUS];

/** Columns of the role export: the grid columns plus the permission count (exports have no expandable rows). */
export const ROLE_EXPORT_COLUMNS: readonly DataColumn<RoleSummary>[] = [
  ...CODE_AND_NAME,
  {
    key: 'permissions', title: 'Permissions', value: (r) => (r.grantsAll ? Number.MAX_SAFE_INTEGER : r.permissionCount),
    exportValue: (r) => (r.grantsAll ? 'All' : String(r.permissionCount)),
  },
  ...USERS_AND_STATUS,
];

/** The role columns plus an action column on screen (left out of exports). */
export function roleColumnsWith(actions: (role: RoleSummary) => ReactNode): readonly DataColumn<RoleSummary>[] {
  return [...ROLE_COLUMNS, { key: 'actions', title: 'Actions', value: () => '', exportable: false, width: 90, render: actions }];
}
