import { Alert, Button, DatePicker, Descriptions, Form, Input, Modal, Popconfirm, Space, Table, Tag } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { OwnerAttachmentsPanel } from '@/domains/documents/components/AttachmentsPanel';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import {
  INVOICEABLE_STATUSES, JOB_ORDER_COLORS, JOB_ORDER_LABELS, MODE_LABELS, ORDER_LINE_OWNER, RATE_LABELS, STATUS_LABELS, SalesPermissions, TYPE_LABELS, formatMaking, formatMoney,
  formatWeight, type SalesOrder, type SalesOrderLine, type SalesOrderRateLock,
} from '../models/salesModels';
import { InvoicePermissions } from '../models/invoiceModels';
import { salesOrderService } from '../services/salesService';
import { CancelOrderButton } from './CancelOrder';
import { InvoiceDrawer } from './invoices/InvoiceDrawer';
import { printOrder } from './orderPrint';
import { AccountingTag, OrderAdvances } from './OrderAdvances';
import { isoDate, text } from './orderForm';
import { OrderStatusTag } from './OrderParts';

type Saved = (o: SalesOrder) => void;

function OrderFacts({ value: o }: { readonly value: SalesOrder }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><OrderStatusTag status={o.status} /></Descriptions.Item>
      <Descriptions.Item label="Type">{TYPE_LABELS[o.orderType]}{o.rateOption !== 'NotApplicable' && <Tag color="gold" className="ml-2">{RATE_LABELS[o.rateOption]}</Tag>}</Descriptions.Item>
      <Descriptions.Item label="Customer">{o.customerName} ({o.customerCode}){o.customerGstin && <span className="text-ink-muted"> · GSTIN {o.customerGstin}</span>}</Descriptions.Item>
      <Descriptions.Item label="Karigar">{o.karigarName ? `${o.karigarName} (${o.karigarCode ?? ''})` : '—'}</Descriptions.Item>
      <Descriptions.Item label="Booked">{formatAccountingDate(o.bookingDate)}</Descriptions.Item>
      <Descriptions.Item label="Promised delivery">{formatAccountingDate(o.promisedDate)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{o.unitName ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Estimate">{formatMoney(o.estTotal)} <span className="text-ink-muted">(taxable {formatMoney(o.estTaxable)}, GST {formatMoney(o.estTax)})</span></Descriptions.Item>
      <Descriptions.Item label="Advance">{formatMoney(o.advanceHeld)} <span className="text-ink-muted">held (suggested {formatMoney(o.suggestedAdvance)})</span></Descriptions.Item>
      {o.confirmedAt && <Descriptions.Item label="Confirmed">{formatDateTime(o.confirmedAt)} · {userLabel(o.confirmedBy)}</Descriptions.Item>}
      {o.readyAt && <Descriptions.Item label="Ready">{formatDateTime(o.readyAt)} · {userLabel(o.readyBy)}</Descriptions.Item>}
      {o.cancelledAt && <Descriptions.Item label="Cancelled">{formatDateTime(o.cancelledAt)} · {userLabel(o.cancelledBy)}{o.cancelReason ? ` – ${o.cancelReason}` : ''}</Descriptions.Item>}
      {o.note && <Descriptions.Item label="Notes" span={2}>{o.note}</Descriptions.Item>}
    </Descriptions>
  );
}

/** The refund of a cancellation: amount, mode and the account it is paid from. */
const refundText = (o: SalesOrder) =>
  `${formatMoney(o.refundAmount)}${o.refundMode ? ` · ${MODE_LABELS[o.refundMode]} from ${o.refundBankAccountName ?? ''}` : ''}`;

/** The job order in Purchasing (karigar orders) and the cancellation split with its journal. */
function OrderProgress({ value: o }: { readonly value: SalesOrder }) {
  const split = o.refundAmount > 0 || o.forfeitAmount > 0;
  if (o.jobOrderStatus === 'NotRequired' && !split && !o.rejectionReason) return null;
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      {o.jobOrderStatus !== 'NotRequired' && (
        <Descriptions.Item label="Job order" span={2}>
          <Tag color={JOB_ORDER_COLORS[o.jobOrderStatus]}>{JOB_ORDER_LABELS[o.jobOrderStatus]}</Tag>{o.jobOrderNumber}
          {o.jobOrderMessage && <div className="text-ink-muted">{o.jobOrderMessage}</div>}
        </Descriptions.Item>
      )}
      {split && <Descriptions.Item label="Refund">{refundText(o)}</Descriptions.Item>}
      {split && <Descriptions.Item label="Forfeited">{formatMoney(o.forfeitAmount)}</Descriptions.Item>}
      {o.status === 'Cancelled' && split && (
        <Descriptions.Item label="Accounting"><AccountingTag status={o.accountingStatus} journal={o.journalNumber} message={o.accountingMessage} /></Descriptions.Item>
      )}
      {o.rejectionReason && <Descriptions.Item label="Cancellation rejected" span={2}>{o.rejectionReason}</Descriptions.Item>}
    </Descriptions>
  );
}

const LINE_COLUMNS = [
  { key: 'lineNo', title: '#', width: 50, render: (_: unknown, l: SalesOrderLine) => l.lineNo },
  { key: 'item', title: 'Item', render: (_: unknown, l: SalesOrderLine) => <span>{l.tagNo && <Tag>{l.tagNo}</Tag>}{l.description} <span className="text-ink-muted">{l.categoryCode}{l.purityCode ? ` · ${l.purityCode}` : ''}</span></span> },
  { key: 'net', title: 'Est. net / fine', width: 170, render: (_: unknown, l: SalesOrderLine) => (l.estNetWeight === null ? '—' : `${formatWeight(l.estNetWeight)} / ${formatWeight(l.estFineWeight)}`) },
  { key: 'terms', title: 'Making · wastage', width: 190, render: (_: unknown, l: SalesOrderLine) => (l.serviceCharge !== null ? `Service ${formatMoney(l.serviceCharge)}`
    : <span>{formatMaking(l.makingBasis, l.makingValue)} · {l.wastagePercent ?? 0}%{l.pricingOverridden && <Tag color="orange" className="ml-1">Override</Tag>}</span>) },
  { key: 'value', title: 'Est. value', width: 140, render: (_: unknown, l: SalesOrderLine) => formatMoney(l.estLineValue) },
  { key: 'invoiced', title: 'Invoiced', width: 110, render: (_: unknown, l: SalesOrderLine) => (l.invoicedAt ? <Tag color="purple">{formatAccountingDate(l.invoicedAt.slice(0, 10))}</Tag> : '—') },
  { key: 'photos', title: 'Photos', width: 80, render: (_: unknown, l: SalesOrderLine) => l.photoCount },
];

const LOCK_COLUMNS = [
  { key: 'purity', title: 'Karat', render: (_: unknown, l: SalesOrderRateLock) => l.purityCode ?? '—' },
  { key: 'rate', title: 'Locked rate', render: (_: unknown, l: SalesOrderRateLock) => `${formatMoney(l.ratePerGram)}/g` },
  { key: 'weight', title: 'Locked weight', render: (_: unknown, l: SalesOrderRateLock) => `${formatWeight(l.lockedNetWeight)} (est. ${formatWeight(l.estNetWeight)} + ${l.tolerancePercent}%)` },
  { key: 'invoiced', title: 'Invoiced at the lock', render: (_: unknown, l: SalesOrderRateLock) => formatWeight(l.invoicedWeight ?? 0) },
  { key: 'at', title: 'Locked at', render: (_: unknown, l: SalesOrderRateLock) => formatDateTime(l.lockedAt) },
];

/** Promised delivery and notes: the only terms that change after confirmation (audited). */
function RescheduleModal({ value: o, onSaved, onClose }: { readonly value: SalesOrder; readonly onSaved: Saved; readonly onClose: () => void }) {
  const [form] = Form.useForm<{ promisedDate: Dayjs; note: string | null }>();
  const { run, busy } = useAction();
  const submit = async () => {
    const v = await form.validateFields();
    const saved = await run(() => salesOrderService.schedule(o, isoDate(v.promisedDate) ?? o.promisedDate, text(v.note)), { success: 'Delivery date saved.' });
    if (saved) { onSaved(saved); onClose(); }
  };
  return (
    <Modal open title="Change delivery date" okText="Save" onOk={() => void submit()} confirmLoading={busy} onCancel={onClose} destroyOnHidden>
      <Form form={form} layout="vertical" initialValues={{ promisedDate: dayjs(o.promisedDate), note: o.note }}>
        <Form.Item name="promisedDate" label="Promised delivery" rules={[{ required: true, message: 'Enter the date.' }]}><DatePicker className="w-full" /></Form.Item>
        <Form.Item name="note" label="Notes"><Input.TextArea rows={2} maxLength={500} /></Form.Item>
      </Form>
    </Modal>
  );
}

/** Retry job order (sales.order.confirm) after Purchasing could not create it. */
function RetryJobOrder({ value: o, onSaved }: { readonly value: SalesOrder; readonly onSaved: Saved }) {
  const { run, busy } = useAction();
  const retry = async () => { const saved = await run(() => salesOrderService.retryJobOrder(o), { success: 'Job order requested again.' }); if (saved) onSaved(saved); };
  return <Popconfirm title="Ask Purchasing for the job order again?" onConfirm={() => void retry()}><Button loading={busy}>Retry job order</Button></Popconfirm>;
}

/** Change delivery date and Mark ready (sales.order.edit), Retry job order (sales.order.confirm) and Cancel order (sales.order.cancel). */
function OrderActions({ value: o, onSaved }: { readonly value: SalesOrder; readonly onSaved: Saved }) {
  const permissions = usePermissions();
  const [rescheduling, setRescheduling] = useState(false);
  const { run, busy } = useAction();
  if (!['Confirmed', 'InProduction', 'Ready'].includes(o.status)) return null;
  const canEdit = permissions.has(SalesPermissions.edit);
  const ready = async () => { const saved = await run(() => salesOrderService.ready(o), { success: 'Order marked ready.' }); if (saved) onSaved(saved); };
  return (
    <Space wrap>
      {canEdit && <Button onClick={() => setRescheduling(true)}>Change delivery date</Button>}
      {permissions.has(SalesPermissions.confirm) && o.jobOrderStatus === 'Failed' && <RetryJobOrder value={o} onSaved={onSaved} />}
      {permissions.has(SalesPermissions.cancel) && <CancelOrderButton value={o} onSaved={onSaved} />}
      {canEdit && o.status !== 'Ready' && <Popconfirm title="Mark the order ready for delivery?" onConfirm={() => void ready()}><Button type="primary" loading={busy}>Mark ready</Button></Popconfirm>}
      {rescheduling && <RescheduleModal value={o} onSaved={onSaved} onClose={() => setRescheduling(false)} />}
    </Space>
  );
}

/** Design photos of each item; attach / remove with sales.order.edit while the order is open. */
function ItemPhotos({ value: o }: { readonly value: SalesOrder }) {
  const canEdit = usePermissions().has(SalesPermissions.edit) && o.status !== 'Cancelled';
  return (
    <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
      {o.lines.map((l) => (
        <OwnerAttachmentsPanel key={l.id} ownerType={ORDER_LINE_OWNER} ownerId={l.id} title={`Item ${l.lineNo}: ${l.description}`} attachable={canEdit} removable={canEdit} />
      ))}
    </div>
  );
}

/** C9b: Print order (sales.order.print) and Invoice order (sales.invoice.create) for an order in production, ready or partly invoiced. */
function OrderDocuments({ value: o, onSaved }: { readonly value: SalesOrder; readonly onSaved: Saved }) {
  const permissions = usePermissions();
  const [invoice, setInvoice] = useState<{ readonly id: string | null } | null>(null);
  const { run, busy } = useAction();
  const open = o.lines.some((l) => !l.invoicedInvoiceId);
  const canInvoice = permissions.has(InvoicePermissions.create) && INVOICEABLE_STATUSES.includes(o.status) && open;
  const canPrint = permissions.has(SalesPermissions.print) && o.number !== null;
  if (!canInvoice && !canPrint) return null;
  const changed = async () => { const fresh = await run(() => salesOrderService.get(o.id)); if (fresh) onSaved(fresh); };
  return (
    <Space wrap>
      {canPrint && <Button loading={busy} onClick={() => void run(() => salesOrderService.print(o.id).then(printOrder))}>Print order</Button>}
      {canInvoice && <Button type="primary" onClick={() => setInvoice({ id: null })}>Invoice order</Button>}
      {invoice && <InvoiceDrawer invoiceId={invoice.id} order={invoice.id ? null : o} onClose={() => setInvoice(null)} onChanged={() => void changed()}
        onOpen={(id) => setInvoice({ id })} />}
    </Space>
  );
}

/** A cancellation waiting for its Workflow decision. */
function PendingCancel({ value: o }: { readonly value: SalesOrder }) {
  if (o.status !== 'CancelPending') return null;
  const back = o.previousStatus ? STATUS_LABELS[o.previousStatus] : 'its previous status';
  return <Alert type="warning" showIcon message="Cancellation waiting for approval"
    description={`Refund ${formatMoney(o.refundAmount)}, forfeit ${formatMoney(o.forfeitAmount)}. If it is rejected the order returns to ${back}.`} />;
}

/** A confirmed (or read-only) order: facts, job order and cancellation, actions, advances, items, rate locks and design photos. */
export function OrderView({ value: o, onSaved }: { readonly value: SalesOrder; readonly onSaved: Saved }) {
  return (
    <div className="flex flex-col gap-4">
      <PendingCancel value={o} />
      <OrderFacts value={o} />
      <OrderProgress value={o} />
      <OrderActions value={o} onSaved={onSaved} />
      <OrderDocuments value={o} onSaved={onSaved} />
      <OrderAdvances value={o} onSaved={onSaved} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...o.lines]} columns={LINE_COLUMNS} scroll={{ x: 900 }} />
      {o.rateLocks.length > 0 && <Table rowKey="lockId" size="small" pagination={false} dataSource={[...o.rateLocks]} columns={LOCK_COLUMNS} scroll={{ x: 700 }} />}
      <ItemPhotos value={o} />
    </div>
  );
}
