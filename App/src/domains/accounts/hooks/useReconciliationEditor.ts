import { useMemo, useState } from 'react';
import type { Reconciliation, ReconciliationItemsRequest, StatementLine } from '../models/reconciliationModels';

/** Cleared date per ticked GL row. */
export type TickMap = ReadonlyMap<string, string>;

/** A statement-only line being edited (key for React, amount may still be empty). */
export interface StatementLineDraft {
  readonly key: string;
  readonly date: string;
  readonly description: string;
  readonly amount: number | null;
}

let lineKey = 0;
const nextKey = () => `line-${++lineKey}`;

function initialTicks(data: Reconciliation): TickMap {
  return new Map(data.rows.filter((r) => r.cleared).map((r) => [r.glEntryId, r.clearedDate ?? data.reconciliation.statementDate]));
}

function initialLines(data: Reconciliation): StatementLineDraft[] {
  return data.statementLines.map((l) => ({ key: nextKey(), ...l }));
}

/** Live figures from the local selection (the server recomputes them on save and checks them on complete). */
function useLiveFigures(data: Reconciliation, ticks: TickMap, statementBalance: number) {
  return useMemo(() => {
    const uncleared = data.rows.filter((r) => !ticks.has(r.glEntryId)).reduce((sum, r) => sum + r.debit - r.credit, 0);
    const adjusted = data.bookBalance - uncleared;
    const difference = Math.round((statementBalance - adjusted) * 10000) / 10000;
    return { book: data.bookBalance, uncleared, adjusted, difference };
  }, [data, ticks, statementBalance]);
}

/** Local state of the reconciliation workspace: ticked rows with cleared dates, statement-only lines, statement balance. */
export function useReconciliationEditor(data: Reconciliation) {
  const [ticks, setTicks] = useState<TickMap>(() => initialTicks(data));
  const [lines, setLines] = useState<StatementLineDraft[]>(() => initialLines(data));
  const [statementBalance, setStatementBalance] = useState(data.reconciliation.statementBalance);
  const [dirty, setDirty] = useState(false);
  const figures = useLiveFigures(data, ticks, statementBalance);
  const change = <T,>(setter: (value: T) => void) => (value: T) => { setter(value); setDirty(true); };
  const toggle = (glEntryIds: readonly string[], on: boolean) => change(setTicks)(withTicks(ticks, glEntryIds, on, data));
  const setClearedDate = (glEntryId: string, date: string) => change(setTicks)(new Map(ticks).set(glEntryId, date));
  const toRequest = (rowVersion: number): ReconciliationItemsRequest => ({
    cleared: [...ticks].map(([glEntryId, clearedDate]) => ({ glEntryId, clearedDate })),
    statementLines: lines.filter(isComplete).map(({ date, description, amount }): StatementLine => ({ date, description: description.trim(), amount: amount ?? 0 })),
    statementBalance,
    rowVersion,
  });
  return {
    ticks, lines, statementBalance, figures, dirty, toggle, setClearedDate, toRequest,
    setLines: change(setLines), setStatementBalance: change(setStatementBalance),
    addLine: () => change(setLines)([...lines, { key: nextKey(), date: data.reconciliation.statementDate, description: '', amount: null }]),
    markSaved: () => setDirty(false),
  };
}

/** Ticks or unticks rows; a newly ticked row clears on its posting date (editable). */
function withTicks(ticks: TickMap, glEntryIds: readonly string[], on: boolean, data: Reconciliation): TickMap {
  const next = new Map(ticks);
  for (const glEntryId of glEntryIds) {
    if (!on) next.delete(glEntryId);
    else if (!next.has(glEntryId)) next.set(glEntryId, data.rows.find((r) => r.glEntryId === glEntryId)?.postingDate ?? data.reconciliation.statementDate);
  }
  return next;
}

function isComplete(line: StatementLineDraft): boolean {
  return line.description.trim() !== '' && line.amount !== null && line.amount !== 0;
}
