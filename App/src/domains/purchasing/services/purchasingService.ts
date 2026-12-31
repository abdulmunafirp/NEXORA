import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  BillFormOptions, BillInput, BillPreview, BillSummary, LocationOption, SupplierBill, SupplierOption,
} from '../models/purchasingModels';

const BILLS = '/api/v1/purchasing/bills';
const FORM = '/api/v1/purchasing/form';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** The list endpoint sorts with `descending` (true / false) next to `sortBy`. */
function listParams(query: TableQuery): string {
  const params = toListParams(query);
  params.delete('sortDirection');
  if (query.sort) params.set('descending', String(query.sort.direction === 'desc'));
  return params.toString();
}

/** Supplier bills: list, export, detail, drafts, preview, cancel and post (SupplierBills.md §1.2, §1.11). */
export const billService = {
  list: (query: TableQuery, signal?: AbortSignal) => requestData<PagedResult<BillSummary>>(`${BILLS}?${listParams(query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<BillSummary>>(`${BILLS}/export?${toCriteriaParams(query).toString()}`),
  get: (billId: string, signal?: AbortSignal) => requestData<SupplierBill>(`${BILLS}/${id(billId)}`, withSignal(signal)),
  create: (bill: BillInput) => requestData<SupplierBill>(BILLS, { method: 'POST', body: bill }),
  update: (current: SupplierBill, bill: BillInput) =>
    requestData<SupplierBill>(`${BILLS}/${id(current.id)}`, { method: 'PUT', body: { bill, rowVersion: current.rowVersion } }),
  preview: (bill: BillInput, signal?: AbortSignal) => requestData<BillPreview>(`${BILLS}/preview`, { method: 'POST', body: bill, ...withSignal(signal) }),
  /** cancel (a draft) or post (re-check and submit for approval). */
  act: (current: SupplierBill, action: 'cancel' | 'post') =>
    requestData<SupplierBill>(`${BILLS}/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } }),
};

/** Options of the bill drawer: branches, categories, purities, tax codes, supplier search and the branch's locations. */
export const billFormService = {
  options: (signal?: AbortSignal) => requestData<BillFormOptions>(`${FORM}/options`, withSignal(signal)),
  suppliers: (text: string, unitId: string | null, signal?: AbortSignal) => {
    const params = new URLSearchParams();
    if (text.trim()) params.set('q', text.trim());
    if (unitId) params.set('unitId', unitId);
    return requestData<SupplierOption[]>(`${FORM}/suppliers?${params.toString()}`, withSignal(signal));
  },
  locations: (unitId: string, signal?: AbortSignal) => requestData<LocationOption[]>(`${FORM}/locations?unitId=${id(unitId)}`, withSignal(signal)),
};
