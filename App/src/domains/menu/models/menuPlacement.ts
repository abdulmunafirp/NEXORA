import { childrenOf, type MenuItemNode } from './menuModels';

/** Where a dragged item is dropped relative to the target item. */
export type DropPosition = 'inside' | 'before' | 'after';

/** The new parent and the item's place among its new siblings (index in menu order, other siblings unchanged). */
export interface Placement {
  readonly parentId: string | null;
  readonly siblings: readonly MenuItemNode[];
  readonly index: number;
}

const STEP = 10;

/**
 * Translates a drop into parent + position (S5-Q5): on an item = last child of it; between items = the target's
 * parent, before or after the target.
 */
export function placementFor(tree: readonly MenuItemNode[], dragged: MenuItemNode, target: MenuItemNode, position: DropPosition): Placement {
  const parentId = position === 'inside' ? target.id : target.parentId;
  const siblings = childrenOf(tree, parentId).filter((node) => node.id !== dragged.id);
  if (position === 'inside') return { parentId, siblings, index: siblings.length };
  const targetIndex = siblings.findIndex((node) => node.id === target.id);
  return { parentId, siblings, index: position === 'before' ? targetIndex : targetIndex + 1 };
}

/**
 * A sort order between the neighbours at the placement, or null when there is no free integer between them (the
 * siblings then need new sort orders, see {@link renumbered}).
 */
export function sortOrderAt({ siblings, index }: Placement): number | null {
  const previous = siblings[index - 1]?.sortOrder;
  const next = siblings[index]?.sortOrder;
  if (previous === undefined && next === undefined) return STEP;
  if (previous === undefined) return (next ?? 0) - STEP;
  if (next === undefined) return previous + STEP;
  const middle = Math.floor((previous + next) / 2);
  return middle > previous && middle < next ? middle : null;
}

/** New sort orders (10, 20, …) for every sibling including the placed item, in the new order; unchanged ones left out. */
export function renumbered({ siblings, index }: Placement, placed: MenuItemNode): { node: MenuItemNode; sortOrder: number }[] {
  const ordered = [...siblings.slice(0, index), placed, ...siblings.slice(index)];
  return ordered
    .map((node, position) => ({ node, sortOrder: (position + 1) * STEP }))
    .filter(({ node, sortOrder }) => node.id === placed.id || node.sortOrder !== sortOrder);
}
