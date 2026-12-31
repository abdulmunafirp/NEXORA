import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { OldGoldPermissions, type OldGoldReceiptSummary } from '../../models/oldGoldModels';
import { oldGoldService } from '../../services/oldGoldService';
import { OLD_GOLD_COLUMNS } from './oldGoldColumns';
import { OldGoldDrawer } from './OldGoldDrawer';

/** The server-paged list with the audited export (sales.oldgold.export). */
function useOldGoldTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => oldGoldService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Old-gold receipts', fileName: 'old-gold-receipts', columns: OLD_GOLD_COLUMNS,
    fetchRows: () => oldGoldService.export(query),
    criteria: describeCriteria(query, OLD_GOLD_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(OldGoldPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}

type Opened = { readonly id: string | null } | null;

/** Sales → Old gold → Receipts: the old gold bought or taken in exchange at the user's branches (OldGoldExchange.md §1). */
export function OldGoldWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useOldGoldTable(version);
  const canCreate = usePermissions().has(OldGoldPermissions.create);
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New receipt</Button> : null;
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <Card>
      <DataTable<OldGoldReceiptSummary> rowKey={(r) => r.id} columns={OLD_GOLD_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(r) => setOpened({ id: r.id })}
        toolbarExtra={toolbar} searchPlaceholder="Search receipt, customer or order" scrollX={1500} emptyText="No old-gold receipts." />
      {opened && <OldGoldDrawer key={opened.id ?? 'new'} receiptId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)}
        onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
