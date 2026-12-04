import { useState } from 'react';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { describeParams } from '../models/reportOptions';
import { LEDGER_EXPORT_PAGE_SIZE, LEDGER_PAGE_SIZE, type ReportForm, type ReportKey, type ReportMeta } from '../models/reportModels';
import { toSearch, type ReportParams } from '../models/reportParams';
import { reportService } from '../services/reportService';
import { useAppliedParams } from './useReportData';
import { useReportExport, type ExportTable } from './useReportExport';
import { useReportScreen, type ReportScreen, type ReportScreenSpec } from './useReportScreen';

/** The page of a paged report; back to page 1 whenever the parameters change. */
function usePage(appliedKey: string) {
  const [state, setState] = useState({ key: appliedKey, page: 1 });
  const page = state.key === appliedKey ? state.page : 1;
  return { page, setPage: (next: number) => setState({ key: appliedKey, page: next }) };
}

/** A paged report screen (registers): the shown page is sent with the applied parameters, not kept in the URL. */
export function usePagedReportScreen<T>(spec: Omit<ReportScreenSpec, 'extra'>, form: ReportForm) {
  const paging = usePage(toSearch(useAppliedParams(spec.keys).applied).toString());
  const screen = useReportScreen<T>({ ...spec, extra: { pageNumber: String(paging.page), pageSize: String(LEDGER_PAGE_SIZE) } }, form);
  return { screen, paging, data: loadedData(screen) };
}

/** The answer of the applied parameters once loaded, else null. */
export function loadedData<T>(screen: ReportScreen<T>): T | null {
  return screen.data.state.phase === 'loaded' ? (screen.data.state.data ?? null) : null;
}

/** Every item of the applied parameters, page by page (the server's line cap already held for the screen). */
export async function allPages<T, I>(report: ReportKey, params: ReportParams, total: number, items: (answer: T) => readonly I[]): Promise<I[]> {
  const result: I[] = [];
  for (let page = 1; (page - 1) * LEDGER_EXPORT_PAGE_SIZE < total; page += 1) {
    const query = toSearch({ ...params, pageNumber: String(page), pageSize: String(LEDGER_EXPORT_PAGE_SIZE) });
    result.push(...items(await reportService.run<T>(report, query)));
  }
  return result;
}

interface ScreenExportOptions<T> {
  readonly form: ReportForm;
  readonly report: ReportKey;
  readonly screen: ReportScreen<T>;
  readonly data: T | null;
  /** Report-specific parameters in words (types, grouping, party …). */
  readonly extras: readonly string[];
  readonly orientation?: 'portrait' | 'landscape';
  readonly build: (data: T) => ExportTable | Promise<ExportTable>;
}

/** Export / print of a register or sub-ledger screen (§2.4): range and branches in words, report extras, data as of. */
export function useScreenExport<T extends { readonly meta: ReportMeta }>({ form, report, screen, data, extras, orientation = 'landscape', build }: ScreenExportOptions<T>) {
  return useReportExport({
    report, params: screen.applied, unitIds: screen.unitIds, companyName: form.company.name, orientation, ready: data !== null,
    criteria: [...describeParams(form, screen.applied, () => ''), ...extras, data ? `Data as of ${formatDateTime(data.meta.dataAsOf)}` : ''].filter((c) => c !== ''),
    build: async () => {
      if (!data) throw new Error('Run the report first.');
      return build(data);
    },
  });
}
