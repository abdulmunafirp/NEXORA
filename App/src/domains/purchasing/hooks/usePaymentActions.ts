import type { FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyPaymentFieldErrors, toPaymentInput, type PaymentForm } from '../components/paymentInput';
import type { SupplierPayment } from '../models/paymentModels';
import { paymentService } from '../services/paymentService';

/** The form's own checks first; the server then checks every rule again. */
const formValid = (form: FormInstance<PaymentForm>) => form.validateFields().then(() => true, () => false);

/**
 * Save draft, Post payment (= save + post: re-check and submit for approval) and cancel of a draft. Field errors from the server are
 * shown next to the fields; every outcome reaches `onSaved` so the modal shows the payment as the server has it.
 */
export function usePaymentActions(form: FormInstance<PaymentForm>, payment: SupplierPayment | null, onSaved: (payment: SupplierPayment) => void) {
  const { run, busy } = useAction();
  const persist = () => {
    const input = toPaymentInput(form.getFieldsValue(true) as PaymentForm);
    return payment ? paymentService.update(payment, input) : paymentService.create(input);
  };
  const onError = (error: unknown) => applyPaymentFieldErrors(form, error);
  const save = async () => {
    if (!(await formValid(form))) return;
    const saved = await run(persist, { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const post = async () => {
    if (!(await formValid(form))) return;
    const saved = await run(persist, { onError });
    if (!saved) return;
    // The saved draft is shown even when posting is refused (e.g. the cash limit), so its row version stays current.
    const posted = await run(() => paymentService.act(saved, 'post'), { success: 'Payment sent for approval; it is posted when approved.' });
    onSaved(posted ?? saved);
  };
  const cancel = async () => {
    if (!payment) return;
    const cancelled = await run(() => paymentService.act(payment, 'cancel'), { success: 'Payment cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
