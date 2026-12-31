import type { FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyHeaderErrors, toAdvance, toInput, type OrderForm } from '../components/orderForm';
import type { SalesOrder } from '../models/salesModels';
import { salesOrderService } from '../services/salesService';

/**
 * Save draft, Confirm order (= save + confirm, with the advance when an amount is entered) and Cancel draft of the New order drawer. The form's own checks come first; server field
 * errors are shown next to the header fields; every outcome reaches `onSaved` so the drawer shows the order as the server has it.
 */
export function useOrderActions(form: FormInstance<OrderForm>, current: SalesOrder | null, onSaved: (o: SalesOrder) => void) {
  const { run, busy } = useAction();
  const valid = () => form.validateFields().then(() => true, () => false);
  const onError = (error: unknown) => applyHeaderErrors(form, error);
  const persist = () => {
    const input = toInput(form.getFieldsValue(true) as OrderForm);
    return current ? salesOrderService.update(current, input) : salesOrderService.create(input);
  };
  const save = async () => {
    if (!(await valid())) return;
    const saved = await run(persist, { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const confirm = async () => {
    if (!(await valid())) return;
    const saved = await run(persist, { onError });
    if (!saved) return;
    const advance = toAdvance((form.getFieldsValue(true) as OrderForm).advance);
    const done = await run(() => salesOrderService.confirm(saved, advance), { success: advance ? 'Order confirmed and advance received.' : 'Order confirmed.' });
    onSaved(done ?? saved);
  };
  const cancel = async (reason: string) => {
    if (!current) return;
    const cancelled = await run(() => salesOrderService.cancel(current, { reason, refundAmount: null, forfeitAmount: null, refundMode: null, refundBankAccountId: null }), { success: 'Draft cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, confirm, cancel, busy };
}
