import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  PricePreview, PricePreviewRequest, SalesAdvanceInput, SalesBankAccount, SalesCancelInput, SalesFormOptions, SalesOrder, SalesOrderInput, SalesOrderSummary,
  SalesPartyOption, SalesPiece, SalesRate,
} from '../models/salesModels';
import type { SalesAdvancePrint, SalesOrderPrint } from '../models/invoiceModels';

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

const post = (current: Versioned, action: string, body: object = {}) =>
  requestData<SalesOrder>(`${BASE}/orders/${id(current.id)}/${action}`, { method: 'POST', body: { ...body, rowVersion: current.rowVersion } });

/** Sales orders (SalesOrders.md §5): drafts, confirmation (with an advance), advances, schedule, ready, cancellation and job order retry. */
export const salesOrderService = {
  list: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<SalesOrderSummary>>(`${BASE}/orders?${sorted(toListParams(query), query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<SalesOrderSummary>>(`${BASE}/orders/export?${sorted(toCriteriaParams(query), query)}`),
  get: (orderId: string, signal?: AbortSignal) => requestData<SalesOrder>(`${BASE}/orders/${id(orderId)}`, withSignal(signal)),
  create: (input: SalesOrderInput) => requestData<SalesOrder>(`${BASE}/orders`, { method: 'POST', body: input }),
  update: (current: Versioned, input: SalesOrderInput) =>
    requestData<SalesOrder>(`${BASE}/orders/${id(current.id)}`, { method: 'PUT', body: { order: input, rowVersion: current.rowVersion } }),
  confirm: (current: Versioned, advance: SalesAdvanceInput | null = null) => post(current, 'confirm', { advance }),
  advance: (current: Versioned, advance: SalesAdvanceInput) => post(current, 'advance', advance),
  retryJobOrder: (current: Versioned) => post(current, 'retry-job-order'),
  ready: (current: Versioned) => post(current, 'ready'),
  cancel: (current: Versioned, input: SalesCancelInput) => post(current, 'cancel', input),
  schedule: (current: Versioned, promisedDate: string, note: string | null) =>
    requestData<SalesOrder>(`${BASE}/orders/${id(current.id)}/schedule`, { method: 'PUT', body: { promisedDate, note, rowVersion: current.rowVersion } }),
  /** C9b (sales.order.print): the data of the order and advance receipt PDFs. */
  print: (orderId: string) => requestData<SalesOrderPrint>(`${BASE}/orders/${id(orderId)}/print`),
  advancePrint: (orderId: string, advanceId: string) =>
    requestData<SalesAdvancePrint>(`${BASE}/orders/${id(orderId)}/advances/${id(advanceId)}/print`),
};

/** The price engine: the estimate of lines at today's (or an order's locked) rates with output GST; nothing is stored. */
export const pricingService = {
  preview: (request: PricePreviewRequest, signal?: AbortSignal) =>
    requestData<PricePreview>(`${BASE}/price/preview`, { method: 'POST', body: request, ...withSignal(signal) }),
};

const search = (path: string) => (text: string, unitId: string | null, signal?: AbortSignal) => {
  const params = new URLSearchParams({ take: '20' });
  if (text.trim()) params.set('query', text.trim());
  if (unitId) params.set('unitId', unitId);
  return requestData<SalesPartyOption[]>(`${BASE}/form/${path}?${params.toString()}`, withSignal(signal));
};

/** Options of the New order drawer. */
export const salesFormService = {
  options: (signal?: AbortSignal) => requestData<SalesFormOptions>(`${BASE}/form/options`, withSignal(signal)),
  customers: search('customers'),
  karigars: search('karigars'),
  rates: (date: string | null, signal?: AbortSignal) =>
    requestData<SalesRate[]>(`${BASE}/form/rates${date ? `?date=${id(date)}` : ''}`, withSignal(signal)),
  bankAccounts: (unitId: string, signal?: AbortSignal) =>
    requestData<SalesBankAccount[]>(`${BASE}/form/bank-accounts?unitId=${id(unitId)}`, withSignal(signal)),
  piece: (unitId: string, tagNo: string, signal?: AbortSignal) =>
    requestData<SalesPiece>(`${BASE}/form/pieces?unitId=${id(unitId)}&tagNo=${id(tagNo)}`, withSignal(signal)),
};
