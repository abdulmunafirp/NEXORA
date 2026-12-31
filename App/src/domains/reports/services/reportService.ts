import { requestData } from '@/shared/api/httpClient';
import { reportApiPath, type ReportExportAnswer, type ReportExportRequest, type ReportForm, type ReportFormParty, type ReportKey } from '../models/reportModels';

const BASE = '/api/v1/reports';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

/** Report APIs of the Reporting service (through the gateway). Every figure is computed by the server. */
export const reportService = {
  /** Parameter lists of a screen (`report` = report key or `layouts`); the screen's view permission is checked by the server. */
  form: (report: ReportKey | 'layouts', signal?: AbortSignal) => requestData<ReportForm>(`${BASE}/form?report=${encodeURIComponent(report)}`, withSignal(signal)),

  parties: (report: ReportKey, search: string, partyType: string | null, signal?: AbortSignal) => {
    const params = new URLSearchParams({ report, search });
    if (partyType) params.set('partyType', partyType);
    return requestData<readonly ReportFormParty[]>(`${BASE}/form/parties?${params}`, withSignal(signal));
  },

  /** One report answer; `query` holds the API parameters exactly as the URL of the screen keeps them. */
  run: <T>(report: ReportKey, query: URLSearchParams, signal?: AbortSignal) => requestData<T>(`${BASE}/${reportApiPath(report)}?${query}`, withSignal(signal)),

  /** C12b: a karigar's metal entries in a range (the karigar metal report's drawer). */
  karigarEntries: <T>(partyId: string, query: URLSearchParams, signal?: AbortSignal) =>
    requestData<T>(`${BASE}/karigar-metal/${encodeURIComponent(partyId)}/entries?${query}`, withSignal(signal)),

  /** Asked before a CSV / PDF file or the print view is produced: permission, scope and size check, audited (§2.4). */
  exportLog: (report: ReportKey, body: ReportExportRequest) =>
    requestData<ReportExportAnswer>(`${BASE}/${report}/export-log`, { method: 'POST', body }),
};
