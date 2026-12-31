import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { PurchaseReturn, ReturnableBill, ReturnInput, ReturnPreview, ReturnSummary } from '../models/returnModels';

const RETURNS = '/api/v1/purchasing/returns';
const BILLS = '/api/v1/purchasing/bills';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** The list endpoint sorts with `descending` (true / false) next to `sortBy`. */
function listParams(query: TableQuery): string {
  const params = toListParams(query);
  params.delete('sortDirection');
  if (query.sort) params.set('descending', String(query.sort.direction === 'desc'));
  return params.toString();
}

/** Purchase returns: list, export, detail, drafts, preview, cancel, post, retry stock issue and what a bill can still return (§2.5). */
export const returnService = {
  list: (query: TableQuery, signal?: AbortSignal) => requestData<PagedResult<ReturnSummary>>(`${RETURNS}?${listParams(query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<ReturnSummary>>(`${RETURNS}/export?${toCriteriaParams(query).toString()}`),
  get: (returnId: string, signal?: AbortSignal) => requestData<PurchaseReturn>(`${RETURNS}/${id(returnId)}`, withSignal(signal)),
  returnable: (billId: string, signal?: AbortSignal) => requestData<ReturnableBill>(`${BILLS}/${id(billId)}/returnable`, withSignal(signal)),
  create: (input: ReturnInput) => requestData<PurchaseReturn>(RETURNS, { method: 'POST', body: input }),
  update: (current: PurchaseReturn, input: ReturnInput) =>
    requestData<PurchaseReturn>(`${RETURNS}/${id(current.id)}`, { method: 'PUT', body: { return: input, rowVersion: current.rowVersion } }),
  preview: (input: ReturnInput, signal?: AbortSignal) =>
    requestData<ReturnPreview>(`${RETURNS}/preview`, { method: 'POST', body: input, ...withSignal(signal) }),
  /** cancel (a draft), post (re-check and submit for approval) or retry-stock (a posted return whose stock issue failed). */
  act: (current: PurchaseReturn, action: 'cancel' | 'post' | 'retry-stock') =>
    requestData<PurchaseReturn>(`${RETURNS}/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } }),
};
