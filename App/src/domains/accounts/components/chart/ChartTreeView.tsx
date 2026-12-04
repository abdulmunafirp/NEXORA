import { FileTextOutlined, FolderOutlined } from '@ant-design/icons';
import { Empty, Tag, Tree, type TreeDataNode } from 'antd';
import { useMemo } from 'react';
import { ACCOUNT_TYPE_COLORS, type ChartTreeNode } from '../../models/chartModels';

interface ChartTreeViewProps {
  readonly nodes: readonly ChartTreeNode[];
  readonly search: string;
  readonly selectedKey: string | null;
  readonly onSelect: (node: ChartTreeNode) => void;
}

function NodeTitle({ node }: { readonly node: ChartTreeNode }) {
  if (node.kind === 'Type') {
    return <Tag color={ACCOUNT_TYPE_COLORS[node.accountTypeCode]} className="m-0">{node.name}</Tag>;
  }
  return (
    <span className={`inline-flex items-center gap-2 ${node.active ? '' : 'opacity-50'}`}>
      {node.kind === 'Group' ? <FolderOutlined aria-hidden="true" /> : <FileTextOutlined aria-hidden="true" />}
      <span className="font-medium">{node.code}</span>
      <span className="text-ink-muted">{node.name}</span>
      {node.controlKind && <Tag className="m-0">{node.controlKind}</Tag>}
      {!node.active && <Tag className="m-0">Inactive</Tag>}
    </span>
  );
}

/** Nodes whose code or name contains the text, with their ancestors (types always stay). */
function filterNodes(nodes: readonly ChartTreeNode[], text: string): ChartTreeNode[] {
  return nodes.flatMap((node) => {
    const children = filterNodes(node.children, text);
    const matches = `${node.code} ${node.name}`.toLowerCase().includes(text);
    return matches || children.length > 0 || node.kind === 'Type' ? [{ ...node, children: matches ? node.children : children }] : [];
  });
}

function toTreeData(nodes: readonly ChartTreeNode[]): TreeDataNode[] {
  return nodes.map((node) => ({ key: node.key, title: <NodeTitle node={node} />, isLeaf: node.kind === 'Account', children: toTreeData(node.children) }));
}

function findNode(nodes: readonly ChartTreeNode[], key: string): ChartTreeNode | undefined {
  for (const node of nodes) {
    const found = node.key === key ? node : findNode(node.children, key);
    if (found) return found;
  }
  return undefined;
}

/** The chart tree (ChartOfAccounts.md §1.7): the five types on top, groups, accounts as leaves; search filters it. */
export function ChartTreeView({ nodes, search, selectedKey, onSelect }: ChartTreeViewProps) {
  const text = search.trim().toLowerCase();
  const visible = useMemo(() => (text ? filterNodes(nodes, text) : [...nodes]), [nodes, text]);
  if (visible.length === 0) {
    return <Empty description="No matching groups or accounts." />;
  }
  return (
    <Tree showLine defaultExpandAll blockNode key={text} treeData={toTreeData(visible)} selectedKeys={selectedKey ? [selectedKey] : []}
      onSelect={(keys) => { const node = keys[0] ? findNode(nodes, String(keys[0])) : undefined; if (node) onSelect(node); }} />
  );
}
