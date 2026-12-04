import { App } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import type { Journal } from '../models/journalModels';
import { journalService } from '../services/journalService';
import { toRequest, type JournalEditor } from './useJournalEditor';

type Run = ReturnType<typeof useAction>['run'];

/**
 * Withdraw (back to draft), post and reverse (PostingEngine.md §1.2, §1.4). Post and reverse answer with the posting
 * result, so the journal is read again afterwards; the confirm dialogs are opened through `dialog`.
 */
function useLifecycleActions(journal: Journal | null, adopt: (next: Journal) => Journal, run: Run) {
  const [dialog, setDialog] = useState<'post' | 'reverse' | null>(null);
  const refresh = async (journalId: string) => adopt(await journalService.get(journalId));
  const withdraw = () => void run(async () => (journal ? adopt(await journalService.withdraw(journal)) : undefined), { success: 'Journal withdrawn; it is a draft again.' });
  const post = () => void run(async () => {
    if (!journal) return undefined;
    const result = await journalService.post(journal);
    setDialog(null);
    await refresh(journal.id);
    return result;
  }, { success: 'Journal posted.' });
  const reverse = (reversalDate: string | null, narration: string | null) => void run(async () => {
    if (!journal) return undefined;
    const result = await journalService.reverse(journal, reversalDate, narration);
    setDialog(null);
    await refresh(journal.id);
    return result;
  }, { success: 'Journal reversed; the reversal journal is posted.' });
  return { withdraw, post, reverse, dialog, setDialog };
}

/** Creates the draft or saves the edit of an existing one. */
function saveDraft(editor: JournalEditor, journal: Journal | null) {
  const request = toRequest(editor.header, editor.lines);
  return journal ? journalService.update(journal.id, request, journal.rowVersion) : journalService.create(request);
}

/**
 * Save draft, submit (saving unsaved changes first), withdraw, post, reverse, cancel and copy of the journal in the drawer. Each result replaces
 * the drawer's journal; the list is told to reload. Server warnings (control accounts) are shown after a submit.
 */
export function useJournalActions(editor: JournalEditor, onChanged: () => void, onOpen: (journalId: string) => void, initial: Journal | null) {
  const { message } = App.useApp();
  const { run, busy } = useAction();
  const [journal, setJournal] = useState<Journal | null>(initial);
  const [cancelling, setCancelling] = useState(false);
  const adopt = (next: Journal) => { setJournal(next); editor.reset(next); onChanged(); return next; };
  const persist = async () => adopt(await saveDraft(editor, journal));
  const save = () => void run(persist, { success: 'Draft saved.' });
  const submit = () => void run(async () => {
    const saved = editor.dirty || !journal ? await persist() : journal;
    const result = await journalService.submit(saved);
    adopt(result.journal);
    result.warnings.forEach((w) => void message.warning(`${w.message} (line ${w.lineNumbers.join(', ')})`, 8));
    return result;
  }, { success: 'Journal submitted for approval.' });
  const lifecycle = useLifecycleActions(journal, adopt, run);
  const cancel = (reason: string | null) => void run(async () => {
    if (!journal) return undefined;
    setCancelling(false);
    return adopt(await journalService.cancel(journal, reason));
  }, { success: 'Journal cancelled.' });
  const copy = () => void run(async () => {
    if (!journal) return undefined;
    const created = await journalService.copy(journal.id);
    onChanged();
    onOpen(created.id);
    return created;
  }, { success: 'Copy created as a new draft.' });
  return { journal, busy, save, submit, cancel, copy, cancelling, setCancelling, ...lifecycle };
}
