import { useCallback, useState } from 'react';
import type { ReportForm, ReportKey } from '../models/reportModels';
import { many, toSearch, type ReportParams } from '../models/reportParams';
import { useAppliedParams, useReportData } from './useReportData';

export interface ReportScreenSpec {
  readonly report: ReportKey;
  /** The API's query names this screen keeps in the URL. */
  readonly keys: readonly string[];
  /** True when every required parameter is present (otherwise nothing is loaded). */
  readonly complete: (params: ReportParams) => boolean;
  /** First parameters when the URL has none (e.g. the period of today). */
  readonly defaults: (form: ReportForm) => ReportParams;
  /** Extra query parameters that are not kept in the URL (e.g. the page of a ledger). */
  readonly extra?: Readonly<Record<string, string>>;
}

/**
 * State of a report screen: the applied parameters (URL), the draft the parameter bar edits, the answer of the applied
 * parameters and Run. Going back in the browser resets the draft to the applied parameters.
 */
export function useReportScreen<T>(spec: ReportScreenSpec, form: ReportForm) {
  const { applied, apply } = useAppliedParams(spec.keys);
  const appliedKey = toSearch(applied).toString();
  const [draft, setDraftState] = useState<{ readonly base: string; readonly params: ReportParams } | null>(null);
  const start = appliedKey === '' ? spec.defaults(form) : applied;
  const params = draft?.base === appliedKey ? draft.params : start;
  const setDraft = useCallback((next: ReportParams) => setDraftState({ base: appliedKey, params: next }), [appliedKey]);
  const ready = spec.complete(applied);
  const query = ready ? toSearch({ ...applied, ...(spec.extra ?? {}) }) : null;
  const data = useReportData<T>(spec.report, query);
  const run = useCallback(() => {
    if (toSearch(params).toString() === appliedKey) void data.reload();
    else apply(params);
  }, [params, appliedKey, apply, data]);
  return { applied, draft: params, setDraft, run, canRun: spec.complete(params), ready, data, unitIds: many(applied, 'unitIds') };
}

export type ReportScreen<T> = ReturnType<typeof useReportScreen<T>>;
