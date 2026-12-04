import { useAction } from '@/shared/hooks/useAction';
import type { Reconciliation } from '../models/reconciliationModels';
import { reconciliationService } from '../services/reconciliationService';
import type { useReconciliationEditor } from './useReconciliationEditor';

type Editor = ReturnType<typeof useReconciliationEditor>;

/** Save, complete (saving first when there are unsaved changes), cancel and re-open of one reconciliation. */
export function useReconciliationActions(data: Reconciliation, editor: Editor, onReload: () => void, onCancelled: () => void) {
  const { run, busy } = useAction();
  const summary = data.reconciliation;
  const saveItems = () => reconciliationService.saveItems(summary.id, editor.toRequest(summary.rowVersion));
  const save = () => void run(saveItems, { success: 'Reconciliation saved.' }).then((r) => r && onReload());
  /** Unsaved changes are saved first (a failed save keeps them); after a saved-then-refused completion the screen reloads the saved state. */
  const complete = async () => {
    let target = summary;
    if (editor.dirty) {
      const saved = await run(saveItems);
      if (!saved) return;
      target = saved.reconciliation;
    }
    const done = await run(() => reconciliationService.complete(target), { success: 'Reconciliation completed.' });
    if (done || target !== summary) onReload();
  };
  const cancel = () => void run(() => reconciliationService.cancel(summary), { success: 'Draft reconciliation cancelled.' }).then((r) => r && onCancelled());
  const reopen = (reason: string) => run(() => reconciliationService.reopen(summary, reason), { success: 'Reconciliation re-opened.' }).then((r) => {
    if (r) onReload();
    return r !== undefined;
  });
  return { busy, save, complete, cancel, reopen };
}
