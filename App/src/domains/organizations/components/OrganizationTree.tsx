import { Empty, Tag, Tree, type TreeDataNode } from 'antd';
import type { OrganizationTreeNode } from '../models/organizationModels';

interface OrganizationTreeProps {
  readonly nodes: readonly OrganizationTreeNode[];
  readonly selectedId: string | null;
  readonly onSelect: (id: string) => void;
}

function NodeTitle({ node }: { readonly node: OrganizationTreeNode }) {
  return (
    <span className="inline-flex items-center gap-2">
      <span className="font-medium">{node.code}</span>
      <span className="text-ink-muted">{node.name}</span>
      {!node.active && <Tag className="m-0">Inactive</Tag>}
    </span>
  );
}

function toTreeData(nodes: readonly OrganizationTreeNode[]): TreeDataNode[] {
  return nodes.map((node) => ({ key: node.id, title: <NodeTitle node={node} />, children: toTreeData(node.children) }));
}

/** The organisation hierarchy (OrganizationManagement.md §1.4): select a unit to see and edit it. */
export function OrganizationTree({ nodes, selectedId, onSelect }: OrganizationTreeProps) {
  if (nodes.length === 0) {
    return <Empty description="No organisation units yet." />;
  }
  return (
    <Tree
      showLine
      defaultExpandAll
      blockNode
      treeData={toTreeData(nodes)}
      selectedKeys={selectedId ? [selectedId] : []}
      onSelect={(keys) => keys[0] && onSelect(String(keys[0]))}
    />
  );
}
