import { Card, Checkbox, Tag, Typography } from 'antd';
import type { Permission } from '../models/roleModels';

export interface MatrixGroup {
  readonly module: string;
  readonly permissions: readonly Permission[];
}

interface PermissionMatrixGroupProps {
  readonly group: MatrixGroup;
  readonly selected: ReadonlySet<string>;
  readonly editable: boolean;
  readonly onToggle: (keys: readonly string[], checked: boolean) => void;
}

function PermissionRow({ permission, checked, editable, onToggle }: { readonly permission: Permission; readonly checked: boolean } & Omit<PermissionMatrixGroupProps, 'group' | 'selected'>) {
  return (
    <label className="flex cursor-pointer items-start gap-3 py-1">
      <Checkbox checked={checked} disabled={!editable || (!permission.active && !checked)} onChange={(e) => onToggle([permission.key], e.target.checked)} />
      <span className="flex flex-col">
        <span>
          {permission.description} {!permission.active && <Tag>No longer used</Tag>}
        </span>
        <Typography.Text type="secondary" className="text-xs">
          {permission.key}{permission.menuPath ? ` · ${permission.menuPath}` : ''}
        </Typography.Text>
      </span>
    </label>
  );
}

/** One module of the matrix with a "select all" box for its active permissions. */
export function PermissionMatrixGroup({ group, selected, editable, onToggle }: PermissionMatrixGroupProps) {
  const activeKeys = group.permissions.filter((p) => p.active).map((p) => p.key);
  const grantedCount = group.permissions.filter((p) => selected.has(p.key)).length;
  const allActive = activeKeys.length > 0 && activeKeys.every((key) => selected.has(key));
  const title = (
    <Checkbox checked={allActive} indeterminate={grantedCount > 0 && !allActive} disabled={!editable || activeKeys.length === 0}
      onChange={(e) => onToggle(e.target.checked ? activeKeys : group.permissions.map((p) => p.key), e.target.checked)}>
      <span className="capitalize">{group.module}</span> <Typography.Text type="secondary">({grantedCount}/{group.permissions.length})</Typography.Text>
    </Checkbox>
  );
  return (
    <Card size="small" title={title}>
      {group.permissions.map((permission) => (
        <PermissionRow key={permission.key} permission={permission} checked={selected.has(permission.key)} editable={editable} onToggle={onToggle} />
      ))}
    </Card>
  );
}
