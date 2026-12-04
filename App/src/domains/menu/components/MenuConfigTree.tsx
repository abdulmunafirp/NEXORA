import { Tag, Tree, type TreeDataNode, type TreeProps } from 'antd';
import type { Key } from 'react';
import { findNode, subtreeIds, type MenuItemNode } from '../models/menuModels';
import { placementFor, type DropPosition, type Placement } from '../models/menuPlacement';
import { MenuIconBadge } from './MenuIconBadge';

interface MenuConfigTreeProps {
  readonly tree: readonly MenuItemNode[];
  readonly selectedId: string | null;
  readonly disabled: boolean;
  readonly onSelect: (id: string) => void;
  readonly onDrop: (node: MenuItemNode, placement: Placement) => void;
}

/** Node text only (title and route); the icon chip and the Inactive tag keep their position. */
const NODE_TEXT_STYLE = { paddingTop: 3 } as const;

function NodeTitle({ node }: { readonly node: MenuItemNode }) {
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      {node.icon && <MenuIconBadge name={node.icon} inactive={!node.active} />}
      <span className={node.active ? 'font-medium' : 'text-ink-muted line-through'} style={NODE_TEXT_STYLE}>{node.title}</span>
      {node.route && <span className="text-xs text-ink-muted" style={NODE_TEXT_STYLE}>{node.route}</span>}
      {!node.active && <Tag className="m-0">Inactive</Tag>}
    </span>
  );
}

function toTreeData(nodes: readonly MenuItemNode[]): TreeDataNode[] {
  return nodes.map((node) => ({ key: node.id, title: <NodeTitle node={node} />, children: toTreeData(node.children) }));
}

/** antd reports the drop as a position relative to the target's index; -1 = before, 1 = after, on the node = inside. */
function dropPosition(info: Parameters<NonNullable<TreeProps['onDrop']>>[0]): DropPosition {
  if (!info.dropToGap) return 'inside';
  const index = Number(String(info.node.pos).split('-').pop());
  return info.dropPosition - index < 0 ? 'before' : 'after';
}

/**
 * Menu tree with drag-and-drop (S5-Q5): drop on an item to move it below that item, drop between items to reorder.
 * Drops into the item's own subtree are refused here (and by the server).
 */
export function MenuConfigTree({ tree, selectedId, disabled, onSelect, onDrop }: MenuConfigTreeProps) {
  const find = (key: Key) => findNode(tree, String(key));
  const allowDrop: TreeProps['allowDrop'] = ({ dragNode, dropNode }) => {
    const dragged = find(dragNode.key);
    return !!dragged && !subtreeIds(dragged).has(String(dropNode.key));
  };
  const handleDrop: TreeProps['onDrop'] = (info) => {
    const dragged = find(info.dragNode.key);
    const target = find(info.node.key);
    if (dragged && target && dragged.id !== target.id) onDrop(dragged, placementFor(tree, dragged, target, dropPosition(info)));
  };
  return (
    <Tree
      blockNode
      showLine
      defaultExpandAll
      draggable={disabled ? false : { icon: false }}
      treeData={toTreeData(tree)}
      selectedKeys={selectedId ? [selectedId] : []}
      onSelect={(keys) => keys[0] !== undefined && onSelect(String(keys[0]))}
      allowDrop={allowDrop}
      onDrop={handleDrop}
    />
  );
}
