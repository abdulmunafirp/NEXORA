import { Drawer, Skeleton, Tabs, Typography } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useRole } from '../hooks/useRoleData';
import { CreateRoleForm } from './CreateRoleForm';
import { PermissionMatrix } from './PermissionMatrix';
import { RoleDetailsTab } from './RoleDetailsTab';
import { ActiveTag } from '@/shared/components/ActiveTag';

interface RoleDrawerProps {
  /** The role to show, or "new" to create one. */
  readonly roleId: string;
  readonly onClose: () => void;
  /** The list changed; with an id, open that role (after create or copy). */
  readonly onChanged: (openId?: string) => void;
}

function ExistingRole({ roleId, onChanged }: Omit<RoleDrawerProps, 'onClose'>) {
  const { state, reload } = useRole(roleId);
  if (state.phase === 'failed' && !state.data) {
    return <LoadError error={state.error} onRetry={() => void reload()} />;
  }
  if (!state.data) {
    return <Skeleton active paragraph={{ rows: 8 }} />;
  }
  const role = state.data;
  const changed = (openId?: string) => {
    if (!openId) void reload();
    onChanged(openId);
  };
  return (
    <>
      <Typography.Paragraph type="secondary">{role.code} · <ActiveTag active={role.active} /></Typography.Paragraph>
      <Tabs items={[
        { key: 'details', label: 'Details', children: <RoleDetailsTab role={role} onChanged={changed} /> },
        { key: 'permissions', label: 'Permissions', children: <PermissionMatrix role={role} onChanged={() => changed()} /> },
      ]} />
    </>
  );
}

/** Create a role, or view and edit one with its permission matrix (RolePermissionManagement.md §1.7). */
export function RoleDrawer({ roleId, onClose, onChanged }: RoleDrawerProps) {
  const drawerSize = useDrawerSize(720);
  const isNew = roleId === 'new';
  return (
    <Drawer open title={isNew ? 'New role' : 'Role'} size={drawerSize} onClose={onClose} destroyOnHidden>
      {isNew ? <CreateRoleForm onCreated={(id) => onChanged(id)} /> : <ExistingRole roleId={roleId} onChanged={onChanged} />}
    </Drawer>
  );
}
