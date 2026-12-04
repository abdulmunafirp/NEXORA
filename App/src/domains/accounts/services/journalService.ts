import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  GlEntry,
  Journal,
  JournalBranch,
  JournalListItem,
  JournalPeriod,
  JournalRequest,
  PostableAccount,
  PostingResult,
  ReversalDefaults,
  SubmitJournalResult,
} from '../models/journalModels';
import type { PartyOption } from '../models/partyModels';

const JOURNALS = '/api/v1/accounts/journals';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Journal API of the Accounting Engine (through the gateway). */
export const journalService = {
  /** One page; search (draft number, number, narration), filters (status incl. `pending`, branch, dates) and sort. */
  search: (query: TableQuery, signal?: AbortSignal) => requestData<PagedResult<JournalListItem>>(`${JOURNALS}?${toListParams(query)}`, withSignal(signal)),
  /** Every journal matching the same criteria (needs `accounts.journal.export`; audited by the server). */
  export: (query: TableQuery) => requestData<ExportResult<JournalListItem>>(`${JOURNALS}/export?${toCriteriaParams(query)}`),
  get: (journalId: string, signal?: AbortSignal) => requestData<Journal>(`${JOURNALS}/${id(journalId)}`, withSignal(signal)),
  create: (request: JournalRequest) => requestData<Journal>(JOURNALS, { method: 'POST', body: request }),
  update: (journalId: string, request: JournalRequest, rowVersion: number) =>
    requestData<Journal>(`${JOURNALS}/${id(journalId)}`, { method: 'PUT', body: { journal: request, rowVersion } }),
  submit: (journal: Journal) => requestData<SubmitJournalResult>(`${JOURNALS}/${id(journal.id)}/submit`, { method: 'POST', body: { rowVersion: journal.rowVersion } }),
  withdraw: (journal: Journal) => requestData<Journal>(`${JOURNALS}/${id(journal.id)}/withdraw`, { method: 'POST', body: { rowVersion: journal.rowVersion } }),
  cancel: (journal: Journal, reason: string | null) =>
    requestData<Journal>(`${JOURNALS}/${id(journal.id)}/cancel`, { method: 'POST', body: { rowVersion: journal.rowVersion, reason } }),
  post: (journal: Journal) => requestData<PostingResult>(`${JOURNALS}/${id(journal.id)}/post`, { method: 'POST', headers: { 'Idempotency-Key': `post-${journal.id}` } }),
  reverse: (journal: Journal, reversalDate: string | null, narration: string | null) => requestData<PostingResult>(`${JOURNALS}/${id(journal.id)}/reverse`,
    { method: 'POST', body: { reversalDate, narration, rowVersion: journal.rowVersion }, headers: { 'Idempotency-Key': `reverse-${journal.id}` } }),
  glEntries: (journalId: string, signal?: AbortSignal) => requestData<GlEntry[]>(`${JOURNALS}/${id(journalId)}/gl-entries`, withSignal(signal)),
  reversalDefaults: (journalId: string, signal?: AbortSignal) => requestData<ReversalDefaults>(`${JOURNALS}/${id(journalId)}/reversal-defaults`, withSignal(signal)),
  copy: (journalId: string) => requestData<Journal>(`${JOURNALS}/${id(journalId)}/copy`, { method: 'POST' }),

  formAccounts: (signal?: AbortSignal) => requestData<PostableAccount[]>(`${JOURNALS}/form/accounts`, withSignal(signal)),
  formBranches: (signal?: AbortSignal) => requestData<JournalBranch[]>(`${JOURNALS}/form/branches`, withSignal(signal)),
  /** Active customers and suppliers for receivable / payable lines. */
  formParties: (signal?: AbortSignal) => requestData<PartyOption[]>(`${JOURNALS}/form/parties`, withSignal(signal)),
  formPeriod: (date: string, signal?: AbortSignal) => requestData<JournalPeriod>(`${JOURNALS}/form/period?date=${encodeURIComponent(date)}`, withSignal(signal)),
};
