import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Switch } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useStockServerTable } from '../../hooks/useStockTables';
import { StockPermissions, type StockDocumentSummary } from '../../models/stockModels';
import { stockDocumentService, stockService } from '../../services/stockService';
import type { StockDocumentConfig } from './documentTypes';
import { documentColumns } from './stockColumns';
import { StockDocumentDrawer } from './StockDocumentDrawer';

type Opened = { readonly id: string | null } | null;

/** Toolbar: New (create permission) and, for transfers, "Incoming only" (dispatched to the user's branches). */
function Toolbar({ config, incoming, onIncoming, onNew }: { readonly config: StockDocumentConfig; readonly incoming: boolean; readonly onIncoming: (v: boolean) => void; readonly onNew: () => void }) {
  const canCreate = usePermissions().has(config.createPermission);
  return (
    <div className="flex items-center gap-3">
      {config.type === 'Transfer' && <span className="flex items-center gap-2"><Switch size="small" checked={incoming} onChange={onIncoming} />Incoming only</span>}
      {canCreate && <Button type="primary" icon={<PlusOutlined />} onClick={onNew}>New {config.noun}</Button>}
    </div>
  );
}

/** The list of one document type with its drawer (StockManagement.md §1.5–§1.11). */
export function StockDocumentsWorkspace({ config }: { readonly config: StockDocumentConfig }) {
  const [incoming, setIncoming] = useState(false);
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const columns = documentColumns(usePermissions().has(StockPermissions.costView));
  const units = useAsyncData((signal) => stockService.units(signal), []);
  const table = useStockServerTable<StockDocumentSummary>({ title: config.title, fileName: `inventory-${config.route.split('/').pop() ?? 'documents'}`, columns,
    load: (q, s) => stockDocumentService.list(config.type, q, incoming, s), exportRows: (q) => stockDocumentService.export(config.type, q), deps: [incoming, version] });
  const toolbar = <Toolbar config={config} incoming={incoming} onIncoming={setIncoming} onNew={() => setOpened({ id: null })} />;
  const body = table.list.state.phase === 'failed' && !table.list.state.data
    ? <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />
    : <DataTable<StockDocumentSummary> rowKey={(d) => d.id} columns={columns} page={table.list.state.data} loading={table.list.state.phase === 'loading'} query={table.query}
        onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(d) => setOpened({ id: d.id })} toolbarExtra={toolbar}
        searchPlaceholder="Search number or reference" scrollX={1000} emptyText={`No ${config.noun}s.`} />;
  return (
    <Card>
      {body}
      {opened && <StockDocumentDrawer config={config} documentId={opened.id} units={units.state.data ?? []} onClose={() => setOpened(null)}
        onChanged={() => setVersion((v) => v + 1)} onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
