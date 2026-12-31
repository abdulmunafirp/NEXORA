import { App, type FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyReturnErrors, toReturnInput, type ReturnForm } from '../components/oldgold/returns/returnForm';
import type { OldGoldReturn } from '../models/oldGoldReturnModels';
import { oldGoldReturnService } from '../services/oldGoldReturnService';

/** Create or update the draft from the form values. */
function persist(form: FormInstance<ReturnForm>, current: OldGoldReturn | null): Promise<OldGoldReturn> {
  const input = toReturnInput(form.getFieldsValue(true) as ReturnForm);
  return current ? oldGoldReturnService.update(current, input) : oldGoldReturnService.create(input);
}

/**
 * Save draft, Post (= save + submit: the approval workflow answers and the return is numbered and posted then) and Cancel draft of the
 * Return balance drawer. Every outcome reaches `onSaved` so the drawer shows the return as the server has it.
 */
export function useOldGoldReturnActions(form: FormInstance<ReturnForm>, current: OldGoldReturn | null, onSaved: (r: OldGoldReturn) => void) {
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
    const done = await run(() => oldGoldReturnService.post(saved));
    if (done?.status === 'Posted') void message.success(`Balance return ${done.number ?? ''} posted.`);
    if (done?.status === 'Submitted') void message.info('Sent for posting; the return is numbered and posted once the approval workflow answers.');
    onSaved(done ?? saved);
  };
  const cancel = async () => {
    if (!current) return;
    const cancelled = await run(() => oldGoldReturnService.cancel(current), { success: 'Draft cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
