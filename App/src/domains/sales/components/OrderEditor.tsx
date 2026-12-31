import { PlusOutlined } from '@ant-design/icons';
import { Button, Form, Input, Popconfirm, Typography } from 'antd';
import type { FormInstance } from 'antd';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useOrderActions } from '../hooks/useOrderActions';
import { usePricePreview } from '../hooks/usePricePreview';
import { SalesPermissions, type PricePreviewRequest, type SalesFormOptions, type SalesOrder } from '../models/salesModels';
import { AdvanceFields } from './AdvanceFields';
import { isPriceable, isoDate, toLineInput, type ItemForm, type OrderForm } from './orderForm';
import { OrderHeaderFields } from './OrderHeaderFields';
import { OrderItemCard } from './OrderItemCard';
import { OrderSummary } from './OrderSummary';

interface EditorProps {
  readonly form: FormInstance<OrderForm>;
  readonly options: SalesFormOptions;
  readonly current: SalesOrder | null;
  readonly onSaved: (o: SalesOrder) => void;
  readonly onClose: () => void;
}

/** The preview request of the form: branch, customer, booking date and the items the engine can already value. */
function usePreviewRequest(form: FormInstance<OrderForm>): PricePreviewRequest | null {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const customerId = Form.useWatch('customerId', form) as string | null | undefined;
  const booking = Form.useWatch('bookingDate', form) as Dayjs | null | undefined;
  const lines = ((Form.useWatch('lines', form) as readonly ItemForm[] | undefined) ?? []).map(toLineInput).filter(isPriceable);
  if (!unitId || lines.length === 0) return null;
  return { unitId, customerId: customerId ?? null, date: isoDate(booking), orderId: null, lines };
}

function Items({ form, options, onSaveDraft }: Pick<EditorProps, 'form' | 'options'> & { readonly onSaveDraft: () => void }) {
  return (
    <Form.List name="lines">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-3">
          <Typography.Text strong>Item specifications</Typography.Text>
          {fields.map((f) => <OrderItemCard key={f.key} form={form} options={options} index={f.name} onRemove={() => remove(f.name)} onSaveDraft={onSaveDraft} />)}
          <Button icon={<PlusOutlined />} onClick={() => add({ pieces: 1 })} className="self-start">Add item</Button>
        </div>
      )}
    </Form.List>
  );
}

interface FooterProps {
  readonly current: SalesOrder | null;
  readonly actions: ReturnType<typeof useOrderActions>;
  readonly onClose: () => void;
}

/** Cancel draft with the reason the order keeps (required). */
function CancelDraftButton({ current, actions }: Omit<FooterProps, 'onClose'> & { readonly current: SalesOrder }) {
  const [reason, setReason] = useState('');
  return (
    <Popconfirm title={`Cancel draft ${current.draftRef}?`} okButtonProps={{ disabled: !reason.trim() }} onConfirm={() => void actions.cancel(reason.trim())}
      description={<Input maxLength={300} placeholder="Reason" value={reason} onChange={(e) => setReason(e.target.value)} />}>
      <Button danger loading={actions.busy}>Cancel draft</Button>
    </Popconfirm>
  );
}

function EditorFooter({ current, actions, onClose }: FooterProps) {
  const canConfirm = usePermissions().has(SalesPermissions.confirm);
  return (
    <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-4">
      <Button onClick={onClose}>Close</Button>
      {current && <CancelDraftButton current={current} actions={actions} />}
      <Button onClick={() => void actions.save()} loading={actions.busy}>Save draft</Button>
      {canConfirm && (
        <Popconfirm title="Confirm the order? A rate-fixed order locks today's rate, a stock reservation reserves its pieces, and the items can no longer change." onConfirm={() => void actions.confirm()}>
          <Button type="primary" loading={actions.busy}>Confirm order</Button>
        </Popconfirm>
      )}
    </div>
  );
}

/** The advance taken with the confirmation (sales.order.advance with sales.order.confirm); optional. */
function ConfirmAdvance({ form, suggested }: { readonly form: FormInstance<OrderForm>; readonly suggested: number | null }) {
  const permissions = usePermissions();
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  if (!permissions.has(SalesPermissions.confirm) || !permissions.has(SalesPermissions.advance)) return null;
  return (
    <div className="rounded-lg border border-line p-4">
      <Typography.Text strong>Advance at confirmation</Typography.Text>
      <Typography.Paragraph type="secondary" className="mb-2">Optional. Received when you confirm the order (receipt AR/…, no GST).</Typography.Paragraph>
      <AdvanceFields form={form} path={['advance']} unitId={unitId} suggested={suggested} optional />
    </div>
  );
}

/** The New order drawer's form (client screen): header, item cards, notes, the live estimate, the advance and the draft actions. */
export function OrderEditor({ form, options, current, onSaved, onClose }: EditorProps) {
  const actions = useOrderActions(form, current, onSaved);
  const preview = usePricePreview(usePreviewRequest(form));
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-3">
      <OrderHeaderFields form={form} options={options} current={current} />
      <Items form={form} options={options} onSaveDraft={() => void actions.save()} />
      <Form.Item name="note" label="Notes"><Input.TextArea rows={2} maxLength={500} placeholder="Finish, sizing, customer preferences..." /></Form.Item>
      <OrderSummary state={preview} advancePercent={options.suggestedAdvancePercent} />
      <ConfirmAdvance form={form} suggested={preview.preview?.suggestedAdvance ?? null} />
      <EditorFooter current={current} actions={actions} onClose={onClose} />
    </Form>
  );
}
