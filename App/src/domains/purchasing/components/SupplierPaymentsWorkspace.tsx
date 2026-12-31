import { PlusOutlined } from '@ant-design/icons';
import { Button, Card } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { DataTable } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { usePaymentsTable } from '../hooks/usePaymentsTable';
import { PaymentPermissions, type PaymentSummary } from '../models/paymentModels';
import { PAYMENT_COLUMNS } from './paymentColumns';
import { SupplierPaymentModal } from './SupplierPaymentModal';

type Opened = { readonly id: string | null } | null;

/** The payment list with its modal: New supplier payment (create permission) and a click on a row opens the payment. */
export function SupplierPaymentsWorkspace() {
  const [opened, setOpened] = useState<Opened>(null);
  const [version, setVersion] = useState(0);
  const table = usePaymentsTable(version);
  const canCreate = usePermissions().has(PaymentPermissions.create);
  const toolbar = canCreate ? <Button type="primary" icon={<PlusOutlined />} onClick={() => setOpened({ id: null })}>New supplier payment</Button> : null;
  const body = table.list.state.phase === 'failed' && !table.list.state.data
    ? <LoadError error={table.list.state.error} onRetry={() => void table.list.reload()} />
    : <DataTable<PaymentSummary> rowKey={(p) => p.id} columns={PAYMENT_COLUMNS} page={table.list.state.data} loading={table.list.state.phase === 'loading'}
        query={table.query} onQueryChange={table.setQuery} onReset={table.reset} exporter={table.exporter} onRowClick={(p) => setOpened({ id: p.id })}
        toolbarExtra={toolbar} searchPlaceholder="Search number, supplier or instrument no." scrollX={1300} emptyText="No supplier payments." />;
  return (
    <Card>
      {body}
      {opened && <SupplierPaymentModal paymentId={opened.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)} onOpen={(id) => setOpened({ id })} />}
    </Card>
  );
}
