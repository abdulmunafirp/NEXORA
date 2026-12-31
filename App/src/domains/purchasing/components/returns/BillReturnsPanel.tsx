import { Button, Table, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { formatMoney, formatWeight, isStockKind, type SupplierBill } from '../../models/purchasingModels';
import { ReturnPermissions, type BillReturn, type ReturnableLine } from '../../models/returnModels';
import { returnService } from '../../services/returnService';
import { BillStatusTag } from '../BillStatusTag';
import { PurchaseReturnDrawer } from './PurchaseReturnDrawer';

const remaining = (l: ReturnableLine) => `${l.lineNo}: ${isStockKind(l.lineKind) ? `${formatWeight(l.remainingGrossWeight)} · ` : ''}${formatMoney(l.remainingAmount)}`;

const RETURN_COLUMNS = [
  { key: 'number', title: 'Debit note', render: (_: unknown, r: BillReturn) => r.number ?? r.draftRef },
  { key: 'date', title: 'Date', width: 120, render: (_: unknown, r: BillReturn) => formatAccountingDate(r.returnDate) },
  { key: 'total', title: 'Total', width: 130, render: (_: unknown, r: BillReturn) => formatMoney(r.totalAmount) },
  { key: 'status', title: 'Status', width: 120, render: (_: unknown, r: BillReturn) => <BillStatusTag status={r.status} /> },
  { key: 'stock', title: 'Stock', width: 120, render: (_: unknown, r: BillReturn) => <BillStatusTag status={r.stockStatus} /> },
];

/** The bill's returns and what each line can still return (purchasing.return.view); *Return…* opens a new return (purchasing.return.create). */
export function BillReturnsPanel({ bill }: { readonly bill: SupplierBill }) {
  const { has } = usePermissions();
  const [opened, setOpened] = useState<{ readonly id: string | null } | null>(null);
  const [version, setVersion] = useState(0);
  const data = useAsyncData((signal) => returnService.returnable(bill.id, signal), [bill.id, version]);
  const value = data.state.data;
  if (!value) return null;
  const canReturn = has(ReturnPermissions.create) && value.lines.some((l) => l.remainingAmount > 0);
  return (
    <div className="flex flex-col gap-2">
      <div className="flex items-center justify-between">
        <Typography.Text strong>Returns (debit notes)</Typography.Text>
        {canReturn && <Button onClick={() => setOpened({ id: null })}>Return…</Button>}
      </div>
      <Typography.Text type="secondary">Can still return per line – {value.lines.map(remaining).join('; ')}</Typography.Text>
      {value.returns.length > 0 && <Table rowKey="id" size="small" pagination={false} dataSource={[...value.returns]} columns={RETURN_COLUMNS} onRow={(r) => ({ onClick: () => setOpened({ id: r.id }) })} />}
      {opened && <PurchaseReturnDrawer returnId={opened.id} billId={bill.id} onClose={() => setOpened(null)} onChanged={() => setVersion((v) => v + 1)} onOpen={(id) => setOpened({ id })} />}
    </div>
  );
}
