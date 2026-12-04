import { requestData } from '@/shared/api/httpClient';
import type { BankAccount, BankAccountRequest, BankTransactions } from '../models/bankModels';
import type { PostableAccount } from '../models/journalModels';

const BANKS = '/api/v1/accounts/bank-accounts';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Bank and cash accounts API of the Accounting Engine (through the gateway). */
export const bankAccountService = {
  list: (signal?: AbortSignal) => requestData<BankAccount[]>(`${BANKS}?includeInactive=true`, withSignal(signal)),
  get: (bankAccountId: string, signal?: AbortSignal) => requestData<BankAccount>(`${BANKS}/${id(bankAccountId)}`, withSignal(signal)),
  /** The full account number (needs `accounts.bank.configure`; audited). */
  accountNumber: (bankAccountId: string) => requestData<{ bankAccountId: string; accountNumber: string | null }>(`${BANKS}/${id(bankAccountId)}/account-number`),
  create: (request: BankAccountRequest) => requestData<BankAccount>(BANKS, { method: 'POST', body: request }),
  update: (bankAccountId: string, request: BankAccountRequest, rowVersion: number) =>
    requestData<BankAccount>(`${BANKS}/${id(bankAccountId)}`, { method: 'PUT', body: { account: request, rowVersion } }),
  setStatus: (account: BankAccount, action: 'deactivate' | 'reactivate') =>
    requestData<BankAccount>(`${BANKS}/${id(account.id)}/${action}`, { method: 'POST', body: { rowVersion: account.rowVersion } }),
  ledgerAccounts: (signal?: AbortSignal) => requestData<PostableAccount[]>(`${BANKS}/form/ledger-accounts`, withSignal(signal)),
  transactions: (bankAccountId: string, from: string, to: string, signal?: AbortSignal) =>
    requestData<BankTransactions>(`${BANKS}/${id(bankAccountId)}/transactions?from=${from}&to=${to}`, withSignal(signal)),
};
