import { useAction } from '@/shared/hooks/useAction';
import type { Journal } from '../models/journalModels';
import type { OpeningBalances, OpeningRequest } from '../models/openingModels';
import { journalService } from '../services/journalService';
import { openingService } from '../services/openingService';
import { toLineRequests, type JournalEditor } from './useJournalEditor';

function toRequest(editor: JournalEditor, journal: Journal | null): OpeningRequest {
  return { organizationUnitId: editor.header.organizationUnitId, narration: editor.header.narration, lines: toLineRequests(editor.lines), rowVersion: journal?.rowVersion ?? null };
}

/** Save draft, finalise and submit (saving first when there are unsaved changes), post and reverse of the opening journal. */
export function useOpeningActions(opening: OpeningBalances, editor: JournalEditor, onChanged: () => void) {
  const { run, busy } = useAction();
  const journal = opening.journal;
  const save = () => void run(() => openingService.save(toRequest(editor, journal)), { success: 'Opening balances saved.' }).then((r) => r && onChanged());
  const finalise = async () => {
    let rowVersion = journal?.rowVersion ?? null;
    if (editor.dirty || !journal) {
      const saved = await run(() => openingService.save(toRequest(editor, journal)));
      if (!saved?.journal) return;
      rowVersion = saved.journal.rowVersion;
    }
    const done = await run(() => openingService.finalise(rowVersion ?? 0), { success: 'Opening balances finalised and submitted for approval.' });
    if (done || editor.dirty) onChanged();
  };
  const post = () => journal && void run(() => journalService.post(journal), { success: 'Opening balances posted.' }).then((r) => r && onChanged());
  const reverse = () => journal && void run(() => journalService.reverse(journal, null, null), { success: 'Opening journal reversed; you can enter new opening balances.' }).then((r) => r && onChanged());
  return { busy, save, finalise, post, reverse };
}
