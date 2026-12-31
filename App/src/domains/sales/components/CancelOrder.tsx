import { Alert, Button, Form, Input, InputNumber, Modal, Select } from 'antd';
import type { FormInstance } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import { ADVANCE_MODES, MODE_LABELS, formatMoney, type AdvanceMode, type SalesOrder } from '../models/salesModels';
import { salesOrderService } from '../services/salesService';
import { accountOptions, useBranchAccounts } from '../hooks/useBranchAccounts';
import { text } from './orderForm';

type Saved = (o: SalesOrder) => void;

interface CancelForm {
  readonly reason?: string;
  readonly refundAmount?: number | null;
  readonly refundMode?: AdvanceMode | null;
  readonly refundBankAccountId?: string | null;
}

/** Refund (paid back from a bank or cash account) and forfeit (kept as income); together they equal the advance held. */
function SplitFields({ form, value: o }: { readonly form: FormInstance<CancelForm>; readonly value: SalesOrder }) {
  const refund = (Form.useWatch('refundAmount', form) as number | null | undefined) ?? 0;
  const mode = Form.useWatch('refundMode', form) as AdvanceMode | null | undefined;
  const { accounts, loading } = useBranchAccounts(o.unitId);
  const forfeit = Math.round((o.advanceHeld - refund) * 100) / 100;
  return (
    <div className="grid grid-cols-1 gap-x-3 md:grid-cols-2">
      <Form.Item name="refundAmount" label="Refund ₹" rules={[{ required: true, message: 'Enter the refund (0 to forfeit all).' }]}>
        <InputNumber min={0} max={o.advanceHeld} step={1000} precision={2} className="w-full" />
      </Form.Item>
      <Form.Item label="Forfeit ₹" extra="Kept as income: the advance held less the refund.">
        <InputNumber value={forfeit} disabled precision={2} className="w-full" />
      </Form.Item>
      <Form.Item name="refundMode" label="Refund mode" rules={[{ required: refund > 0, message: 'Choose how the refund is paid.' }]}>
        <Select allowClear disabled={refund <= 0} onChange={() => form.setFieldValue('refundBankAccountId', null)}
          options={ADVANCE_MODES.map((m) => ({ value: m, label: MODE_LABELS[m] }))} />
      </Form.Item>
      <Form.Item name="refundBankAccountId" label="Paid from" rules={[{ required: refund > 0, message: 'Choose the account.' }]}>
        <Select loading={loading} disabled={refund <= 0 || !mode} options={accountOptions(accounts, mode)} />
      </Form.Item>
    </div>
  );
}

/** Cancel order (sales.order.cancel): at once without an advance; with one, the split goes to Workflow (no rule: approved at once). */
function CancelOrderModal({ value: o, onSaved, onClose }: { readonly value: SalesOrder; readonly onSaved: Saved; readonly onClose: () => void }) {
  const [form] = Form.useForm<CancelForm>();
  const { run, busy } = useAction();
  const held = o.advanceHeld > 0;
  const submit = async () => {
    const v = await form.validateFields();
    const refund = held ? v.refundAmount ?? 0 : null;
    const input = {
      reason: text(v.reason), refundAmount: refund, forfeitAmount: refund === null ? null : Math.round((o.advanceHeld - refund) * 100) / 100,
      refundMode: refund ? v.refundMode ?? null : null, refundBankAccountId: refund ? v.refundBankAccountId ?? null : null,
    };
    const saved = await run(() => salesOrderService.cancel(o, input), { success: held ? 'Cancellation submitted.' : 'Order cancelled.' });
    if (saved) { onSaved(saved); onClose(); }
  };
  return (
    <Modal open width={720} title={`Cancel ${o.number ?? o.draftRef}`} okText="Cancel order" okButtonProps={{ danger: true }} cancelText="Keep order"
      onOk={() => void submit()} confirmLoading={busy} onCancel={onClose} destroyOnHidden>
      {held && <Alert type="info" showIcon className="mb-3" message={`Advance held ${formatMoney(o.advanceHeld)}: refund and forfeit must add up to it.`}
        description="The cancellation may need approval; the order stays open until it is decided." />}
      <Form form={form} layout="vertical" initialValues={{ refundAmount: held ? o.advanceHeld : null }}>
        <Form.Item name="reason" label="Reason" rules={[{ required: true, whitespace: true, message: 'Enter the reason.' }]}><Input.TextArea rows={2} maxLength={300} /></Form.Item>
        {held && <SplitFields form={form} value={o} />}
      </Form>
    </Modal>
  );
}

/** The Cancel order button and its dialog. */
export function CancelOrderButton({ value, onSaved }: { readonly value: SalesOrder; readonly onSaved: Saved }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <Button danger onClick={() => setOpen(true)}>Cancel order</Button>
      {open && <CancelOrderModal value={value} onSaved={onSaved} onClose={() => setOpen(false)} />}
    </>
  );
}
