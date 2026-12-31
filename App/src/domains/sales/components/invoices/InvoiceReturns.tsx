import { RollbackOutlined } from '@ant-design/icons';
import { Button, Table } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { SalesInvoice } from '../../models/invoiceModels';
import { ReturnPermissions, type SalesInvoiceReturnRef } from '../../models/returnModels';
import { formatMoney } from '../../models/salesModels';
import { salesInvoiceService } from '../../services/invoiceService';
import { ReturnDrawer } from '../returns/ReturnDrawer';
import { ReturnStatusTag, ReturnStockTag } from '../returns/ReturnParts';

const COLUMNS = [
  { key: 'number', title: 'Credit note', render: (_: unknown, r: SalesInvoiceReturnRef) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'date', title: 'Date', width: 120, render: (_: unknown, r: SalesInvoiceReturnRef) => formatAccountingDate(r.returnDate) },
  { key: 'status', title: 'Status', width: 130, render: (_: unknown, r: SalesInvoiceReturnRef) => <ReturnStatusTag status={r.status} /> },
  { key: 'stock', title: 'Stock', width: 150, render: (_: unknown, r: SalesInvoiceReturnRef) => <ReturnStockTag status={r.stockStatus} document={null} /> },
  { key: 'total', title: 'Total', width: 140, render: (_: unknown, r: SalesInvoiceReturnRef) => formatMoney(r.total) },
];

type Opened = { readonly id: string | null } | null;

/** C10b: the returns of a posted invoice (the invoice itself never changes) and Return… (sales.return.create) once Inventory issued its pieces. */
export function InvoiceReturns({ value: i, onSaved }: { readonly value: SalesInvoice; readonly onSaved: (i: SalesInvoice) => void }) {
  const [opened, setOpened] = useState<Opened>(null);
  const { has } = usePermissions();
  const returns = i.returns ?? [];
  const refresh = () => void salesInvoiceService.get(i.id).then(onSaved, () => undefined);
  if (i.status !== 'Posted' || (!has(ReturnPermissions.view) && returns.length === 0)) return null;
  const canReturn = has(ReturnPermissions.create) && i.stockStatus === 'Issued';
  return (
    <div className="flex flex-col gap-2">
      {canReturn && <Button icon={<RollbackOutlined />} onClick={() => setOpened({ id: null })} className="self-start">Return…</Button>}
      {returns.length > 0 && (
        <Table rowKey="id" size="small" pagination={false} dataSource={[...returns]} columns={COLUMNS}
          onRow={(r) => (has(ReturnPermissions.view) ? { onClick: () => setOpened({ id: r.id }), className: 'cursor-pointer' } : {})} />)}
      {opened && <ReturnDrawer key={opened.id ?? 'new'} returnId={opened.id} invoiceId={opened.id ? null : i.id} onClose={() => setOpened(null)}
        onChanged={refresh} onOpen={(id) => setOpened({ id })} />}
    </div>
  );
}
