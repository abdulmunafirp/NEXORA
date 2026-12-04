import type { OrganizationTreeNode } from '@/domains/organizations/models/organizationModels';
import { organizationService } from '@/domains/organizations/services/organizationService';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { TableQuery } from '@/shared/components/data-table';
import { dataScopeService, identityAdminService, userService } from '../services/userService';

/** One page of the user list for the current filters. */
export function useUserList(query: TableQuery) {
  return useAsyncData((signal) => userService.search(query, signal), [query]);
}

/** A user (User Administration) and the credential state (Identity) side by side. */
export function useUserDetail(id: string) {
  return useAsyncData(async (signal) => {
    const [user, identity] = await Promise.all([userService.get(id, signal), identityAdminService.status(id, signal)]);
    return { user, identity };
  }, [id]);
}

/**
 * Active financial entities that users can be assigned to (UserManagement.md §1.2). Only loaded when the user may view
 * organisations (the list needs `admin.organization.view`); current assignments are still shown from the user record.
 */
export function useAssignableOrganizations(enabled: boolean) {
  return useAsyncData((signal) => (enabled ? organizationService.financialEntities(signal) : Promise.resolve([])), [enabled]);
}

/** The user's data scope in one assigned organisation (`admin.data-scope.view`). */
export function useUserDataScopes(userId: string, organizationId: string | undefined) {
  return useAsyncData((signal) => (organizationId ? dataScopeService.get(userId, organizationId, signal) : Promise.resolve(null)), [userId, organizationId]);
}

/**
 * The organisation's own subtree for the unit picker (needs `admin.organization.view`; without it the stored units are
 * shown read-only). Null when not loaded or the organisation is not in the tree.
 */
export function useOrganizationSubtree(organizationId: string | undefined, enabled: boolean) {
  return useAsyncData(async (signal) => {
    if (!enabled || !organizationId) return null;
    return findNode(await organizationService.tree(signal), organizationId);
  }, [organizationId, enabled]);
}

function findNode(nodes: readonly OrganizationTreeNode[], id: string): OrganizationTreeNode | null {
  for (const node of nodes) {
    const found = node.id === id ? node : findNode(node.children, id);
    if (found) return found;
  }
  return null;
}
