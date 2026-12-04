import { Tag, Tree, type TreeDataNode } from 'antd';
import type { OrganizationTreeNode } from '@/domains/organizations/models/organizationModels';
import type { DataScopeEntry } from '../models/dataScopeModels';

interface UnitScopeTreeProps {
  /** The organisation (company) and its units. */
  readonly root: OrganizationTreeNode;
  /** Selected unit ids (form control value). */
  readonly value?: readonly string[];
  readonly onChange?: (unitIds: string[]) => void;
  readonly disabled?: boolean;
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

/** An inactive unit cannot be newly selected; one that is already stored stays selectable so it can be removed. */
function toTreeData(node: OrganizationTreeNode, selected: ReadonlySet<string>): TreeDataNode {
  return {
    key: node.id,
    title: <NodeTitle node={node} />,
    disableCheckbox: !node.active && !selected.has(node.id),
    children: node.children.map((child) => toTreeData(child, selected)),
  };
}

/**
 * Units of one organisation with checkboxes (DataAccessScopes.md §1.4). Checks are independent ("include units below"
 * is a separate switch), so checking a branch does not check its departments.
 */
export function UnitScopeTree({ root, value = [], onChange, disabled = false }: UnitScopeTreeProps) {
  const selected = new Set(value);
  return (
    <Tree
      checkable
      checkStrictly
      selectable={false}
      defaultExpandAll
      disabled={disabled}
      treeData={[toTreeData(root, selected)]}
      checkedKeys={{ checked: [...value], halfChecked: [] }}
      onCheck={(keys) => onChange?.((Array.isArray(keys) ? keys : keys.checked).map(String))}
    />
  );
}

/** The stored units as tags, for users who may not view the organisation tree. */
export function StoredUnitTags({ scopes }: { readonly scopes: readonly DataScopeEntry[] }) {
  const units = scopes.filter((s) => s.scopeType === 'Unit');
  return (
    <div className="flex flex-wrap gap-2">
      {units.map((s) => (
        <Tag key={s.unitId}>{s.unitCode} – {s.unitName}{s.unitActive === false ? ' (inactive)' : ''}</Tag>
      ))}
    </div>
  );
}
