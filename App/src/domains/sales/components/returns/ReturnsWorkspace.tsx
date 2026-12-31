import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { ReturnPermissions, type SalesReturnSummary } from '../../models/returnModels';
import { salesReturnService } from '../../services/returnService';
import { RETURN_COLUMNS } from './returnColumns';
import { ReturnDrawer } from './ReturnDrawer';

/** The server-paged list with the audited export (sales.return.export). */
function useReturnTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => salesReturnService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Sales returns', fileName: 'sales-returns', columns: RETURN_COLUMNS,
    fetchRows: () => salesReturnService.export(query),
    criteria: describeCriteria(query, RETURN_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(ReturnPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}

type Opened = { readonly id: string | null } | null;

/** Sales → Returns: the sales returns / GST credit notes of the user's branches (SalesReturnsAndReceipts.md §5 – §6). */
export function ReturnsWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useReturnTable(version);
  const canCreate = usePermissions().has(ReturnPermissions.create);
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New return</Button> : null;
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <Card>
      <DataTable<SalesReturnSummary> rowKey={(r) => r.id} columns={RETURN_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(r) => setOpened({ id: r.id })}
        toolbarExtra={toolbar} searchPlaceholder="Search credit note, invoice, customer or tag" scrollX={1400} emptyText="No sales returns." />
      {opened && <ReturnDrawer key={opened.id ?? 'new'} returnId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)}
        onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
