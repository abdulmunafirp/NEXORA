import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useReturnsTable } from '../../hooks/useReturnsTable';
import { ReturnPermissions, type ReturnSummary } from '../../models/returnModels';
import { PurchaseReturnDrawer } from './PurchaseReturnDrawer';
import { RETURN_COLUMNS } from './returnColumns';

type Opened = { readonly id: string | null } | null;

/** The return list with its drawer: New purchase return (create permission; choose a posted bill) and a click on a row opens the return. */
export function PurchaseReturnsWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useReturnsTable(version);
  const canCreate = usePermissions().has(ReturnPermissions.create);
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New purchase return</Button> : null;
  const body = table.list.state.phase === 'failed' && !table.list.state.data
    ? <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />
    : <DataTable<ReturnSummary> rowKey={(r) => r.id} columns={RETURN_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(r) => setOpened({ id: r.id })}
        toolbarExtra={toolbar} searchPlaceholder="Search debit note, bill or supplier" scrollX={1400} emptyText="No purchase returns." />;
  return (
    <Card>
      {body}
      {opened && <PurchaseReturnDrawer key={opened.id ?? 'new'} returnId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)}
        onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
