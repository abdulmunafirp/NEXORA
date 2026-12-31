import type { FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyBillFieldErrors, toBillInput, type BillForm } from '../components/billInput';
import type { SupplierBill } from '../models/purchasingModels';
import { billService } from '../services/purchasingService';

/** The form's own checks first; the server then checks every rule again. */
const formValid = (form: FormInstance<BillForm>) => form.validateFields().then(() => true, () => false);

/**
 * Save draft, Post bill (= save + post: re-check and submit for approval) and cancel of a draft. Field errors from the server
 * are shown next to the fields; every outcome reaches `onSaved` so the drawer shows the bill as the server has it.
 */
export function useBillActions(form: FormInstance<BillForm>, bill: SupplierBill | null, onSaved: (bill: SupplierBill) => void) {
  const { run, busy } = useAction();
  const persist = () => {
    const input = toBillInput(form.getFieldsValue(true) as BillForm);
    return bill ? billService.update(bill, input) : billService.create(input);
  };
  const onError = (error: unknown) => applyBillFieldErrors(form, error);
  const save = async () => {
    if (!(await formValid(form))) return;
    const saved = await run(persist, { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const post = async () => {
    if (!(await formValid(form))) return;
    const saved = await run(persist, { onError });
    if (!saved) return;
    // The saved draft is shown even when posting is refused (e.g. the scanned bill is missing), so its row version stays current.
    const posted = await run(() => billService.act(saved, 'post'), { success: 'Bill sent for approval; it is posted when approved.' });
    onSaved(posted ?? saved);
  };
  const cancel = async () => {
    if (!bill) return;
    const cancelled = await run(() => billService.act(bill, 'cancel'), { success: 'Bill cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
