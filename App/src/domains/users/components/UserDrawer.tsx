import { Drawer, Skeleton, Tabs, Typography } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import type { OrganizationUnit } from '@/domains/organizations/models/organizationModels';
import { AvatarImage } from '@/shared/components/AvatarImage';
import { LoadError } from '@/shared/components/LoadError';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useUserDetail } from '../hooks/useUserData';
import { userService } from '../services/userService';
import type { UserDetail } from '../models/userModels';
import { UserPermissions } from '../models/userPermissions';
import { CreateUserForm } from './CreateUserForm';
import { UserDataAccessTab } from './UserDataAccessTab';
import { UserOrganizationsTab, UserProfileTab } from './UserEditTabs';
import { UserRolesTab } from './UserRolesTab';
import { UserSecurityPanel } from './UserSecurityPanel';
import { IdentityStatusTag } from './UserStatusTags';

interface UserDrawerProps {
  /** The user to show, or "new" to create one. */
  readonly userId: string;
  readonly organizations: readonly OrganizationUnit[];
  readonly onClose: () => void;
  readonly onChanged: (user?: UserDetail) => void;
}

function ExistingUser({ userId, organizations, onChanged }: Omit<UserDrawerProps, 'onClose'>) {
  const { state, reload } = useUserDetail(userId);
  const canViewDataScope = usePermissions().has(UserPermissions.viewDataScope);
  if (state.phase === 'failed' && !state.data) {
    return <LoadError error={state.error} onRetry={() => void reload()} />;
  }
  if (!state.data) {
    return <Skeleton active paragraph={{ rows: 8 }} />;
  }
  const { user, identity } = state.data;
  const changed = () => {
    void reload();
    onChanged();
  };
  return (
    <>
      <div className="mb-4 flex items-center gap-3">
        <AvatarImage size={48} name={user.displayName} reloadKey={user.id} load={(signal) => userService.avatar(user.id, signal)} />
        <Typography.Text type="secondary">{user.username} · <IdentityStatusTag status={user.identityStatus} /></Typography.Text>
      </div>
      <Tabs items={[
        { key: 'profile', label: 'Details', children: <UserProfileTab user={user} onChanged={changed} /> },
        { key: 'organizations', label: 'Organisations', children: <UserOrganizationsTab user={user} organizations={organizations} onChanged={changed} /> },
        { key: 'roles', label: 'Roles', children: <UserRolesTab user={user} /> },
        ...(canViewDataScope ? [{ key: 'data-access', label: 'Data access', children: <UserDataAccessTab user={user} /> }] : []),
        { key: 'security', label: 'Security', children: <UserSecurityPanel user={user} identity={identity} onChanged={changed} /> },
      ]} />
    </>
  );
}

/** Create a user, or view and edit one (UserManagement.md §1.6), incl. the Data access tab (DataAccessScopes.md §1.4). */
export function UserDrawer({ userId, organizations, onClose, onChanged }: UserDrawerProps) {
  const drawerSize = useDrawerSize(560);
  const isNew = userId === 'new';
  return (
    <Drawer open title={isNew ? 'New user' : 'User'} size={drawerSize} onClose={onClose} destroyOnHidden>
      {isNew
        ? <CreateUserForm organizations={organizations} onCreated={(user) => onChanged(user)} />
        : <ExistingUser userId={userId} organizations={organizations} onChanged={onChanged} />}
    </Drawer>
  );
}
