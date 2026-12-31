import { Button, Form, Modal, Table, Tag, Tooltip, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import {
  ACCOUNTING_COLORS, MODE_LABELS, SalesPermissions, formatMoney, type SalesOrder, type SalesOrderAdvance,
} from '../models/salesModels';
import { salesOrderService } from '../services/salesService';
import { AdvanceFields } from './AdvanceFields';
import { printAdvance } from './orderPrint';
import { toAdvance, type AdvanceForm } from './orderForm';

type Saved = (o: SalesOrder) => void;

const OPEN = ['Confirmed', 'InProduction', 'Ready'];

/** Posted (journal number), pending or failed (the Engine's reason on hover). */
export function AccountingTag({ status, journal, message }: { readonly status: SalesOrderAdvance['accountingStatus']; readonly journal: string | null; readonly message: string | null }) {
  const tag = <Tag color={ACCOUNTING_COLORS[status]}>{status === 'Posted' && journal ? journal : status}</Tag>;
  return message ? <Tooltip title={message}>{tag}</Tooltip> : tag;
}

/** C9b: Print receipt (sales.order.print). */
function PrintAdvance({ order, advance }: { readonly order: SalesOrder; readonly advance: SalesOrderAdvance }) {
  const { run, busy } = useAction();
  return <Button size="small" loading={busy} onClick={() => void run(() => salesOrderService.advancePrint(order.id, advance.id).then(printAdvance))}>Print</Button>;
}

const adjustedText = (a: SalesOrderAdvance) => ((a.adjustedAmount ?? 0) > 0 ? ` · adjusted ${formatMoney(a.adjustedAmount ?? 0)}` : '');

const ADVANCE_COLUMNS = [
  { key: 'number', title: 'Receipt', width: 150, render: (_: unknown, a: SalesOrderAdvance) => <b>{a.number}</b> },
  { key: 'date', title: 'Date', width: 110, render: (_: unknown, a: SalesOrderAdvance) => formatAccountingDate(a.advanceDate) },
  { key: 'mode', title: 'Mode · account', render: (_: unknown, a: SalesOrderAdvance) => <span>{MODE_LABELS[a.mode]} · {a.bankAccountName}{a.reference && <span className="text-ink-muted"> · {a.reference}</span>}</span> },
  { key: 'amount', title: 'Amount', width: 200, render: (_: unknown, a: SalesOrderAdvance) => <span className="tabular-nums">{formatMoney(a.amount)}<span className="text-ink-muted">{adjustedText(a)}</span></span> },
  { key: 'accounting', title: 'Accounting', width: 170, render: (_: unknown, a: SalesOrderAdvance) => <AccountingTag status={a.accountingStatus} journal={a.journalNumber} message={a.accountingMessage} /> },
];

/** Receive advance: one receipt (AR/…) into a bank or cash account of the order's branch. */
function ReceiveAdvanceModal({ value: o, onSaved, onClose }: { readonly value: SalesOrder; readonly onSaved: Saved; readonly onClose: () => void }) {
  const [form] = Form.useForm<AdvanceForm>();
  const { run, busy } = useAction();
  const suggested = Math.max(o.suggestedAdvance - o.advanceHeld, 0);
  const submit = async () => {
    const advance = toAdvance(await form.validateFields());
    if (!advance) return;
    const saved = await run(() => salesOrderService.advance(o, advance), { success: 'Advance received.' });
    if (saved) { onSaved(saved); onClose(); }
  };
  return (
    <Modal open width={860} title={`Receive advance for ${o.number ?? o.draftRef}`} okText="Receive" onOk={() => void submit()} confirmLoading={busy} onCancel={onClose} destroyOnHidden>
      <Form form={form} layout="vertical">
        <AdvanceFields form={form} path={[]} unitId={o.unitId} suggested={suggested > 0 ? suggested : null} />
      </Form>
    </Modal>
  );
}

/** Advances of the order (SalesOrders.md §3): held amount, receipts with their journals, and Receive advance (sales.order.advance). */
export function OrderAdvances({ value: o, onSaved }: { readonly value: SalesOrder; readonly onSaved: Saved }) {
  const permissions = usePermissions();
  const canReceive = permissions.has(SalesPermissions.advance) && OPEN.includes(o.status);
  const columns = permissions.has(SalesPermissions.print)
    ? [...ADVANCE_COLUMNS, { key: 'print', title: '', width: 80, render: (_: unknown, a: SalesOrderAdvance) => <PrintAdvance order={o} advance={a} /> }]
    : ADVANCE_COLUMNS;
  const [receiving, setReceiving] = useState(false);
  if (o.advances.length === 0 && !canReceive) return null;
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Typography.Text strong>Advances · held {formatMoney(o.advanceHeld)}</Typography.Text>
        {canReceive && <Button onClick={() => setReceiving(true)}>Receive advance</Button>}
      </div>
      {o.advances.length > 0 && <Table rowKey="id" size="small" pagination={false} dataSource={[...o.advances]} columns={columns} scroll={{ x: 760 }} />}
      {receiving && <ReceiveAdvanceModal value={o} onSaved={onSaved} onClose={() => setReceiving(false)} />}
    </div>
  );
}
