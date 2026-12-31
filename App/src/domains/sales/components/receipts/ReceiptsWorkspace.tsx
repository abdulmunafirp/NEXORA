import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Tabs } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { MoneyKind } from '../../hooks/useMoneyActions';
import { ReceiptPermissions, type CustomerMoneySummary } from '../../models/receiptModels';
import { customerReceiptService, customerRefundService } from '../../services/receiptService';
import { MoneyDrawer } from './MoneyDrawer';
import { RECEIPT_COLUMNS, REFUND_COLUMNS } from './moneyColumns';

/** The server-paged list of one tab; receipts have the audited export (sales.receipt.export). */
function useMoneyTable(kind: MoneyKind, version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const canExport = usePermissions().has(ReceiptPermissions.export);
  const list = useAsyncData((signal) => (kind === 'receipt' ? customerReceiptService.list(query, signal) : customerRefundService.list(query, signal)), [kind, query, version]);
  const exporter = useTableExport({
    title: 'Customer receipts', fileName: 'customer-receipts', columns: RECEIPT_COLUMNS,
    fetchRows: () => customerReceiptService.export(query),
    criteria: describeCriteria(query, RECEIPT_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: kind === 'receipt' && canExport,
  });
  return { query, setQuery, reset, list, exporter: kind === 'receipt' ? exporter : undefined };
}

type Opened = { readonly id: string | null } | null;

/** One tab: the list with its New button and the drawer of the document opened. */
function MoneyTab({ kind }: { readonly kind: MoneyKind }) {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useMoneyTable(kind, version);
  const canCreate = usePermissions().has(kind === 'receipt' ? ReceiptPermissions.create : ReceiptPermissions.refund);
  const label = kind === 'receipt' ? 'New receipt' : 'New refund';
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>{label}</Button> : null;
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <>
      <DataTable<CustomerMoneySummary> rowKey={(r) => r.id} columns={kind === 'receipt' ? RECEIPT_COLUMNS : REFUND_COLUMNS} page={table.list.state.data}
        loading={table.list.state.phase === 'loading'} query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter}
        onRowClick={(r) => setOpened({ id: r.id })} toolbarExtra={toolbar} searchPlaceholder="Search number, customer or reference" scrollX={1300}
        emptyText={kind === 'receipt' ? 'No customer receipts.' : 'No customer refunds.'} />
      {opened && <MoneyDrawer key={opened.id ?? 'new'} kind={kind} id={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)}
        onOpen={(id) => setOpened({ id })} />}
    </>
  );
}

/** Sales → Receipts: customer receipts and refunds of the user's branches (SalesReturnsAndReceipts.md §2 – §3). */
export function ReceiptsWorkspace() {
  return (
    <Card>
      <Tabs destroyOnHidden items={[
        { key: 'receipts', label: 'Receipts', children: <MoneyTab kind="receipt" /> },
        { key: 'refunds', label: 'Refunds', children: <MoneyTab kind="refund" /> },
      ]} />
    </Card>
  );
}
