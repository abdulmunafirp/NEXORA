import { useCallback, useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router';
import { AppError } from '@/shared/errors/AppError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { NOT_READY_MAX_TRIES, NOT_READY_RETRY_MS, type ReportKey } from '../models/reportModels';
import { paramsFromSearch, toSearch, type ReportParams } from '../models/reportParams';
import { reportService } from '../services/reportService';

/** Parameter lists of a report screen. */
export function useReportForm(report: ReportKey | 'layouts') {
  return useAsyncData((signal) => reportService.form(report, signal), [report]);
}

/** The applied parameters (URL query, W2) and `apply` to run the report with new ones. */
export function useAppliedParams(keys: readonly string[]) {
  const [search, setSearch] = useSearchParams();
  const query = search.toString();
  // `keys` is a module constant of the screen; the query string identifies the parameters.
  const applied = useMemo(() => paramsFromSearch(new URLSearchParams(query), keys), [query, keys]);
  const apply = useCallback((params: ReportParams) => setSearch(toSearch(params)), [setSearch]);
  return { applied, apply };
}

/** A report that is not ready yet (company loading / upgrade pending) or a dependency that is briefly unavailable. */
export function isNotReady(error: unknown): boolean {
  return error instanceof AppError && error.status === 503;
}

/**
 * One report answer for `query` (null = parameters incomplete, nothing loaded). A 503 is retried every 5 s up to six times
 * (plan §2.1, W4); `tries` tells the viewer how far it got.
 */
export function useReportData<T>(report: ReportKey, query: URLSearchParams | null) {
  const key = query?.toString() ?? null;
  const { state, reload } = useAsyncData<T | null>(
    (signal) => (key === null ? Promise.resolve(null) : reportService.run<T>(report, new URLSearchParams(key), signal)),
    [report, key],
  );
  const [retry, setRetry] = useState({ key, tries: 0 });
  const tries = retry.key === key ? retry.tries : 0;
  const failed = state.phase === 'failed' ? state.error : undefined;
  const waiting = failed !== undefined && isNotReady(failed) && tries < NOT_READY_MAX_TRIES;
  useEffect(() => {
    if (!waiting) return undefined;
    const timer = window.setTimeout(() => { setRetry({ key, tries: tries + 1 }); void reload(); }, NOT_READY_RETRY_MS);
    return () => window.clearTimeout(timer);
  }, [waiting, key, tries, reload]);
  const retryNow = useCallback(() => { setRetry({ key, tries: 0 }); void reload(); }, [key, reload]);
  return { state, reload: retryNow, waiting, tries };
}
