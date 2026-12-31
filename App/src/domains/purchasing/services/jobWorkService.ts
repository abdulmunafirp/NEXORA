import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { LocationOption, SupplierOption } from '../models/purchasingModels';
import type {
  JobOrder, JobOrderInput, JobOrderLineOption, JobOrderSummary, JobReceipt, JobReceiptInput, JobReceiptSummary, JobWorkFormOptions, KarigarBalance,
  KarigarLedger, KarigarLedgerRow, KarigarLotOption, MetalDocument, MetalDocumentInput, MetalDocumentSummary, MetalPreview, MetalSettlement, MetalSettlementInput,
  MetalSettlementSummary, ReceiptPreview, SettlementPreview,
} from '../models/jobWorkModels';

const BASE = '/api/v1/purchasing';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** The list endpoints sort with `descending` (true / false) next to `sortBy`. */
function listParams(query: TableQuery, extra: Readonly<Record<string, string>> = {}): string {
  const params = toListParams(query);
  params.delete('sortDirection');
  if (query.sort) params.set('descending', String(query.sort.direction === 'desc'));
  Object.entries(extra).forEach(([k, v]) => params.set(k, v));
  return params.toString();
}

function criteria(query: TableQuery): string {
  const params = toCriteriaParams(query);
  params.delete('sortDirection');
  if (query.sort) params.set('descending', String(query.sort.direction === 'desc'));
  return params.toString();
}

type Act<T> = (current: T & { readonly id: string; readonly rowVersion: number }, action: string) => Promise<T>;

/** A resource with list, export, detail, create, update, preview and the state changes of KarigarJobWork.md §1. */
function documents<TSummary, TDocument, TInput, TPreview>(path: string, bodyKey: string) {
  const url = `${BASE}/${path}`;
  const act: Act<TDocument> = (current, action) =>
    requestData<TDocument>(`${url}/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } });
  return {
    list: (query: TableQuery, signal?: AbortSignal) => requestData<PagedResult<TSummary>>(`${url}?${listParams(query)}`, withSignal(signal)),
    export: (query: TableQuery) => requestData<ExportResult<TSummary>>(`${url}/export?${criteria(query)}`),
    get: (documentId: string, signal?: AbortSignal) => requestData<TDocument>(`${url}/${id(documentId)}`, withSignal(signal)),
    create: (input: TInput) => requestData<TDocument>(url, { method: 'POST', body: input }),
    update: (current: { readonly id: string; readonly rowVersion: number }, input: TInput) =>
      requestData<TDocument>(`${url}/${id(current.id)}`, { method: 'PUT', body: { [bodyKey]: input, rowVersion: current.rowVersion } }),
    preview: (input: TInput, signal?: AbortSignal) => requestData<TPreview>(`${url}/preview`, { method: 'POST', body: input, ...withSignal(signal) }),
    act,
  };
}

/** Job orders: confirm (number JO/… and open), complete, cancel (§1.2). */
export const jobOrderService = {
  ...documents<JobOrderSummary, JobOrder, JobOrderInput, never>('job-orders', 'order'),
  /** Open orders of a karigar or a branch, for the metal and receipt drawers. */
  open: (search: string, signal?: AbortSignal) => {
    const params = new URLSearchParams({ status: 'Open', pageNumber: '1', pageSize: '50' });
    if (search.trim()) params.set('search', search.trim());
    return requestData<PagedResult<JobOrderSummary>>(`${BASE}/job-orders?${params.toString()}`, withSignal(signal));
  },
};

/** Karigar metal issues and returns: post, retry stock, cancel a draft (§1.3). */
export const metalDocumentService = documents<MetalDocumentSummary, MetalDocument, MetalDocumentInput, MetalPreview>('metal-issues', 'document');

/** Job-work receipts: post, retry stock, cancel a draft (§1.4). */
export const jobReceiptService = documents<JobReceiptSummary, JobReceipt, JobReceiptInput, ReceiptPreview>('job-receipts', 'receipt');

/** Fine-gold settlements: submit for approval (post), retry stock, cancel a draft (§2.1); the lots that can settle owed metal. */
export const metalSettlementService = {
  ...documents<MetalSettlementSummary, MetalSettlement, MetalSettlementInput, SettlementPreview>('metal-settlements', 'settlement'),
  lots: (unitId: string, metalId: string, signal?: AbortSignal) =>
    requestData<KarigarLotOption[]>(`${BASE}/metal-settlements/form/settlement-lots?unitId=${id(unitId)}&metalId=${id(metalId)}`, withSignal(signal)),
};

/** Karigar metal balances and ledgers (§1.5). */
export const karigarMetalService = {
  balances: (unitId: string | null, includeZero: boolean, signal?: AbortSignal) => {
    const params = new URLSearchParams({ includeZero: String(includeZero) });
    if (unitId) params.set('unitId', unitId);
    return requestData<KarigarBalance[]>(`${BASE}/karigar-metal/balances?${params.toString()}`, withSignal(signal));
  },
  exportBalances: (unitId: string | null, includeZero: boolean) => {
    const params = new URLSearchParams({ includeZero: String(includeZero) });
    if (unitId) params.set('unitId', unitId);
    return requestData<ExportResult<KarigarBalance>>(`${BASE}/karigar-metal/balances/export?${params.toString()}`);
  },
  ledger: (partyId: string, unitId: string, metalId: string, signal?: AbortSignal) =>
    requestData<KarigarLedger>(`${BASE}/karigar-metal/${id(partyId)}/ledger?unitId=${id(unitId)}&metalId=${id(metalId)}`, withSignal(signal)),
  exportLedger: (partyId: string, unitId: string, metalId: string) =>
    requestData<ExportResult<KarigarLedgerRow>>(`${BASE}/karigar-metal/${id(partyId)}/ledger/export?unitId=${id(unitId)}&metalId=${id(metalId)}`),
};

/** Options of the job-work drawers. */
export const jobWorkFormService = {
  options: (signal?: AbortSignal) => requestData<JobWorkFormOptions>(`${BASE}/job-work/form/options`, withSignal(signal)),
  karigars: (text: string, unitId: string | null, signal?: AbortSignal) => {
    const params = new URLSearchParams();
    if (text.trim()) params.set('q', text.trim());
    if (unitId) params.set('unitId', unitId);
    return requestData<SupplierOption[]>(`${BASE}/job-work/form/karigars?${params.toString()}`, withSignal(signal));
  },
  lots: (unitId: string, metalId: string, signal?: AbortSignal) =>
    requestData<KarigarLotOption[]>(`${BASE}/job-work/form/karigar-lots?unitId=${id(unitId)}&metalId=${id(metalId)}`, withSignal(signal)),
  orderLines: (jobOrderId: string, signal?: AbortSignal) =>
    requestData<JobOrderLineOption[]>(`${BASE}/job-work/form/job-order-lines?jobOrderId=${id(jobOrderId)}`, withSignal(signal)),
  locations: (unitId: string, signal?: AbortSignal) =>
    requestData<LocationOption[]>(`${BASE}/job-work/form/receiving-locations?unitId=${id(unitId)}`, withSignal(signal)),
};
