import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { SalesPermissions, type SalesOrderSummary } from '../models/salesModels';
import { salesOrderService } from '../services/salesService';
import { ORDER_COLUMNS } from './orderColumns';
import { OrderDrawer } from './OrderDrawer';

/** The server-paged order list with its audited export (sales.order.export); `version` reloads it after a change. */
function useOrdersTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => salesOrderService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Sales orders', fileName: 'sales-orders', columns: ORDER_COLUMNS,
    fetchRows: () => salesOrderService.export(query),
    criteria: describeCriteria(query, ORDER_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(SalesPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}

type Opened = { readonly id: string | null } | null;

/** Sales orders of the user's branches with the New order drawer (SalesOrders.md §5). */
export function OrdersWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useOrdersTable(version);
  const canCreate = usePermissions().has(SalesPermissions.create);
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New order</Button> : null;
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <Card>
      <DataTable<SalesOrderSummary> rowKey={(r) => r.id} columns={ORDER_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(r) => setOpened({ id: r.id })}
        toolbarExtra={toolbar} searchPlaceholder="Search order, customer or karigar" scrollX={1400} emptyText="No sales orders." />
      {opened && <OrderDrawer key={opened.id ?? 'new'} orderId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)}
        onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
