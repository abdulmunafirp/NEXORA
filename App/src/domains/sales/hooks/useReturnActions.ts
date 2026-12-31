import { App, type FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyReturnErrors, toReturnInput, type ReturnForm } from '../components/returns/returnForm';
import type { SalesReturn } from '../models/returnModels';
import { salesReturnService } from '../services/returnService';

/** Create or update the draft from the form values. */
function persist(form: FormInstance<ReturnForm>, current: SalesReturn | null): Promise<SalesReturn> {
  const input = toReturnInput(form.getFieldsValue(true) as ReturnForm);
  return current ? salesReturnService.update(current, input) : salesReturnService.create(input);
}

/**
 * Save draft, Post return (= save + submit: the approval workflow answers and the credit note is numbered and posted then) and Cancel draft
 * of the return drawer. Every outcome reaches `onSaved` so the drawer shows the return as the server has it.
 */
export function useReturnActions(form: FormInstance<ReturnForm>, current: SalesReturn | null, onSaved: (r: SalesReturn) => void) {
  const { run, busy } = useAction();
  const { message } = App.useApp();
  const valid = () => form.validateFields().then(() => true, () => false);
  const onError = (error: unknown) => applyReturnErrors(form, error);
  const save = async () => {
    if (!(await valid())) return;
    const saved = await run(() => persist(form, current), { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const post = async () => {
    if (!(await valid())) return;
    const saved = await run(() => persist(form, current), { onError });
    if (!saved) return;
    const done = await run(() => salesReturnService.post(saved));
    if (done?.status === 'Posted') void message.success(`Credit note ${done.number ?? ''} posted.`);
    if (done?.status === 'Submitted') void message.info('Sent for posting; the credit note is numbered and posted once the approval workflow answers.');
    onSaved(done ?? saved);
  };
  const cancel = async () => {
    if (!current) return;
    const cancelled = await run(() => salesReturnService.cancel(current), { success: 'Draft cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
