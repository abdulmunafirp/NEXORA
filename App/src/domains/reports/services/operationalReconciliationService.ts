import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type { OperationalCheck, OperationalDifference, OperationalRun, OperationalStatus } from '../models/operationalModels';
import type { RunRequested } from '../models/projectionModels';

const BASE = '/api/v1/reports/operational-reconciliation';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

export interface OperationalRunDetail {
  readonly run: OperationalRun;
  readonly differences: PagedResult<OperationalDifference>;
}

/** Operational reconciliation of the active company (Reporting service, through the gateway). */
export const operationalReconciliationService = {
  status: (signal?: AbortSignal) => requestData<OperationalStatus>(`${BASE}/status`, withSignal(signal)),
  start: (from: string | null, to: string | null) => requestData<RunRequested>(`${BASE}/runs`, { method: 'POST', body: { from, to } }),
  runs: (pageNumber: number, pageSize: number, signal?: AbortSignal) =>
    requestData<PagedResult<OperationalRun>>(`${BASE}/runs?pageNumber=${pageNumber}&pageSize=${pageSize}`, withSignal(signal)),
  run: (id: string, check: OperationalCheck | null, pageNumber: number, pageSize: number, signal?: AbortSignal) =>
    requestData<OperationalRunDetail>(
      `${BASE}/runs/${encodeURIComponent(id)}?pageNumber=${pageNumber}&pageSize=${pageSize}${check ? `&check=${check}` : ''}`, withSignal(signal)),
};
