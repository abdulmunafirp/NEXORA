import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  CustomerMetalBalance, CustomerMetalLedgerPage, OldGoldFormOptions, OldGoldPreview, OldGoldReceipt, OldGoldReceiptInput, OldGoldReceiptPrint, OldGoldReceiptSummary,
} from '../models/oldGoldModels';

const BASE = '/api/v1/sales/old-gold';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** The list endpoints sort with `descending` (true / false) next to `sortBy`. */
function sorted(params: URLSearchParams, query: TableQuery): string {
  params.delete('sortDirection');
  if (query.sort) params.set('descending', String(query.sort.direction === 'desc'));
  return params.toString();
}

/** The balances list: open balances only unless the filter says otherwise. */
function balanceParams(params: URLSearchParams): string {
  params.delete('sortBy');
  params.delete('sortDirection');
  if (!params.has('openOnly')) params.set('openOnly', 'true');
  return params.toString();
}

type Versioned = { readonly id: string; readonly rowVersion: number };

const act = (current: Versioned, action: string) =>
  requestData<OldGoldReceipt>(`${BASE}/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } });

/** Old-gold receipts (OldGoldExchange.md §1): drafts, the server's figures, posting through Workflow, stock retry, the voucher and metal balances. */
export const oldGoldService = {
  list: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<OldGoldReceiptSummary>>(`${BASE}?${sorted(toListParams(query), query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<OldGoldReceiptSummary>>(`${BASE}/export?${sorted(toCriteriaParams(query), query)}`),
  get: (receiptId: string, signal?: AbortSignal) => requestData<OldGoldReceipt>(`${BASE}/${id(receiptId)}`, withSignal(signal)),
  form: (unitId: string, customerId: string | null, signal?: AbortSignal) =>
    requestData<OldGoldFormOptions>(`${BASE}/form?unitId=${id(unitId)}${customerId ? `&customerId=${id(customerId)}` : ''}`, withSignal(signal)),
  preview: (receipt: OldGoldReceiptInput, receiptId: string | null, signal?: AbortSignal) =>
    requestData<OldGoldPreview>(`${BASE}/preview`, { method: 'POST', body: { receipt, receiptId }, ...withSignal(signal) }),
  create: (input: OldGoldReceiptInput) => requestData<OldGoldReceipt>(BASE, { method: 'POST', body: input }),
  update: (current: Versioned, input: OldGoldReceiptInput) =>
    requestData<OldGoldReceipt>(`${BASE}/${id(current.id)}`, { method: 'PUT', body: { receipt: input, rowVersion: current.rowVersion } }),
  post: (current: Versioned) => act(current, 'post'),
  cancel: (current: Versioned) => act(current, 'cancel'),
  retryStock: (current: Versioned) => act(current, 'retry-stock'),
  print: (receiptId: string) => requestData<OldGoldReceiptPrint>(`${BASE}/${id(receiptId)}/print`),
  balances: (query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<CustomerMetalBalance>>(`${BASE}/balances?${balanceParams(toListParams(query))}`, withSignal(signal)),
  exportBalances: (query: TableQuery) => requestData<ExportResult<CustomerMetalBalance>>(`${BASE}/balances/export?${balanceParams(toCriteriaParams(query))}`),
  ledger: (balanceId: string, signal?: AbortSignal) => requestData<CustomerMetalLedgerPage>(`${BASE}/balances/${id(balanceId)}/ledger`, withSignal(signal)),
};
