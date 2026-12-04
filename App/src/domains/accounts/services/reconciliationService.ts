import { requestData } from '@/shared/api/httpClient';
import type { BankAccount } from '../models/bankModels';
import type { Reconciliation, ReconciliationItemsRequest, ReconciliationSummary } from '../models/reconciliationModels';

const RECONCILIATIONS = '/api/v1/accounts/bank-reconciliations';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Bank reconciliation API of the Accounting Engine (through the gateway); needs `accounts.bank.reconcile` and company-level scope. */
export const reconciliationService = {
  bankAccounts: (signal?: AbortSignal) => requestData<BankAccount[]>(`${RECONCILIATIONS}/form/bank-accounts`, withSignal(signal)),
  list: (bankAccountId: string, signal?: AbortSignal) => requestData<ReconciliationSummary[]>(`${RECONCILIATIONS}?bankAccountId=${id(bankAccountId)}`, withSignal(signal)),
  get: (reconciliationId: string, signal?: AbortSignal) => requestData<Reconciliation>(`${RECONCILIATIONS}/${id(reconciliationId)}`, withSignal(signal)),
  start: (bankAccountId: string, statementDate: string, statementBalance: number) =>
    requestData<Reconciliation>(RECONCILIATIONS, { method: 'POST', body: { bankAccountId, statementDate, statementBalance } }),
  saveItems: (reconciliationId: string, request: ReconciliationItemsRequest) =>
    requestData<Reconciliation>(`${RECONCILIATIONS}/${id(reconciliationId)}/items`, { method: 'PUT', body: request }),
  complete: (summary: ReconciliationSummary) =>
    requestData<Reconciliation>(`${RECONCILIATIONS}/${id(summary.id)}/complete`, { method: 'POST', body: { rowVersion: summary.rowVersion } }),
  cancel: (summary: ReconciliationSummary) =>
    requestData<ReconciliationSummary>(`${RECONCILIATIONS}/${id(summary.id)}/cancel`, { method: 'POST', body: { rowVersion: summary.rowVersion } }),
  reopen: (summary: ReconciliationSummary, reason: string) =>
    requestData<Reconciliation>(`${RECONCILIATIONS}/${id(summary.id)}/reopen`, { method: 'POST', body: { reason, rowVersion: summary.rowVersion } }),
};
