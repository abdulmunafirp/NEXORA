import { App, type FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyOldGoldErrors, toOldGoldInput, type OldGoldForm } from '../components/oldgold/oldGoldForm';
import type { OldGoldReceipt } from '../models/oldGoldModels';
import { oldGoldService } from '../services/oldGoldService';

/** Create or update the draft from the form values. */
function persist(form: FormInstance<OldGoldForm>, current: OldGoldReceipt | null): Promise<OldGoldReceipt> {
  const input = toOldGoldInput(form.getFieldsValue(true) as OldGoldForm);
  return current ? oldGoldService.update(current, input) : oldGoldService.create(input);
}

/**
 * Save draft, Post (= save + submit: the approval workflow answers and the receipt is numbered and posted then) and Cancel draft of the
 * old-gold drawer. Every outcome reaches `onSaved` so the drawer shows the receipt as the server has it.
 */
export function useOldGoldActions(form: FormInstance<OldGoldForm>, current: OldGoldReceipt | null, onSaved: (r: OldGoldReceipt) => void) {
  const { run, busy } = useAction();
  const { message } = App.useApp();
  const valid = () => form.validateFields().then(() => true, () => false);
  const onError = (error: unknown) => applyOldGoldErrors(form, error);
  const save = async () => {
    if (!(await valid())) return;
    const saved = await run(() => persist(form, current), { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const post = async () => {
    if (!(await valid())) return;
    const saved = await run(() => persist(form, current), { onError });
    if (!saved) return;
    const done = await run(() => oldGoldService.post(saved));
    if (done?.status === 'Posted') void message.success(`Old-gold receipt ${done.number ?? ''} posted.`);
    if (done?.status === 'Submitted') void message.info('Sent for posting; the receipt is numbered and posted once the approval workflow answers.');
    onSaved(done ?? saved);
  };
  const cancel = async () => {
    if (!current) return;
    const cancelled = await run(() => oldGoldService.cancel(current), { success: 'Draft cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, post, cancel, busy };
}
