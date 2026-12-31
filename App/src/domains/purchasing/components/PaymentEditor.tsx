import { Alert, Button, Form, Popconfirm, Space, Spin } from 'antd';
import type { FormInstance } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { usePaymentActions } from '../hooks/usePaymentActions';
import { usePaymentSources } from '../hooks/usePaymentModalData';
import { usePaymentPreview, type PaymentPreviewState } from '../hooks/usePaymentPreview';
import { PaymentPermissions, type PaymentFormOptions, type PaymentMode, type SupplierPayment } from '../models/paymentModels';
import { formatMoney } from '../models/purchasingModels';
import { PaymentAllocationGrid } from './PaymentAllocationGrid';
import { PaymentHeaderFields } from './PaymentHeaderFields';
import type { PaymentForm } from './paymentInput';

interface EditorProps {
  readonly form: FormInstance<PaymentForm>;
  readonly payment: SupplierPayment | null;
  readonly options: PaymentFormOptions;
  readonly onSaved: (payment: SupplierPayment) => void;
  readonly onClose: () => void;
}

/** Outstanding, allocated (money + discount), advance and *Paying*, all from the server preview. */
function Totals({ preview }: { readonly preview: PaymentPreviewState }) {
  const p = preview.preview;
  if (!p) return <span className="text-base font-semibold">Paying —{preview.loading && <Spin size="small" />}</span>;
  return (
    <span className="flex flex-wrap items-center gap-4 tabular-nums">
      <span>Outstanding {formatMoney(p.outstandingTotal)}</span>
      <span>Allocated {formatMoney(p.allocatedAmount)}{p.discountAmount > 0 && ` (discount ${formatMoney(p.discountAmount)})`}</span>
      {p.advanceAmount > 0 && <span>Advance {formatMoney(p.advanceAmount)}</span>}
      <span className="text-base font-semibold">Paying {formatMoney(p.paidAmount)}</span>
      {preview.loading && <Spin size="small" />}
    </span>
  );
}

/** Cancel, Save draft and Post payment. */
function Footer({ form, payment, preview, onSaved, onClose }: Pick<EditorProps, 'form' | 'payment' | 'onSaved' | 'onClose'> & { readonly preview: PaymentPreviewState }) {
  const { has } = usePermissions();
  const { save, post, cancel, busy } = usePaymentActions(form, payment, onSaved);
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-t border-line pt-4">
      <Totals preview={preview} />
      <Space wrap>
        <Button onClick={onClose}>Cancel</Button>
        {payment && <Popconfirm title={`Cancel draft ${payment.draftRef}?`} onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel payment</Button></Popconfirm>}
        <Button onClick={() => void save()} loading={busy}>Save draft</Button>
        {has(PaymentPermissions.post) && <Button type="primary" onClick={() => void post()} loading={busy}>Post payment</Button>}
      </Space>
    </div>
  );
}

/** The Supplier payment modal as the client screen: supplier with balance, date, pay from, mode, the open bills grid and totals. */
export function PaymentEditor({ form, payment, options, onSaved, onClose }: EditorProps) {
  const unitId = Form.useWatch<string | null | undefined>('unitId', form) ?? null;
  const partyId = Form.useWatch<string | null | undefined>('partyId', form) ?? null;
  const mode = Form.useWatch<PaymentMode | null | undefined>('mode', form) ?? null;
  const date = Form.useWatch<PaymentForm['paymentDate']>('paymentDate', form);
  const { accounts, openItems } = usePaymentSources(unitId, partyId, date ? date.format('YYYY-MM-DD') : null);
  const preview = usePaymentPreview(form, true);
  const canChangeDiscount = usePermissions().has(PaymentPermissions.discount) && options.canChangeDiscount;
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-4">
      {payment?.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${payment.rejectionReason}`} />}
      <PaymentHeaderFields options={options} payment={payment} unitId={unitId} mode={mode} accounts={accounts.state.data ?? []} openItems={openItems.state.data ?? null} />
      {openItems.state.phase === 'failed' && <Alert type="warning" showIcon message="The open bills could not be loaded from the accounts; try again shortly." />}
      <PaymentAllocationGrid form={form} openItems={openItems.state.data ?? null} preview={preview} canChangeDiscount={canChangeDiscount} />
      {preview.preview && !preview.preview.periodOpen && <Alert type="warning" showIcon message="The accounting period of this date is not open." />}
      {preview.error && <Alert type="warning" showIcon message={preview.error} />}
      <Footer form={form} payment={payment} preview={preview} onSaved={onSaved} onClose={onClose} />
    </Form>
  );
}
