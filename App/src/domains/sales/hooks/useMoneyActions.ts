import { App, type FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyMoneyErrors, toReceiptInput, toRefundInput, type MoneyForm } from '../components/receipts/receiptForm';
import type { CustomerReceipt, CustomerRefund } from '../models/receiptModels';
import { customerReceiptService, customerRefundService } from '../services/receiptService';

export type MoneyKind = 'receipt' | 'refund';
export type MoneyDocument = CustomerReceipt | CustomerRefund;

/** Create or update the draft from the form values. */
function persist(kind: MoneyKind, form: FormInstance<MoneyForm>, current: MoneyDocument | null): Promise<MoneyDocument> {
  const values = form.getFieldsValue(true) as MoneyForm;
  if (kind === 'receipt') {
    const input = toReceiptInput(values);
    return current ? customerReceiptService.update(current, input) : customerReceiptService.create(input);
  }
  const input = toRefundInput(values);
  return current ? customerRefundService.update(current, input) : customerRefundService.create(input);
}

const postOf = (kind: MoneyKind, d: MoneyDocument): Promise<MoneyDocument> => (kind === 'receipt' ? customerReceiptService.post(d) : customerRefundService.post(d));
const cancelOf = (kind: MoneyKind, d: MoneyDocument): Promise<MoneyDocument> => (kind === 'receipt' ? customerReceiptService.cancel(d) : customerRefundService.cancel(d));

/**
 * Save draft, Post (= save + submit: the approval workflow answers and the document is numbered and posted then) and Cancel draft of the
 * receipt and refund drawers. Every outcome reaches `onSaved` so the drawer shows the document as the server has it.
 */
export function useMoneyActions(kind: MoneyKind, form: FormInstance<MoneyForm>, current: MoneyDocument | null, onSaved: (d: MoneyDocument) => void) {
  const { run, busy } = useAction();
  const { message } = App.useApp();
  const valid = () => form.validateFields().then(() => true, () => false);
  const onError = (error: unknown) => applyMoneyErrors(form, error);
  const save = async () => {
    if (!(await valid())) return;
    const saved = await run(() => persist(kind, form, current), { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const post = async () => {
    if (!(await valid())) return;
    const saved = await run(() => persist(kind, form, current), { onError });
    if (!saved) return;
    const done = await run(() => postOf(kind, saved));
    if (done?.status === 'Posted') void message.success(`${kind === 'receipt' ? 'Receipt' : 'Refund'} ${done.number ?? ''} posted.`);
    if (done?.status === 'Submitted') void message.info('Sent for posting; it is numbered and posted once the approval workflow answers.');
    onSaved(done ?? saved);
  };
  const cancel = async () => {
    if (!current) return;
    const cancelled = await run(() => cancelOf(kind, current), { success: 'Draft cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
