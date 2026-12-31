import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useBillsTable } from '../hooks/useBillsTable';
import { PurchasingPermissions, type BillSummary } from '../models/purchasingModels';
import { BILL_COLUMNS } from './billColumns';
import { SupplierBillDrawer } from './SupplierBillDrawer';

type Opened = { readonly id: string | null } | null;

/** The bill list with its drawer: New supplier bill (create permission) and a click on a row opens the bill. */
export function SupplierBillsWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = useBillsTable(version);
  const canCreate = usePermissions().has(PurchasingPermissions.create);
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New supplier bill</Button> : null;
  const body = table.list.state.phase === 'failed' && !table.list.state.data
    ? <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />
    : <DataTable<BillSummary> rowKey={(b) => b.id} columns={BILL_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'} query={table.query}
        onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(b) => setOpened({ id: b.id })} toolbarExtra={toolbar}
        searchPlaceholder="Search number, supplier or their bill no." scrollX={1200} emptyText="No supplier bills." />;
  return (
    <Card>
      {body}
      {opened && <SupplierBillDrawer billId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)} onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
