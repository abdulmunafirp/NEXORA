import { CheckCircleOutlined, SafetyCertificateOutlined, SafetyCertificateFilled, StopOutlined } from '@ant-design/icons';
import { Popconfirm } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { IconAction, RowActions } from '@/shared/components/IconAction';
import type { RoleSummary } from '../models/roleModels';
import { RolePermissions } from '../models/rolePermissions';

interface RoleRowActionsProps {
  readonly role: RoleSummary;
  readonly onChangeStatus: (role: RoleSummary, action: 'deactivate' | 'reactivate') => void;
  /** Whether the role's permissions are shown in its expanded row. */
  readonly permissionsOpen: boolean;
  readonly onTogglePermissions: (role: RoleSummary) => void;
}

/** Deactivate / reactivate icon, shown with `admin.role.deactivate`. System roles are protected and have none. */
function StatusAction({ role, onChangeStatus }: Pick<RoleRowActionsProps, 'role' | 'onChangeStatus'>) {
  const canChange = usePermissions().has(RolePermissions.deactivate);
  if (!canChange || role.isSystem) return null;
  const active = role.active;
  return (
    <Popconfirm title={active ? 'Deactivate this role for every user who holds it?' : 'Reactivate this role?'}
      okText={active ? 'Deactivate' : 'Reactivate'} okButtonProps={{ danger: active }}
      onConfirm={() => onChangeStatus(role, active ? 'deactivate' : 'reactivate')}>
      <IconAction title={active ? 'Deactivate' : 'Reactivate'} tone={active ? 'danger' : 'success'} icon={active ? <StopOutlined /> : <CheckCircleOutlined />} />
    </Popconfirm>
  );
}

/**
 * Row actions of one role (next_step.md R1): the Permissions toggle, which expands the row to list the role's
 * permissions, and the status change.
 */
export function RoleRowActions({ role, onChangeStatus, permissionsOpen, onTogglePermissions }: RoleRowActionsProps) {
  return (
    <RowActions>
      <IconAction title={permissionsOpen ? 'Hide permissions' : 'Permissions'} tone="view" onClick={() => onTogglePermissions(role)}
        icon={permissionsOpen ? <SafetyCertificateFilled /> : <SafetyCertificateOutlined />} />
      <StatusAction role={role} onChangeStatus={onChangeStatus} />
    </RowActions>
  );
}
