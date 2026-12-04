import { CheckCircleOutlined, StopOutlined } from '@ant-design/icons';
import { Popconfirm } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { IconAction, RowActions } from '@/shared/components/IconAction';
import type { UserListItem } from '../models/userModels';
import { UserPermissions } from '../models/userPermissions';

interface UserRowActionsProps {
  readonly user: UserListItem;
  /** Opens the deactivation dialog (a reason is mandatory, UserManagement.md §1.3). */
  readonly onDeactivate: (user: UserListItem) => void;
  readonly onReactivate: (user: UserListItem) => void;
}

/** Deactivate / reactivate icon of one user row (next_step.md R1), shown with `admin.user.deactivate`. */
export function UserRowActions({ user, onDeactivate, onReactivate }: UserRowActionsProps) {
  const canChange = usePermissions().has(UserPermissions.deactivate);
  if (!canChange) return null;
  return (
    <RowActions>
      {user.active
        ? <IconAction title="Deactivate" tone="danger" icon={<StopOutlined />} onClick={() => onDeactivate(user)} />
        : (
          <Popconfirm title={`Reactivate ${user.username}?`} okText="Reactivate" onConfirm={() => onReactivate(user)}>
            <IconAction title="Reactivate" tone="success" icon={<CheckCircleOutlined />} />
          </Popconfirm>
        )}
    </RowActions>
  );
}
