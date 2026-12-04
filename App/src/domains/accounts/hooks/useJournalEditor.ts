import dayjs from 'dayjs';
import { useCallback, useMemo, useState } from 'react';
import type { Journal, JournalLineRequest, JournalRequest } from '../models/journalModels';

/** One line as edited in the grid; amounts null while empty. */
export interface LineDraft {
  readonly key: string;
  readonly ledgerAccountId: string | null;
  readonly organizationUnitId: string | null;
  readonly debit: number | null;
  readonly credit: number | null;
  readonly description: string;
  readonly partyId: string | null;
  readonly documentRef: string;
  readonly dueDate: string | null;
}

export interface HeaderDraft {
  readonly journalDate: string;
  readonly organizationUnitId: string | null;
  readonly narration: string;
}

let keySeed = 0;
const newKey = () => `line-${++keySeed}`;
export const emptyLine = (): LineDraft => ({ key: newKey(), ledgerAccountId: null, organizationUnitId: null, debit: null, credit: null, description: '', partyId: null, documentRef: '', dueDate: null });

function fromJournal(journal: Journal | null): { header: HeaderDraft; lines: LineDraft[] } {
  if (!journal) return { header: { journalDate: dayjs().format('YYYY-MM-DD'), organizationUnitId: null, narration: '' }, lines: [emptyLine(), emptyLine()] };
  return {
    header: { journalDate: journal.journalDate, organizationUnitId: journal.organizationUnitId, narration: journal.narration },
    lines: journal.lines.filter((l) => !l.isGenerated).map((l) => ({
      key: newKey(), ledgerAccountId: l.ledgerAccountId, organizationUnitId: l.organizationUnitId === journal.organizationUnitId ? null : l.organizationUnitId,
      debit: l.debit || null, credit: l.credit || null, description: l.description ?? '', partyId: l.partyId, documentRef: l.documentRef ?? '', dueDate: l.dueDate,
    })),
  };
}

/** Lines with an account or an amount, as request lines (untouched empty rows are left out). */
export function toLineRequests(lines: readonly LineDraft[]): JournalLineRequest[] {
  return lines.filter((l) => l.ledgerAccountId || l.debit || l.credit).map((l) => ({
    ledgerAccountId: l.ledgerAccountId ?? '', organizationUnitId: l.organizationUnitId, debit: l.debit ?? 0, credit: l.credit ?? 0, description: l.description.trim() || null,
    partyId: l.partyId, documentRef: l.partyId ? l.documentRef.trim() || null : null, dueDate: l.partyId ? l.dueDate : null,
  }));
}

/** Lines with an account or an amount go to the server; untouched empty rows are left out. */
export function toRequest(header: HeaderDraft, lines: readonly LineDraft[]): JournalRequest {
  return { journalDate: header.journalDate, organizationUnitId: header.organizationUnitId, narration: header.narration, lines: toLineRequests(lines) };
}

function totalsOf(lines: readonly LineDraft[]) {
  const sum = (pick: (l: LineDraft) => number | null) => Math.round(lines.reduce((s, l) => s + (pick(l) ?? 0), 0) * 10000) / 10000;
  const debit = sum((l) => l.debit);
  const credit = sum((l) => l.credit);
  return { debit, credit, difference: Math.round((debit - credit) * 10000) / 10000, count: lines.filter((l) => l.ledgerAccountId).length };
}

/**
 * State of the journal entry grid (JournalManagement.md §1.6): header, lines, totals and the unsaved flag. Typing a
 * debit clears the credit of that line and vice versa.
 */
export function useJournalEditor(journal: Journal | null) {
  const [state, setState] = useState(() => fromJournal(journal));
  const [dirty, setDirty] = useState(false);
  const change = useCallback((next: (s: typeof state) => typeof state) => { setState(next); setDirty(true); }, []);
  const setHeader = useCallback((patch: Partial<HeaderDraft>) => change((s) => ({ ...s, header: { ...s.header, ...patch } })), [change]);
  const setLine = useCallback((key: string, patch: Partial<LineDraft>) => change((s) => ({
    ...s,
    lines: s.lines.map((l) => (l.key !== key ? l : { ...l, ...patch, ...('debit' in patch && patch.debit ? { credit: null } : {}), ...('credit' in patch && patch.credit ? { debit: null } : {}) })),
  })), [change]);
  const addLine = useCallback((): string => { const line = emptyLine(); change((s) => ({ ...s, lines: [...s.lines, line] })); return line.key; }, [change]);
  const removeLine = useCallback((key: string) => change((s) => ({ ...s, lines: s.lines.length > 1 ? s.lines.filter((l) => l.key !== key) : s.lines })), [change]);
  /** Replaces all lines at once (used by the voucher's automatic control-account line). */
  const replaceLines = useCallback((lines: readonly LineDraft[]) => change((s) => ({ ...s, lines: [...lines] })), [change]);
  const reset = useCallback((next: Journal | null) => { setState(fromJournal(next)); setDirty(false); }, []);
  const totals = useMemo(() => totalsOf(state.lines), [state.lines]);
  return { header: state.header, lines: state.lines, totals, dirty, setHeader, setLine, addLine, removeLine, replaceLines, reset };
}

export type JournalEditor = ReturnType<typeof useJournalEditor>;
