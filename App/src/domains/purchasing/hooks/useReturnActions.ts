import type { FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyReturnFieldErrors, toReturnInput, type ReturnForm } from '../components/returns/returnInput';
import type { PurchaseReturn } from '../models/returnModels';
import { returnService } from '../services/returnService';

/** The form's own checks first; the server then checks every rule again. */
const formValid = (form: FormInstance<ReturnForm>) => form.validateFields().then(() => true, () => false);

/**
 * Save draft, Post return (= save + post: re-check and submit for approval) and cancel of a draft. Field errors from the server are
 * shown next to the fields; every outcome reaches `onSaved` so the drawer shows the return as the server has it.
 */
export function useReturnActions(form: FormInstance<ReturnForm>, billId: string, current: PurchaseReturn | null, onSaved: (r: PurchaseReturn) => void) {
  const { run, busy } = useAction();
  const persist = () => {
    const input = toReturnInput(billId, form.getFieldsValue(true) as ReturnForm);
    return current ? returnService.update(current, input) : returnService.create(input);
  };
  const onError = (error: unknown) => applyReturnFieldErrors(form, error);
  const save = async () => {
    if (!(await formValid(form))) return;
    const saved = await run(persist, { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const post = async () => {
    if (!(await formValid(form))) return;
    const saved = await run(persist, { onError });
    if (!saved) return;
    const posted = await run(() => returnService.act(saved, 'post'), { success: 'Return sent for approval; it is posted when approved.' });
    onSaved(posted ?? saved);
  };
  const cancel = async () => {
    if (!current) return;
    const cancelled = await run(() => returnService.act(current, 'cancel'), { success: 'Return cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
