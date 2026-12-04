import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { roleService, userRoleService } from '../services/roleService';

/** All roles with permission and holder counts. */
export function useRoleList() {
  return useAsyncData((signal) => roleService.list(signal), []);
}

/** Roles to choose from when assigning (only loaded when the user may view roles). */
export function useRoleOptions(enabled: boolean) {
  return useAsyncData((signal) => (enabled ? roleService.list(signal) : Promise.resolve([])), [enabled]);
}

/** One role with its permission keys. */
export function useRole(id: string) {
  return useAsyncData((signal) => roleService.get(id, signal), [id]);
}

/** The permission catalogue (only loaded when the user may view it). */
export function usePermissionCatalogue(enabled: boolean) {
  return useAsyncData((signal) => (enabled ? roleService.permissions(signal) : Promise.resolve([])), [enabled]);
}

/** A user's roles in one organisation. */
export function useUserRoles(userId: string, organizationId: string | undefined) {
  return useAsyncData((signal) => (organizationId ? userRoleService.list(userId, organizationId, signal) : Promise.resolve([])), [userId, organizationId]);
}
