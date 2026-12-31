import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type { ProjectionStatus, RebuildRun, ReconciliationDifference, ReconciliationRun, RunRequested } from '../models/projectionModels';

const BASE = '/api/v1/reports/projections';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});

export interface ReconciliationRunDetail {
  readonly run: ReconciliationRun;
  readonly differences: PagedResult<ReconciliationDifference>;
}

/** Reporting data status of the active company (Reporting service, through the gateway). */
export const projectionService = {
  status: (signal?: AbortSignal) => requestData<ProjectionStatus>(`${BASE}/status`, withSignal(signal)),
  rebuild: (reason: string) => requestData<RunRequested>(`${BASE}/rebuild`, { method: 'POST', body: { reason } }),
  /** C12a: re-reads every operational record from Sales and Purchasing and removes rows they no longer have (audited). */
  operationalRebuild: (reason: string) => requestData<RunRequested>(`${BASE}/operational-rebuild`, { method: 'POST', body: { reason } }),
  reconcile: () => requestData<RunRequested>(`${BASE}/reconcile`, { method: 'POST', body: {} }),
  rebuildRuns: (pageNumber: number, pageSize: number, signal?: AbortSignal) =>
    requestData<PagedResult<RebuildRun>>(`${BASE}/rebuild-runs?pageNumber=${pageNumber}&pageSize=${pageSize}`, withSignal(signal)),
  reconciliationRuns: (pageNumber: number, pageSize: number, signal?: AbortSignal) =>
    requestData<PagedResult<ReconciliationRun>>(`${BASE}/reconciliation-runs?pageNumber=${pageNumber}&pageSize=${pageSize}`, withSignal(signal)),
  reconciliationRun: (id: string, pageNumber: number, pageSize: number, signal?: AbortSignal) =>
    requestData<ReconciliationRunDetail>(`${BASE}/reconciliation-runs/${encodeURIComponent(id)}?pageNumber=${pageNumber}&pageSize=${pageSize}`, withSignal(signal)),
};
