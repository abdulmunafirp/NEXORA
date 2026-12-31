import { Button, Empty, Form, InputNumber, Table, Typography, type FormInstance } from 'antd';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { PaymentPreviewState } from '../hooks/usePaymentPreview';
import type { OpenItemOption, PartyOpenItems } from '../models/paymentModels';
import { formatMoney } from '../models/purchasingModels';
import { allocateAll, type PaymentForm } from './paymentInput';

interface GridProps {
  readonly form: FormInstance<PaymentForm>;
  readonly openItems: PartyOpenItems | null;
  readonly preview: PaymentPreviewState;
  readonly canChangeDiscount: boolean;
}

type Column = { readonly key: string; readonly title: string; readonly width?: number; readonly render: (_: unknown, i: OpenItemOption) => React.ReactNode };

/** Bill (our number, their number below), due date, outstanding, early discount (proposal unless changed) and allocate. */
function columns(preview: PaymentPreviewState, canChangeDiscount: boolean): Column[] {
  const line = (ref: string) => preview.preview?.lines.find((l) => l.documentRef === ref);
  return [
    { key: 'bill', title: 'Bill', render: (_, i) => <span><b>{i.documentRef}</b>{i.supplierBillNo && <Typography.Text type="secondary" className="block">{i.supplierBillNo}</Typography.Text>}</span> },
    { key: 'due', title: 'Due', width: 120, render: (_, i) => formatAccountingDate(i.dueDate) },
    { key: 'outstanding', title: 'Outstanding', width: 140, render: (_, i) => <span className="tabular-nums">{formatMoney(i.openAmount)}</span> },
    { key: 'discount', title: 'Early discount', width: 160, render: (_, i) => (canChangeDiscount
      ? <Form.Item name={['lines', i.documentRef, 'discount']} noStyle><InputNumber min={0} max={i.openAmount} step={0.01} precision={2} placeholder={String(line(i.documentRef)?.discountAmount ?? i.proposedDiscount)} /></Form.Item>
      : <span className="tabular-nums">{formatMoney(line(i.documentRef)?.discountAmount ?? 0)}</span>) },
    { key: 'allocate', title: 'Allocate', width: 170, render: (_, i) => (
      <Form.Item name={['lines', i.documentRef, 'amount']} noStyle><InputNumber min={0} max={i.openAmount} step={0.01} precision={2} style={{ width: 150 }} /></Form.Item>) },
  ];
}

/** Advances and credit notes of the supplier (information: applying them to bills is the Engine's manual allocation). */
function AvailableCredit({ items }: { readonly items: readonly OpenItemOption[] }) {
  if (items.length === 0) return null;
  const total = items.reduce((sum, i) => sum + i.openAmount, 0);
  return <Typography.Text type="secondary">Available credit (advances, credit notes): {formatMoney(total)} on {items.length} item(s).</Typography.Text>;
}

/** The supplier's open bills with *Allocate all* (oldest due first until *Paying* is used up). */
export function PaymentAllocationGrid({ form, openItems, preview, canChangeDiscount }: GridProps) {
  if (!openItems) return <Empty description="Choose the supplier to see the open bills." />;
  const fill = () => form.setFieldValue('lines', allocateAll(openItems.payables, form.getFieldValue('paidAmount') as number | null));
  return (
    <div className="flex flex-col gap-2">
      <div className="flex items-center justify-between">
        <Typography.Text strong>Open bills</Typography.Text>
        <Button size="small" onClick={fill} disabled={openItems.payables.length === 0}>Allocate all</Button>
      </div>
      <Table rowKey="id" size="small" pagination={false} dataSource={[...openItems.payables]} columns={columns(preview, canChangeDiscount)} scroll={{ x: 760 }}
        locale={{ emptyText: 'No open bills.' }} />
      <AvailableCredit items={openItems.availableCredit} />
    </div>
  );
}
