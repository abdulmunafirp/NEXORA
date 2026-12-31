import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  SalesInvoice, SalesInvoiceInput, SalesInvoicePiece, SalesInvoicePreview, SalesInvoicePrint, SalesInvoiceSummary, SalesOldGoldBalance, SalesOpenAdvance,
  SalesWalkIn,
} from '../models/invoiceModels';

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

const post = (current: Versioned, action: string) =>
  requestData<SalesInvoice>(`${BASE}/invoices/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } });

/** Sales tax invoices (SalesInvoices.md §5): drafts, preview, posting, stock retry and the print data. */
export const salesInvoiceService = {
  list: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<SalesInvoiceSummary>>(`${BASE}/invoices?${sorted(toListParams(query), query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<SalesInvoiceSummary>>(`${BASE}/invoices/export?${sorted(toCriteriaParams(query), query)}`),
  get: (invoiceId: string, signal?: AbortSignal) => requestData<SalesInvoice>(`${BASE}/invoices/${id(invoiceId)}`, withSignal(signal)),
  preview: (invoice: SalesInvoiceInput, invoiceId: string | null, signal?: AbortSignal) =>
    requestData<SalesInvoicePreview>(`${BASE}/invoices/preview`, { method: 'POST', body: { invoice, invoiceId }, ...withSignal(signal) }),
  create: (input: SalesInvoiceInput) => requestData<SalesInvoice>(`${BASE}/invoices`, { method: 'POST', body: input }),
  update: (current: Versioned, input: SalesInvoiceInput) =>
    requestData<SalesInvoice>(`${BASE}/invoices/${id(current.id)}`, { method: 'PUT', body: { invoice: input, rowVersion: current.rowVersion } }),
  post: (current: Versioned) => post(current, 'post'),
  cancel: (current: Versioned) => post(current, 'cancel'),
  retryStock: (current: Versioned) => post(current, 'retry-stock'),
  print: (invoiceId: string) => requestData<SalesInvoicePrint>(`${BASE}/invoices/${id(invoiceId)}/print`),
  walkIn: (unitId: string, signal?: AbortSignal) => requestData<SalesWalkIn>(`${BASE}/form/walk-in?unitId=${id(unitId)}`, withSignal(signal)),
  /** C9b: the customer's open AR advances for an Advance tender. */
  openAdvances: (customerId: string, unitId: string, signal?: AbortSignal) =>
    requestData<SalesOpenAdvance[]>(`${BASE}/form/open-advances?customerId=${id(customerId)}&unitId=${id(unitId)}`, withSignal(signal)),
  /** C14b: the customer's open old-gold balances at the branch (with the fine linked to the order, when given). */
  oldGoldBalance: (customerId: string, unitId: string, orderId: string | null, signal?: AbortSignal) =>
    requestData<SalesOldGoldBalance[]>(
      `${BASE}/form/old-gold-balance?customerId=${id(customerId)}&unitId=${id(unitId)}${orderId ? `&orderId=${id(orderId)}` : ''}`, withSignal(signal)),
  piece: (unitId: string, tagNo: string, invoiceId: string | null, signal?: AbortSignal) =>
    requestData<SalesInvoicePiece>(
      `${BASE}/form/invoice-piece?unitId=${id(unitId)}&tagNo=${id(tagNo)}${invoiceId ? `&invoiceId=${id(invoiceId)}` : ''}`, withSignal(signal)),
};
