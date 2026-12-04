import { requestData } from '@/shared/api/httpClient';
import type { ExportResult } from '@/shared/components/data-table';
import type {
  CopyRoleValues,
  CreateRoleValues,
  Permission,
  Role,
  RoleDetailsValues,
  RoleSummary,
  UserRole,
} from '../models/roleModels';

const ROLES = '/api/v1/roles';
const roleUrl = (id: string, suffix = '') => `${ROLES}/${encodeURIComponent(id)}${suffix}`;
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Roles, the permission matrix and the permission catalogue (User Administration, RolePermissionManagement.md §1.3). */
export const roleService = {
  list: (signal?: AbortSignal) => requestData<RoleSummary[]>(ROLES, withSignal(signal)),
  /** All roles for an export (needs `admin.role.export`; audited by the server). */
  export: () => requestData<ExportResult<RoleSummary>>(`${ROLES}/export`),
  get: (id: string, signal?: AbortSignal) => requestData<Role>(roleUrl(id), withSignal(signal)),
  create: (values: CreateRoleValues) => requestData<Role>(ROLES, { method: 'POST', body: values }),
  update: (role: Role, values: RoleDetailsValues) =>
    requestData<Role>(roleUrl(role.id), { method: 'PUT', body: { ...values, rowVersion: role.rowVersion } }),
  copy: (role: Role, values: CopyRoleValues) => requestData<Role>(roleUrl(role.id, '/copy'), { method: 'POST', body: values }),
  /** From a list row or a loaded role: only the id and the row version of the last read are sent. */
  setStatus: (role: Pick<Role, 'id' | 'rowVersion'>, action: 'deactivate' | 'reactivate') =>
    requestData<Role>(roleUrl(role.id, `/${action}`), { method: 'POST', body: { rowVersion: role.rowVersion } }),
  replacePermissions: (role: Role, permissionKeys: readonly string[]) =>
    requestData<Role>(roleUrl(role.id, '/permissions'), { method: 'PUT', body: { permissionKeys, rowVersion: role.rowVersion } }),
  permissions: (signal?: AbortSignal) => requestData<Permission[]>('/api/v1/permissions', withSignal(signal)),
};

const userRolesUrl = (userId: string) => `/api/v1/users/${encodeURIComponent(userId)}/roles`;

/** Roles of a user per organisation (§1.4). */
export const userRoleService = {
  list: (userId: string, organizationId: string, signal?: AbortSignal) =>
    requestData<UserRole[]>(`${userRolesUrl(userId)}?organizationId=${encodeURIComponent(organizationId)}`, withSignal(signal)),
  replace: (userId: string, organizationId: string, roleIds: readonly string[]) =>
    requestData<UserRole[]>(userRolesUrl(userId), { method: 'PUT', body: { organizationId, roleIds } }),
};
