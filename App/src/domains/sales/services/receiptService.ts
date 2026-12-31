import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  CustomerCreditStatus, CustomerMoneySummary, CustomerOpenItem, CustomerReceipt, CustomerReceiptInput, CustomerReceiptPrint, CustomerRefund, CustomerRefundInput,
  CustomerRefundPrint,
} from '../models/receiptModels';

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

/** Customer receipts (SalesReturnsAndReceipts.md §2): drafts, posting (through Workflow), cancel, export and the print data. */
export const customerReceiptService = {
  list: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<CustomerMoneySummary>>(`${BASE}/receipts?${sorted(toListParams(query), query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<CustomerMoneySummary>>(`${BASE}/receipts/export?${sorted(toCriteriaParams(query), query)}`),
  get: (receiptId: string, signal?: AbortSignal) => requestData<CustomerReceipt>(`${BASE}/receipts/${id(receiptId)}`, withSignal(signal)),
  create: (input: CustomerReceiptInput) => requestData<CustomerReceipt>(`${BASE}/receipts`, { method: 'POST', body: input }),
  update: (current: Versioned, input: CustomerReceiptInput) =>
    requestData<CustomerReceipt>(`${BASE}/receipts/${id(current.id)}`, { method: 'PUT', body: { receipt: input, rowVersion: current.rowVersion } }),
  post: (current: Versioned) =>
    requestData<CustomerReceipt>(`${BASE}/receipts/${id(current.id)}/post`, { method: 'POST', body: { rowVersion: current.rowVersion } }),
  cancel: (current: Versioned) =>
    requestData<CustomerReceipt>(`${BASE}/receipts/${id(current.id)}/cancel`, { method: 'POST', body: { rowVersion: current.rowVersion } }),
  print: (receiptId: string) => requestData<CustomerReceiptPrint>(`${BASE}/receipts/${id(receiptId)}/print`),
};

/** Customer refunds (§3): refunds of open advances and credit notes. */
export const customerRefundService = {
  list: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<CustomerMoneySummary>>(`${BASE}/refunds?${sorted(toListParams(query), query)}`, withSignal(signal)),
  get: (refundId: string, signal?: AbortSignal) => requestData<CustomerRefund>(`${BASE}/refunds/${id(refundId)}`, withSignal(signal)),
  create: (input: CustomerRefundInput) => requestData<CustomerRefund>(`${BASE}/refunds`, { method: 'POST', body: input }),
  update: (current: Versioned, input: CustomerRefundInput) =>
    requestData<CustomerRefund>(`${BASE}/refunds/${id(current.id)}`, { method: 'PUT', body: { refund: input, rowVersion: current.rowVersion } }),
  post: (current: Versioned) =>
    requestData<CustomerRefund>(`${BASE}/refunds/${id(current.id)}/post`, { method: 'POST', body: { rowVersion: current.rowVersion } }),
  cancel: (current: Versioned) =>
    requestData<CustomerRefund>(`${BASE}/refunds/${id(current.id)}/cancel`, { method: 'POST', body: { rowVersion: current.rowVersion } }),
  print: (refundId: string) => requestData<CustomerRefundPrint>(`${BASE}/refunds/${id(refundId)}/print`),
};

/** Lookups of the receipt, refund and invoice drawers (Accounting Engine open items; credit position). */
export const customerMoneyFormService = {
  openDebits: (customerId: string, unitId: string, signal?: AbortSignal) =>
    requestData<CustomerOpenItem[]>(`${BASE}/form/open-debits?customerId=${id(customerId)}&unitId=${id(unitId)}`, withSignal(signal)),
  openCredits: (customerId: string, unitId: string, signal?: AbortSignal) =>
    requestData<CustomerOpenItem[]>(`${BASE}/form/open-credits?customerId=${id(customerId)}&unitId=${id(unitId)}`, withSignal(signal)),
  creditStatus: (customerId: string, signal?: AbortSignal) =>
    requestData<CustomerCreditStatus>(`${BASE}/form/credit-status?customerId=${id(customerId)}`, withSignal(signal)),
};
