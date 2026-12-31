import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { OldGoldPermissions } from '../../../models/oldGoldModels';
import type { OldGoldReturnSummary } from '../../../models/oldGoldReturnModels';
import { oldGoldReturnService } from '../../../services/oldGoldReturnService';
import { RETURN_COLUMNS } from './returnColumns';
import { ReturnDrawer } from './ReturnDrawer';

/** The server-paged list with the audited export (sales.oldgold.export). */
function useReturnsTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => oldGoldReturnService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Old-gold balance returns', fileName: 'old-gold-returns', columns: RETURN_COLUMNS,
    fetchRows: () => oldGoldReturnService.export(query),
    criteria: describeCriteria(query, RETURN_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(OldGoldPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}

type Opened = { readonly id: string | null } | null;

/** Sales → Old gold → Returns: customers' metal balances returned in cash, by bank or in gold (OldGoldExchange.md §3). */
export function ReturnsWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useReturnsTable(version);
  const canReturn = usePermissions().has(OldGoldPermissions.returnBalance);
  const toolbar = canReturn ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>Return balance</Button> : null;
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <Card>
      <DataTable<OldGoldReturnSummary> rowKey={(r) => r.id} columns={RETURN_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(r) => setOpened({ id: r.id })}
        toolbarExtra={toolbar} searchPlaceholder="Search return or customer" scrollX={1400} emptyText="No balance returns." />
      {opened && <ReturnDrawer key={opened.id ?? 'new'} returnId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)}
        onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
