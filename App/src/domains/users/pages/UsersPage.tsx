import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { OrganizationPermissions } from '@/domains/organizations/models/organizationPermissions';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { UserDrawer } from '../components/UserDrawer';
import { UserTable } from '../components/UserTable';
import { useAssignableOrganizations } from '../hooks/useUserData';
import { useUserRowActions } from '../hooks/useUserRowActions';
import { useUsersTable } from '../hooks/useUsersTable';
import type { UserDetail } from '../models/userModels';
import { UserPermissions } from '../models/userPermissions';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';

/** Administration → Users (UserManagement.md §1.6). */
export default function UsersPage() {
  const [openUserId, setOpenUserId] = useState<string | null>(null);
  const { query, setQuery, reset, list, exporter } = useUsersTable();
  const rowActions = useUserRowActions(list.reload);
  const { has } = usePermissions();
  const organizations = useAssignableOrganizations(has(OrganizationPermissions.view));
  const changed = (created?: UserDetail) => {
    if (created) setOpenUserId(created.id);
    void list.reload();
  };

  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Users" titleExtra={<ScreenHelpButton />} subtitle="People who sign in to NEXORA, their organisations and login status."
        actions={has(UserPermissions.create) && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpenUserId('new')}>New user</Button>} />
      <Card>
        {list.state.phase === 'failed' && !list.state.data
          ? <LoadError error={list.state.error} onRetry={() => void list.reload()} />
          : <UserTable columns={rowActions.columns} page={list.state.data} loading={list.state.phase === 'loading'} query={query}
              onQueryChange={setQuery} onReset={reset} onOpen={setOpenUserId} exporter={exporter} />}
      </Card>
      {rowActions.dialog}
      {openUserId && <UserDrawer userId={openUserId} organizations={organizations.state.data ?? []} onClose={() => setOpenUserId(null)} onChanged={changed} />}
    </div>
  );
}
