import { Alert, Empty, Skeleton, Tag, Typography } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { useGrantedPermissions, type GrantedPermissionGroup } from '../hooks/useGrantedPermissions';
import type { RoleSummary } from '../models/roleModels';

function ModuleSection({ group }: { readonly group: GrantedPermissionGroup }) {
  return (
    <section className="flex flex-col gap-2">
      <Typography.Text type="secondary" className="text-xs font-semibold uppercase tracking-wide">
        {group.module} ({group.permissions.length})
      </Typography.Text>
      <ul className="m-0 flex list-none flex-col gap-2 p-0">
        {group.permissions.map((p) => (
          <li key={p.key} className="flex flex-col">
            <span>{p.name} {!p.active && <Tag>No longer used</Tag>}</span>
            <Typography.Text type="secondary" className="text-xs">{p.key}{p.menuPath ? ` · ${p.menuPath}` : ''}</Typography.Text>
          </li>
        ))}
      </ul>
    </section>
  );
}

function GrantedPermissions({ role }: { readonly role: RoleSummary }) {
  const { state, reload } = useGrantedPermissions(role.id, role.rowVersion);
  if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
  if (state.phase !== 'loaded') return <Skeleton active title={false} paragraph={{ rows: 3 }} />;
  const total = state.data.reduce((sum, group) => sum + group.permissions.length, 0);
  return (
    <div className="flex flex-col gap-4">
      <Typography.Text type="secondary">{total} permission{total === 1 ? '' : 's'} in {state.data.length} module{state.data.length === 1 ? '' : 's'}</Typography.Text>
      <div className="grid grid-cols-1 gap-x-8 gap-y-6 md:grid-cols-2 xl:grid-cols-3">
        {state.data.map((group) => <ModuleSection key={group.module} group={group} />)}
      </div>
    </div>
  );
}

/** Expanded row of the role list: every permission the role grants, grouped by module (read-only). */
export function RolePermissionsPanel({ role }: { readonly role: RoleSummary }) {
  let content;
  if (role.grantsAll) {
    content = <Alert type="info" showIcon message="This role grants every active permission, including permissions added later." />;
  } else if (role.permissionCount === 0) {
    content = <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="No permissions are assigned to this role." />;
  } else {
    content = <GrantedPermissions role={role} />;
  }
  return <div className="px-2 py-3" aria-label={`Permissions of ${role.name}`}>{content}</div>;
}
