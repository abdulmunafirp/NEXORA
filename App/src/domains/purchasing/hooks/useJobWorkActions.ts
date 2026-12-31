import type { FormInstance } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import { applyHeaderErrors } from '../components/jobwork/jobWorkForm';

type Versioned = { readonly id: string; readonly rowVersion: number };

export interface DocumentActionSpec<TDoc extends Versioned> {
  /** Creates or updates the draft from the form. */
  readonly persist: () => Promise<TDoc>;
  readonly act: (current: TDoc, action: string) => Promise<TDoc>;
  /** The state change after saving: confirm (job order) or post (metal document, receipt). */
  readonly finish: 'confirm' | 'post';
  readonly finished: string;
  readonly header: readonly string[];
}

/**
 * Save draft, the finishing action (= save + confirm / post) and cancel of a draft. The form's own checks come first; server field errors
 * are shown next to the header fields; every outcome reaches `onSaved` so the drawer shows the document as the server has it.
 */
export function useJobWorkActions<TForm, TDoc extends Versioned>(
  form: FormInstance<TForm>, current: TDoc | null, spec: DocumentActionSpec<TDoc>, onSaved: (d: TDoc) => void,
) {
  const { run, busy } = useAction();
  const valid = () => form.validateFields().then(() => true, () => false);
  const onError = (error: unknown) => applyHeaderErrors(form, error, spec.header);
  const save = async () => {
    if (!(await valid())) return;
    const saved = await run(spec.persist, { success: 'Draft saved.', onError });
    if (saved) onSaved(saved);
  };
  const finish = async () => {
    if (!(await valid())) return;
    const saved = await run(spec.persist, { onError });
    if (!saved) return;
    const done = await run(() => spec.act(saved, spec.finish), { success: spec.finished });
    onSaved(done ?? saved);
  };
  const cancel = async () => {
    if (!current) return;
    const cancelled = await run(() => spec.act(current, 'cancel'), { success: 'Draft cancelled.' });
    if (cancelled) onSaved(cancelled);
  };
  return { save, finish, cancel, busy };
}

/** A state change of a saved document (complete, retry-stock …) with its success message. */
export function useDocumentAct<TDoc extends Versioned>(act: (current: TDoc, action: string) => Promise<TDoc>, onSaved: (d: TDoc) => void) {
  const { run, busy } = useAction();
  const go = async (current: TDoc, action: string, success: string) => {
    const result = await run(() => act(current, action), { success });
    if (result) onSaved(result);
  };
  return { go, busy };
}
