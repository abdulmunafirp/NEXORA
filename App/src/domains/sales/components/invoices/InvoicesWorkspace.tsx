import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { InvoicePermissions, type SalesInvoiceSummary } from '../../models/invoiceModels';
import { salesInvoiceService } from '../../services/invoiceService';
import { INVOICE_COLUMNS } from './invoiceColumns';
import { InvoiceDrawer } from './InvoiceDrawer';

/** The server-paged invoice list with its audited export (sales.invoice.export); `version` reloads it after a change. */
function useInvoicesTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => salesInvoiceService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Sales invoices', fileName: 'sales-invoices', columns: INVOICE_COLUMNS,
    fetchRows: () => salesInvoiceService.export(query),
    criteria: describeCriteria(query, INVOICE_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(InvoicePermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}

type Opened = { readonly id: string | null } | null;

/** Sales invoices of the user's branches with the New sale invoice drawer (SalesInvoices.md §5). */
export function InvoicesWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useInvoicesTable(version);
  const canCreate = usePermissions().has(InvoicePermissions.create);
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New sale invoice</Button> : null;
  if (table.list.state.phase === 'failed' && !table.list.state.data) return <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />;
  return (
    <Card>
      <DataTable<SalesInvoiceSummary> rowKey={(r) => r.id} columns={INVOICE_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(r) => setOpened({ id: r.id })}
        toolbarExtra={toolbar} searchPlaceholder="Search invoice, customer or tag" scrollX={1500} emptyText="No sales invoices." />
      {opened && <InvoiceDrawer key={opened.id ?? 'new'} invoiceId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)}
        onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
