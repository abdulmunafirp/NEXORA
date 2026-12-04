import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { RoleDrawer } from '../components/RoleDrawer';
import { RoleTable } from '../components/RoleTable';
import { useRoleRowActions } from '../hooks/useRoleRowActions';
import { useRolesTable } from '../hooks/useRolesTable';
import { RolePermissions } from '../models/rolePermissions';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';

/** Administration → Roles (RolePermissionManagement.md §1.3, §1.7). */
export default function RolesPage() {
  const { list, page, query, setQuery, reset, exporter } = useRolesTable();
  const { state, reload } = list;
  const { columns, expandedRow } = useRoleRowActions(reload);
  const [openRoleId, setOpenRoleId] = useState<string | null>(null);
  const { has } = usePermissions();
  const changed = (openId?: string) => {
    if (openId) setOpenRoleId(openId);
    void reload();
  };

  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Roles" titleExtra={<ScreenHelpButton />} subtitle="Roles bundle permissions; users receive roles per organisation."
        actions={has(RolePermissions.create) && <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpenRoleId('new')}>New role</Button>} />
      <Card>
        {state.phase === 'failed' && !state.data
          ? <LoadError error={state.error} onRetry={() => void reload()} />
          : <RoleTable columns={columns} page={page} loading={state.phase === 'loading'} query={query} onQueryChange={setQuery}
              onReset={reset} onOpen={setOpenRoleId} exporter={exporter} expandedRow={expandedRow} />}
      </Card>
      {openRoleId && <RoleDrawer roleId={openRoleId} onClose={() => setOpenRoleId(null)} onChanged={changed} />}
    </div>
  );
}
