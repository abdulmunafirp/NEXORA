import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  BankAccountOption, PartyOpenItems, PaymentFormOptions, PaymentInput, PaymentPreview, PaymentSummary, SupplierPayment,
} from '../models/paymentModels';
import type { SupplierOption } from '../models/purchasingModels';

const PAYMENTS = '/api/v1/purchasing/payments';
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

/** Supplier payments: list, export, detail, drafts, preview, cancel and post (SupplierPayments.md §1.7). */
export const paymentService = {
  list: (query: TableQuery, signal?: AbortSignal) => requestData<PagedResult<PaymentSummary>>(`${PAYMENTS}?${listParams(query)}`, withSignal(signal)),
  export: (query: TableQuery) => requestData<ExportResult<PaymentSummary>>(`${PAYMENTS}/export?${toCriteriaParams(query).toString()}`),
  get: (paymentId: string, signal?: AbortSignal) => requestData<SupplierPayment>(`${PAYMENTS}/${id(paymentId)}`, withSignal(signal)),
  create: (payment: PaymentInput) => requestData<SupplierPayment>(PAYMENTS, { method: 'POST', body: payment }),
  update: (current: SupplierPayment, payment: PaymentInput) =>
    requestData<SupplierPayment>(`${PAYMENTS}/${id(current.id)}`, { method: 'PUT', body: { payment, rowVersion: current.rowVersion } }),
  preview: (payment: PaymentInput, signal?: AbortSignal) =>
    requestData<PaymentPreview>(`${PAYMENTS}/preview`, { method: 'POST', body: payment, ...withSignal(signal) }),
  /** cancel (a draft) or post (re-check and submit for approval). */
  act: (current: SupplierPayment, action: 'cancel' | 'post') =>
    requestData<SupplierPayment>(`${PAYMENTS}/${id(current.id)}/${action}`, { method: 'POST', body: { rowVersion: current.rowVersion } }),
};

/** Options of the payment modal: branches and settings, supplier search, the supplier's open items and the bank / cash accounts. */
export const paymentFormService = {
  options: (signal?: AbortSignal) => requestData<PaymentFormOptions>(`${FORM}/payment-options`, withSignal(signal)),
  suppliers: (text: string, unitId: string | null, signal?: AbortSignal) => {
    const params = new URLSearchParams();
    if (text.trim()) params.set('q', text.trim());
    if (unitId) params.set('unitId', unitId);
    return requestData<SupplierOption[]>(`${FORM}/payment-suppliers?${params.toString()}`, withSignal(signal));
  },
  openItems: (partyId: string, unitId: string, date: string | null, signal?: AbortSignal) => {
    const params = new URLSearchParams({ partyId, unitId });
    if (date) params.set('date', date);
    return requestData<PartyOpenItems>(`${FORM}/open-items?${params.toString()}`, withSignal(signal));
  },
  bankAccounts: (unitId: string, signal?: AbortSignal) => requestData<BankAccountOption[]>(`${FORM}/bank-accounts?unitId=${id(unitId)}`, withSignal(signal)),
};
