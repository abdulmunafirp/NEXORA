import { requestData } from '@/shared/api/httpClient';
import type { CreateMenuItemValues, MenuItemDetails, MenuItemNode, PermissionOption } from '../models/menuModels';

const MENU = '/api/v1/menu-items';
const itemUrl = (id: string, suffix = '') => `${MENU}/${encodeURIComponent(id)}${suffix}`;

/**
 * Menu configuration API (User Administration, RolePermissionManagement.md §1.2, `admin.menu.configure`). Every change
 * answers the whole updated tree; routes must be in the route registry and permissions registered (checked by the server).
 */
export const menuService = {
  tree: (signal?: AbortSignal) => requestData<MenuItemNode[]>(MENU, signal ? { signal } : {}),
  create: (values: CreateMenuItemValues) => requestData<MenuItemNode[]>(MENU, { method: 'POST', body: values }),
  update: (node: MenuItemNode, details: MenuItemDetails) =>
    requestData<MenuItemNode[]>(itemUrl(node.id), { method: 'PUT', body: { ...details, rowVersion: node.rowVersion } }),
  setActive: (node: MenuItemNode, active: boolean) =>
    requestData<MenuItemNode[]>(itemUrl(node.id, active ? '/reactivate' : '/deactivate'), { method: 'POST', body: { rowVersion: node.rowVersion } }),
  /** Registered permissions (needs `admin.permission.view`). */
  permissions: (signal?: AbortSignal) => requestData<PermissionOption[]>('/api/v1/permissions', signal ? { signal } : {}),
};
