import { Alert, Button, Skeleton, Space, Tag } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { isConcurrencyConflict } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { usePermissionCatalogue } from '../hooks/useRoleData';
import type { Permission, Role } from '../models/roleModels';
import { RolePermissions } from '../models/rolePermissions';
import { roleService } from '../services/roleService';
import { PermissionMatrixGroup, type MatrixGroup } from './PermissionMatrixGroup';

interface PermissionMatrixProps {
  readonly role: Role;
  readonly onChanged: () => void;
}

/** Active permissions plus inactive ones the role still holds, grouped by module (sorted by menu path, then key). */
function groupByModule(catalogue: readonly Permission[], granted: ReadonlySet<string>): MatrixGroup[] {
  const shown = catalogue.filter((p) => p.active || granted.has(p.key));
  const modules = [...new Set(shown.map((p) => p.module))].sort();
  const order = (a: Permission, b: Permission) => (a.menuPath ?? '~').localeCompare(b.menuPath ?? '~') || a.key.localeCompare(b.key);
  return modules.map((module) => ({ module, permissions: shown.filter((p) => p.module === module).sort(order) }));
}

function MatrixEditor({ role, catalogue, onChanged }: PermissionMatrixProps & { readonly catalogue: readonly Permission[] }) {
  const editable = usePermissions().has(RolePermissions.assignPermissions);
  const [selected, setSelected] = useState<ReadonlySet<string>>(() => new Set(role.permissionKeys));
  const { run, busy } = useAction();
  const dirty = selected.size !== role.permissionKeys.length || role.permissionKeys.some((key) => !selected.has(key));
  const toggle = (keys: readonly string[], checked: boolean) => setSelected((current) => {
    const next = new Set(current);
    keys.forEach((key) => (checked ? next.add(key) : next.delete(key)));
    return next;
  });
  const save = () => void run(() => roleService.replacePermissions(role, [...selected]), {
    success: 'Permissions saved. They apply to the role holders on their next request.',
    onError: (error) => { if (isConcurrencyConflict(error)) onChanged(); return false; },
  }).then((saved) => saved && onChanged());

  return (
    <div className="flex flex-col gap-3">
      {editable && (
        <Space>
          <Button type="primary" onClick={save} loading={busy} disabled={!dirty}>Save permissions</Button>
          <Button onClick={() => setSelected(new Set(role.permissionKeys))} disabled={!dirty || busy}>Undo changes</Button>
        </Space>
      )}
      {groupByModule(catalogue, selected).map((group) => (
        <PermissionMatrixGroup key={group.module} group={group} selected={selected} editable={editable && !busy} onToggle={toggle} />
      ))}
    </div>
  );
}

/** The permission matrix of one role (RolePermissionManagement.md §1.3, §1.7). */
export function PermissionMatrix({ role, onChanged }: PermissionMatrixProps) {
  const canViewCatalogue = usePermissions().has(RolePermissions.viewCatalogue);
  const { state, reload } = usePermissionCatalogue(canViewCatalogue && !role.grantsAll);
  if (role.grantsAll) {
    return <Alert type="info" showIcon message="This role holds every active permission, including permissions registered later." />;
  }
  if (!canViewCatalogue) {
    return <Space wrap>{role.permissionKeys.map((key) => <Tag key={key}>{key}</Tag>)}</Space>;
  }
  if (state.phase === 'failed') {
    return <LoadError error={state.error} onRetry={() => void reload()} />;
  }
  if (!state.data || state.phase === 'loading') {
    return <Skeleton active paragraph={{ rows: 8 }} />;
  }
  return <MatrixEditor key={`${role.id}:${role.rowVersion}`} role={role} catalogue={state.data} onChanged={onChanged} />;
}
