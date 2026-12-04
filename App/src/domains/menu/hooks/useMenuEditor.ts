import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useAction } from '@/shared/hooks/useAction';
import { childrenOf, detailsOf, findNode, type CreateMenuItemValues, type MenuItemDetails, type MenuItemNode } from '../models/menuModels';
import { renumbered, sortOrderAt, type Placement } from '../models/menuPlacement';
import { menuService } from '../services/menuService';

/**
 * Moves an item to a placement: one update when a free sort order exists between the neighbours, otherwise the
 * siblings are renumbered (10, 20, …) one update at a time, each with the row version from the previous answer.
 */
async function applyPlacement(tree: readonly MenuItemNode[], dragged: MenuItemNode, placement: Placement): Promise<void> {
  const sortOrder = sortOrderAt(placement);
  if (sortOrder !== null) {
    await menuService.update(dragged, { ...detailsOf(dragged), parentId: placement.parentId, sortOrder });
    return;
  }
  let latest = tree;
  for (const { node, sortOrder: order } of renumbered(placement, dragged)) {
    const current = findNode(latest, node.id) ?? node;
    const parentId = node.id === dragged.id ? placement.parentId : current.parentId;
    latest = await menuService.update(current, { ...detailsOf(current), parentId, sortOrder: order });
  }
}

/** The placement one step up or down among the item's siblings, or null at the edge. */
function stepPlacement(tree: readonly MenuItemNode[], node: MenuItemNode, step: -1 | 1): Placement | null {
  const ordered = childrenOf(tree, node.parentId);
  const index = ordered.findIndex((item) => item.id === node.id) + step;
  if (index < 0 || index >= ordered.length) return null;
  return { parentId: node.parentId, siblings: ordered.filter((item) => item.id !== node.id), index };
}

/**
 * Menu tree and its changes (RolePermissionManagement.md §1.2, S5-Q5). After every change – also a rejected one, e.g. a
 * drop that would create a cycle – the tree is reloaded from the server.
 */
export function useMenuEditor() {
  const { state, reload } = useAsyncData((signal) => menuService.tree(signal), []);
  const { run, busy } = useAction();
  const tree = state.data ?? [];
  const change = async (work: () => Promise<unknown>, success: string) => {
    const done = await run(work, { success });
    await reload();
    return done !== undefined;
  };
  return {
    state, reload, busy, tree,
    move: (node: MenuItemNode, placement: Placement) => change(() => applyPlacement(tree, node, placement), 'Menu item moved.'),
    step: (node: MenuItemNode, direction: -1 | 1) => {
      const placement = stepPlacement(tree, node, direction);
      return placement ? change(() => applyPlacement(tree, node, placement), 'Menu item moved.') : Promise.resolve(false);
    },
    save: (node: MenuItemNode, details: MenuItemDetails) => change(() => menuService.update(node, details), 'Menu item saved.'),
    create: (values: CreateMenuItemValues) => change(() => menuService.create(values), 'Menu item added.'),
    setActive: (node: MenuItemNode, active: boolean) => change(() => menuService.setActive(node, active), active ? 'Menu item reactivated.' : 'Menu item deactivated.'),
  };
}

export type MenuEditor = ReturnType<typeof useMenuEditor>;

/** Registered permissions for the select; only loaded with `admin.permission.view`. */
export function usePermissionOptions(enabled: boolean) {
  return useAsyncData((signal) => (enabled ? menuService.permissions(signal) : Promise.resolve([])), [enabled]);
}
