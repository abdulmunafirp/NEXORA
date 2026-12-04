import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { Permission } from '../models/roleModels';
import { RolePermissions } from '../models/rolePermissions';
import { roleService } from '../services/roleService';

/** One granted permission as shown to people: its readable name and key. */
export interface GrantedPermission {
  readonly key: string;
  readonly name: string;
  readonly menuPath: string | null;
  readonly active: boolean;
}

/** Granted permissions of one module, in menu order. */
export interface GrantedPermissionGroup {
  readonly module: string;
  readonly permissions: readonly GrantedPermission[];
}

/** Without the catalogue (no `admin.permission.view`) the key is the name and its first segment the module. */
function describe(key: string, catalogue: ReadonlyMap<string, Permission>): GrantedPermission & { readonly module: string } {
  const permission = catalogue.get(key);
  return permission
    ? { key, name: permission.description || key, menuPath: permission.menuPath, active: permission.active, module: permission.module }
    : { key, name: key, menuPath: null, active: true, module: key.split('.')[0] ?? key };
}

/** The role's permission keys grouped by module (sorted), each module ordered by menu path, then key. */
function groupGranted(keys: readonly string[], catalogue: ReadonlyMap<string, Permission>): GrantedPermissionGroup[] {
  const described = keys.map((key) => describe(key, catalogue));
  const order = (a: GrantedPermission, b: GrantedPermission) => (a.menuPath ?? '~').localeCompare(b.menuPath ?? '~') || a.key.localeCompare(b.key);
  const modules = [...new Set(described.map((p) => p.module))].sort();
  return modules.map((module) => ({ module, permissions: described.filter((p) => p.module === module).sort(order) }));
}

async function loadGroups(roleId: string, canViewCatalogue: boolean, signal: AbortSignal): Promise<GrantedPermissionGroup[]> {
  const [role, catalogue] = await Promise.all([
    roleService.get(roleId, signal),
    canViewCatalogue ? roleService.permissions(signal).catch(() => []) : Promise.resolve([]),
  ]);
  return groupGranted(role.permissionKeys, new Map(catalogue.map((p) => [p.key, p])));
}

/**
 * Permissions granted to one role, grouped by module, from existing endpoints (the role and the permission catalogue).
 * `version` (the role's row version) reloads them after the role changed.
 */
export function useGrantedPermissions(roleId: string, version: number) {
  const canViewCatalogue = usePermissions().has(RolePermissions.viewCatalogue);
  return useAsyncData((signal) => loadGroups(roleId, canViewCatalogue, signal), [roleId, version, canViewCatalogue]);
}
