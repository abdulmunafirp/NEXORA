import { Card, Descriptions, Drawer, Skeleton, Table } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { OldGoldPermissions, type CustomerMetalBalance } from '../../models/oldGoldModels';
import { formatMoney, formatWeight } from '../../models/salesModels';
import { oldGoldService } from '../../services/oldGoldService';
import { BALANCE_COLUMNS, LEDGER_COLUMNS } from './oldGoldColumns';

/** One balance's ledger rows, newest first. */
function LedgerDrawer({ balance: b, onClose }: { readonly balance: CustomerMetalBalance; readonly onClose: () => void }) {
  const { state, reload } = useAsyncData((signal) => oldGoldService.ledger(b.id, signal), [b.id]);
  const body = () => {
    if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active />;
    return <Table rowKey="id" size="small" pagination={false} dataSource={[...state.data.rows]} columns={LEDGER_COLUMNS} />;
  };
  return (
    <Drawer open title={`Metal ledger · ${b.customerName} (${b.customerCode})`} onClose={onClose} size={useDrawerSize(900)} destroyOnHidden>
      <Descriptions size="small" bordered column={{ xs: 1, md: 3 }} className="mb-4">
        <Descriptions.Item label="Branch">{b.unitName ?? '—'}</Descriptions.Item>
        <Descriptions.Item label="Fine held">{formatWeight(b.fineWeight)} g {b.metalCode}</Descriptions.Item>
        <Descriptions.Item label="Carried value">{b.carriedValue === null ? '—' : formatMoney(b.carriedValue)}</Descriptions.Item>
      </Descriptions>
      {body()}
    </Drawer>
  );
}

/** The balances list with the audited export (sales.oldgold.export). */
function useBalanceTable() {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => oldGoldService.balances(query, signal), [query]);
  const exporter = useTableExport({
    title: 'Customer metal balances', fileName: 'customer-metal-balances', columns: BALANCE_COLUMNS,
    fetchRows: () => oldGoldService.exportBalances(query), criteria: describeCriteria(query, BALANCE_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '', enabled: usePermissions().has(OldGoldPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}

/** Sales → Old gold → Metal balances: fine gold held for customers by branch (OldGoldExchange.md §1.5). */
export function MetalBalances() {
  const [opened, setOpened] = useState<CustomerMetalBalance | null>(null);
  const table = useBalanceTable();
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <Card>
      <DataTable<CustomerMetalBalance> rowKey={(b) => b.id} columns={BALANCE_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={setOpened}
        searchPlaceholder="Search customer name or code" scrollX={1000} emptyText="No metal balances." />
      {opened && <LedgerDrawer balance={opened} onClose={() => setOpened(null)} />}
    </Card>
  );
}
