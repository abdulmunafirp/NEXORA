import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { SalesInvoiceSummary } from '../models/invoiceModels';
import type {
  ReturnableInvoice, SalesReturn, SalesReturnInput, SalesReturnPreview, SalesReturnPrint, SalesReturnSummary,
} from '../models/returnModels';

const BASE = '/api/v1/sales';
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
  requestData<SalesReturn>(`${BASE}/returns/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } });

/** Sales returns / GST credit notes (SalesReturnsAndReceipts.md §5): drafts, the server's figures, posting through Workflow, stock retry and the print data. */
export const salesReturnService = {
  list: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<SalesReturnSummary>>(`${BASE}/returns?${sorted(toListParams(query), query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<SalesReturnSummary>>(`${BASE}/returns/export?${sorted(toCriteriaParams(query), query)}`),
  get: (returnId: string, signal?: AbortSignal) => requestData<SalesReturn>(`${BASE}/returns/${id(returnId)}`, withSignal(signal)),
  preview: (invoiceId: string, invoiceLineIds: readonly string[], returnId: string | null, signal?: AbortSignal) =>
    requestData<SalesReturnPreview>(`${BASE}/returns/preview`, { method: 'POST', body: { invoiceId, invoiceLineIds, returnId }, ...withSignal(signal) }),
  create: (input: SalesReturnInput) => requestData<SalesReturn>(`${BASE}/returns`, { method: 'POST', body: input }),
  update: (current: Versioned, input: SalesReturnInput) =>
    requestData<SalesReturn>(`${BASE}/returns/${id(current.id)}`, { method: 'PUT', body: { return: input, rowVersion: current.rowVersion } }),
  post: (current: Versioned) => act(current, 'post'),
  cancel: (current: Versioned) => act(current, 'cancel'),
  retryStock: (current: Versioned) => act(current, 'retry-stock'),
  print: (returnId: string) => requestData<SalesReturnPrint>(`${BASE}/returns/${id(returnId)}/print`),
  returnable: (invoiceId: string, signal?: AbortSignal) => requestData<ReturnableInvoice>(`${BASE}/invoices/${id(invoiceId)}/returnable`, withSignal(signal)),
  /** Posted invoices matching the search, for the invoice picker of a new return (needs sales.invoice.view). */
  findInvoices: (search: string, signal?: AbortSignal) =>
    requestData<PagedResult<SalesInvoiceSummary>>(`${BASE}/invoices?search=${id(search)}&status=Posted&pageSize=20`, withSignal(signal)),
};
