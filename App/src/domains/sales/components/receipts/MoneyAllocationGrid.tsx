import { Alert, Button, Empty, Form, InputNumber, Table, Tag, Typography } from 'antd';
import type { FormInstance } from 'antd';
import type { ReactNode } from 'react';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { OPEN_ITEM_KIND_LABELS, type CustomerOpenItem } from '../../models/receiptModels';
import { formatMoney } from '../../models/salesModels';
import { customerMoneyFormService } from '../../services/receiptService';
import { allocateOldestFirst, type MoneyForm } from './receiptForm';

interface GridProps {
  readonly form: FormInstance<MoneyForm>;
  readonly kind: 'receipt' | 'refund';
  /** Receipts: the discount column (sales.receipt.discount, or a draft that already holds a discount). */
  readonly showDiscount: boolean;
}

type Column = { readonly key: string; readonly title: string; readonly width?: number; readonly render: (_: unknown, i: CustomerOpenItem) => ReactNode };

const refText = (i: CustomerOpenItem) => (
  <span><b>{i.documentRef}</b> <Tag>{OPEN_ITEM_KIND_LABELS[i.kind] ?? i.kind}</Tag>
    {i.orderNumber && <Typography.Text type="secondary" className="block">Order {i.orderNumber}</Typography.Text>}</span>);

const dueText = (i: CustomerOpenItem) => (
  <span>{formatAccountingDate(i.dueDate ?? i.documentDate)}{(i.overdueDays ?? 0) > 0 && <Tag color="red" className="ml-1">{i.overdueDays} d overdue</Tag>}</span>);

/** Document (kind, the order of an AR advance), due date, outstanding, discount (receipts) and allocate. */
function columns(kind: GridProps['kind'], showDiscount: boolean): Column[] {
  const amount = (i: CustomerOpenItem) => (
    <Form.Item name={['allocations', i.id, 'amount']} noStyle><InputNumber min={0} max={i.openAmount} step={0.01} precision={2} style={{ width: 150 }} /></Form.Item>);
  const discount = (i: CustomerOpenItem) => (
    <Form.Item name={['allocations', i.id, 'discount']} noStyle><InputNumber min={0} max={i.openAmount} step={0.01} precision={2} style={{ width: 120 }} /></Form.Item>);
  return [
    { key: 'ref', title: kind === 'receipt' ? 'Invoice' : 'Advance / credit', render: (_, i) => refText(i) },
    { key: 'due', title: kind === 'receipt' ? 'Due' : 'Date', width: 170, render: (_, i) => dueText(i) },
    { key: 'open', title: 'Outstanding', width: 140, render: (_, i) => <span className="tabular-nums">{formatMoney(i.openAmount)}</span> },
    ...(kind === 'receipt' && showDiscount ? [{ key: 'discount', title: 'Discount', width: 140, render: (_: unknown, i: CustomerOpenItem) => discount(i) }] : []),
    { key: 'allocate', title: kind === 'receipt' ? 'Allocate' : 'Refund', width: 170, render: (_, i) => amount(i) },
  ];
}

/** The customer's open items in the Accounting Engine for the chosen branch (receipts: invoices; refunds: advances and credit notes). */
function useOpenItems(form: FormInstance<MoneyForm>, kind: GridProps['kind']) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const customerId = Form.useWatch('customerId', form) as string | null | undefined;
  const load = kind === 'receipt' ? customerMoneyFormService.openDebits : customerMoneyFormService.openCredits;
  const { state, reload } = useAsyncData((signal) => (unitId && customerId ? load(customerId, unitId, signal) : Promise.resolve(null)), [unitId, customerId, kind]);
  return { items: state.data ?? null, failed: state.phase === 'failed', loading: state.phase === 'loading', reload };
}

/** The open items grid with *Allocate all* (oldest due first until the amount is used up). */
export function MoneyAllocationGrid({ form, kind, showDiscount }: GridProps) {
  const { items, failed, loading, reload } = useOpenItems(form, kind);
  if (failed) return <Alert type="warning" showIcon message="The open items could not be loaded from the accounts; try again shortly." action={<Button size="small" onClick={() => void reload()}>Retry</Button>} />;
  if (!items && !loading) return <Empty description="Choose the branch and the customer to see the open items." />;
  const fill = () => form.setFieldValue('allocations', allocateOldestFirst(items ?? [], form.getFieldValue('amount') as number | null, form.getFieldValue('allocations') as MoneyForm['allocations']));
  return (
    <div className="flex flex-col gap-2">
      <div className="flex items-center justify-between">
        <Typography.Text strong>{kind === 'receipt' ? 'Open invoices' : 'Open advances and credit notes'}</Typography.Text>
        <Button size="small" onClick={fill} disabled={(items ?? []).length === 0}>Allocate all</Button>
      </div>
      <Table rowKey="id" size="small" pagination={false} loading={loading} dataSource={[...(items ?? [])]} columns={columns(kind, showDiscount)} scroll={{ x: 760 }}
        locale={{ emptyText: kind === 'receipt' ? 'No open invoices; the whole receipt stays on account.' : 'Nothing to refund.' }} />
    </div>
  );
}
