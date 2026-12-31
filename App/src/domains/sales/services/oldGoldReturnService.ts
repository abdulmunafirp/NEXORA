import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  OldGoldReturn, OldGoldReturnFormOptions, OldGoldReturnInput, OldGoldReturnPreview, OldGoldReturnPrint, OldGoldReturnSummary,
} from '../models/oldGoldReturnModels';

const BASE = '/api/v1/sales/old-gold/returns';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** The list endpoints sort with `descending` (true / false) next to `sortBy`. */
function sorted(params: URLSearchParams, query: TableQuery): string {
  params.delete('sortDirection');
  if (query.sort) params.set('descending', String(query.sort.direction === 'desc'));
  return params.toString();
}

type Versioned = { readonly id: string; readonly rowVersion: number };

const act = (current: Versioned, action: string) =>
  requestData<OldGoldReturn>(`${BASE}/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } });

/** The drawer's options: the customer's balances, the branch's accounts and (metal given) its lots that may be given back. */
function formUrl(unitId: string, customerId: string, metalId: string | null): string {
  return `${BASE}/form?unitId=${id(unitId)}&customerId=${id(customerId)}${metalId ? `&metalId=${id(metalId)}` : ''}`;
}

/** Old-gold balance returns (OldGoldExchange.md §3): drafts, the server's figures, posting through Workflow, stock retry and the voucher. */
export const oldGoldReturnService = {
  list: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<OldGoldReturnSummary>>(`${BASE}?${sorted(toListParams(query), query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<OldGoldReturnSummary>>(`${BASE}/export?${sorted(toCriteriaParams(query), query)}`),
  get: (returnId: string, signal?: AbortSignal) => requestData<OldGoldReturn>(`${BASE}/${id(returnId)}`, withSignal(signal)),
  form: (unitId: string, customerId: string, metalId: string | null, signal?: AbortSignal) =>
    requestData<OldGoldReturnFormOptions>(formUrl(unitId, customerId, metalId), withSignal(signal)),
  preview: (input: OldGoldReturnInput, returnId: string | null, signal?: AbortSignal) =>
    requestData<OldGoldReturnPreview>(`${BASE}/preview`, { method: 'POST', body: { return: input, returnId }, ...withSignal(signal) }),
  create: (input: OldGoldReturnInput) => requestData<OldGoldReturn>(BASE, { method: 'POST', body: input }),
  update: (current: Versioned, input: OldGoldReturnInput) =>
    requestData<OldGoldReturn>(`${BASE}/${id(current.id)}`, { method: 'PUT', body: { return: input, rowVersion: current.rowVersion } }),
  post: (current: Versioned) => act(current, 'post'),
  cancel: (current: Versioned) => act(current, 'cancel'),
  retryStock: (current: Versioned) => act(current, 'retry-stock'),
  print: (returnId: string) => requestData<OldGoldReturnPrint>(`${BASE}/${id(returnId)}/print`),
};
