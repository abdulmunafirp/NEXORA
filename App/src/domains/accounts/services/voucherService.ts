import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { BankAccountOption } from '../models/bankModels';
import type { JournalBranch, JournalPeriod, PostableAccount, PostingResult, SubmitJournalResult } from '../models/journalModels';
import type { PartyOption, VoucherOpenItems } from '../models/partyModels';
import type { Voucher, VoucherListItem, VoucherPrint, VoucherRequest, VoucherType } from '../models/voucherModels';

const VOUCHERS = '/api/v1/accounts/vouchers';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);
const typed = (type: VoucherType, params: URLSearchParams) => {
  params.set('voucherType', type);
  return params.toString();
};

/** Voucher API of the Accounting Engine (through the gateway); actions reuse the journal lifecycle. */
export const voucherService = {
  /** One page of one voucher type; search, filters (status, branch, dates) and sort. */
  search: (type: VoucherType, query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<VoucherListItem>>(`${VOUCHERS}?${typed(type, toListParams(query))}`, withSignal(signal)),
  /** Every voucher of the type matching the criteria (needs `accounts.voucher.export`; audited). */
  export: (type: VoucherType, query: TableQuery) => requestData<ExportResult<VoucherListItem>>(`${VOUCHERS}/export?${typed(type, toCriteriaParams(query))}`),
  get: (voucherId: string, signal?: AbortSignal) => requestData<Voucher>(`${VOUCHERS}/${id(voucherId)}`, withSignal(signal)),
  create: (request: VoucherRequest) => requestData<Voucher>(VOUCHERS, { method: 'POST', body: request }),
  update: (voucherId: string, request: VoucherRequest, rowVersion: number) =>
    requestData<Voucher>(`${VOUCHERS}/${id(voucherId)}`, { method: 'PUT', body: { voucher: request, rowVersion } }),
  submit: (v: Voucher) => requestData<SubmitJournalResult>(`${VOUCHERS}/${id(v.journal.id)}/submit`, { method: 'POST', body: { rowVersion: v.journal.rowVersion } }),
  withdraw: (v: Voucher) => requestData<Voucher>(`${VOUCHERS}/${id(v.journal.id)}/withdraw`, { method: 'POST', body: { rowVersion: v.journal.rowVersion } }),
  cancel: (v: Voucher, reason: string | null) => requestData<Voucher>(`${VOUCHERS}/${id(v.journal.id)}/cancel`, { method: 'POST', body: { rowVersion: v.journal.rowVersion, reason } }),
  copy: (voucherId: string) => requestData<Voucher>(`${VOUCHERS}/${id(voucherId)}/copy`, { method: 'POST' }),
  post: (v: Voucher) => requestData<PostingResult>(`${VOUCHERS}/${id(v.journal.id)}/post`, { method: 'POST', headers: { 'Idempotency-Key': `post-${v.journal.id}` } }),
  reverse: (v: Voucher, reversalDate: string | null, narration: string | null) => requestData<PostingResult>(`${VOUCHERS}/${id(v.journal.id)}/reverse`,
    { method: 'POST', body: { reversalDate, narration, rowVersion: v.journal.rowVersion }, headers: { 'Idempotency-Key': `reverse-${v.journal.id}` } }),
  printData: (voucherId: string) => requestData<VoucherPrint>(`${VOUCHERS}/${id(voucherId)}/print-data`),

  formAccounts: (signal?: AbortSignal) => requestData<PostableAccount[]>(`${VOUCHERS}/form/accounts`, withSignal(signal)),
  formBranches: (signal?: AbortSignal) => requestData<JournalBranch[]>(`${VOUCHERS}/form/branches`, withSignal(signal)),
  formParties: (signal?: AbortSignal) => requestData<PartyOption[]>(`${VOUCHERS}/form/parties`, withSignal(signal)),
  formBankAccounts: (signal?: AbortSignal) => requestData<BankAccountOption[]>(`${VOUCHERS}/form/bank-accounts`, withSignal(signal)),
  /** Open items a receipt (customer debits) or payment (supplier credits) may settle. */
  formOpenItems: (partyId: string, voucherType: VoucherType, signal?: AbortSignal) =>
    requestData<VoucherOpenItems>(`${VOUCHERS}/form/open-items?partyId=${encodeURIComponent(partyId)}&voucherType=${voucherType}`, withSignal(signal)),
  formPeriod: (date: string, signal?: AbortSignal) => requestData<JournalPeriod>(`${VOUCHERS}/form/period?date=${encodeURIComponent(date)}`, withSignal(signal)),
};
