import { Alert, Button, Form, Popconfirm, Space } from 'antd';
import type { FormInstance } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useMoneyActions, type MoneyDocument, type MoneyKind } from '../../hooks/useMoneyActions';
import { ReceiptPermissions } from '../../models/receiptModels';
import { formatMoney, type SalesFormOptions } from '../../models/salesModels';
import { MoneyAllocationGrid } from './MoneyAllocationGrid';
import { MoneyHeaderFields } from './MoneyHeaderFields';
import { moneyTotals, type MoneyForm } from './receiptForm';

interface EditorProps {
  readonly kind: MoneyKind;
  readonly form: FormInstance<MoneyForm>;
  readonly options: SalesFormOptions;
  readonly current: MoneyDocument | null;
  readonly onSaved: (d: MoneyDocument) => void;
  readonly onClose: () => void;
}

/** Allocated (with discount), on account / left over and the amount, from the form values (the server checks the same figures). */
function Totals({ form, kind }: { readonly form: FormInstance<MoneyForm>; readonly kind: MoneyKind }) {
  const values = (Form.useWatch([], form) ?? {}) as MoneyForm;
  const t = moneyTotals(values);
  const restLabel = kind === 'receipt' ? 'On account' : 'Not matched';
  return (
    <span className="flex flex-wrap items-center gap-4 tabular-nums">
      <span>Allocated {formatMoney(t.allocated)}{t.discount > 0 && ` (discount ${formatMoney(t.discount)})`}</span>
      {t.rest !== 0 && <span className={t.rest < 0 || kind === 'refund' ? 'text-red-600' : undefined}>{restLabel} {formatMoney(t.rest)}</span>}
      <span className="text-base font-semibold">{kind === 'receipt' ? 'Receiving' : 'Refunding'} {formatMoney(values.amount ?? 0)}</span>
    </span>
  );
}

/** Cancel, Cancel draft, Save draft and Post. */
function Footer({ kind, form, current, onSaved, onClose }: Omit<EditorProps, 'options'>) {
  const { has } = usePermissions();
  const { save, post, cancel, busy } = useMoneyActions(kind, form, current, onSaved);
  const canPost = has(kind === 'receipt' ? ReceiptPermissions.post : ReceiptPermissions.refund);
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-t border-line pt-4">
      <Totals form={form} kind={kind} />
      <Space wrap>
        <Button onClick={onClose}>Close</Button>
        {current && <Popconfirm title={`Cancel draft ${current.draftRef}?`} onConfirm={() => void cancel()}><Button danger loading={busy}>Cancel draft</Button></Popconfirm>}
        <Button onClick={() => void save()} loading={busy}>Save draft</Button>
        {canPost && <Button type="primary" onClick={() => void post()} loading={busy}>{kind === 'receipt' ? 'Post receipt' : 'Post refund'}</Button>}
      </Space>
    </div>
  );
}

/** The New receipt / New refund screen: header, the customer's open items and the totals (SalesReturnsAndReceipts.md §2.1, §3). */
export function MoneyEditor({ kind, form, options, current, onSaved, onClose }: EditorProps) {
  const customer = current ? { id: current.customerId, name: current.customerName, code: current.customerCode } : null;
  const heldDiscount = kind === 'receipt' && current !== null && 'discount' in current && current.discount > 0;
  const showDiscount = usePermissions().has(ReceiptPermissions.discount) || heldDiscount;
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-4">
      {kind === 'refund' && <Alert type="info" showIcon message="A refund pays money back against open advances or credit notes; the amounts refunded must equal the amount." />}
      <MoneyHeaderFields form={form} options={options} customer={customer} kind={kind} />
      <MoneyAllocationGrid form={form} kind={kind} showDiscount={showDiscount} />
      <Footer kind={kind} form={form} current={current} onSaved={onSaved} onClose={onClose} />
    </Form>
  );
}
