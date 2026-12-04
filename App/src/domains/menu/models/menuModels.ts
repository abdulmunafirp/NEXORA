/** A node of the menu configuration tree (GET /api/v1/menu-items, inactive items included). */
export interface MenuItemNode {
  readonly id: string;
  readonly parentId: string | null;
  readonly code: string;
  readonly title: string;
  readonly icon: string | null;
  readonly route: string | null;
  readonly permissionKey: string | null;
  readonly sortOrder: number;
  readonly active: boolean;
  readonly rowVersion: number;
  readonly children: readonly MenuItemNode[];
}

/** Editable details of an item (the code is fixed after creation). */
export interface MenuItemDetails {
  readonly parentId: string | null;
  readonly title: string;
  readonly icon: string | null;
  readonly route: string | null;
  readonly permissionKey: string | null;
  readonly sortOrder: number;
}

export interface CreateMenuItemValues extends MenuItemDetails {
  readonly code: string;
}

/** A registered permission (GET /api/v1/permissions) for the "controlling permission" select. */
export interface PermissionOption {
  readonly key: string;
  readonly description: string;
  readonly active: boolean;
}

/** Permission keys of the menu screen (User Administration catalogue). UI hints only; the API enforces them. */
export const MenuPermissions = {
  configure: 'admin.menu.configure',
  viewPermissions: 'admin.permission.view',
} as const;

/** Menu codes: 2–100 letters (A–Z, a–z), digits, '.' or '-', starting with a letter; stored as typed, unique ignoring case (same rule as the server). */
export const MENU_CODE_PATTERN = /^[A-Za-z][A-Za-z0-9.-]{1,99}$/;
export const MenuLimits = { code: 100, title: 200 } as const;

export function detailsOf(node: MenuItemNode): MenuItemDetails {
  return { parentId: node.parentId, title: node.title, icon: node.icon, route: node.route, permissionKey: node.permissionKey, sortOrder: node.sortOrder };
}

export function findNode(nodes: readonly MenuItemNode[], id: string): MenuItemNode | null {
  for (const node of nodes) {
    const found = node.id === id ? node : findNode(node.children, id);
    if (found) return found;
  }
  return null;
}

/** Ids of the node and everything below it (not allowed as its new parent). */
export function subtreeIds(node: MenuItemNode): Set<string> {
  return new Set([node.id, ...node.children.flatMap((child) => [...subtreeIds(child)])]);
}

/** The children of a parent (the top level for null), in menu order (sort order, then title – as the server). */
export function childrenOf(tree: readonly MenuItemNode[], parentId: string | null): MenuItemNode[] {
  const list = parentId ? findNode(tree, parentId)?.children ?? [] : tree;
  return [...list].sort((a, b) => a.sortOrder - b.sortOrder || a.title.localeCompare(b.title));
}
