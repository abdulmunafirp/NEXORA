import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type { PostingException, ReconciliationFinding, ReprocessOutcome } from '../models/postingExceptionModels';

const EXCEPTIONS = '/api/v1/accounts/posting-exceptions';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Posting exceptions and reconciliation of the Accounting Engine (through the gateway). */
export const postingExceptionService = {
  search: (status: string | null, signal?: AbortSignal) =>
    // 100 = the Engine's largest page (PagingLimits.MaxPageSize); 200 was refused with 400 (F-C11-1).
    requestData<PagedResult<PostingException>>(`${EXCEPTIONS}?pageSize=100${status ? `&status=${id(status)}` : ''}`, withSignal(signal)),
  reprocess: (ids: readonly string[]) => requestData<ReprocessOutcome[]>(`${EXCEPTIONS}/reprocess`, { method: 'POST', body: { ids } }),
  discard: (exception: PostingException, reason: string) =>
    requestData<PostingException>(`${EXCEPTIONS}/${id(exception.id)}/discard`, { method: 'POST', body: { reason, rowVersion: exception.rowVersion } }),
  reconciliation: (signal?: AbortSignal) => requestData<ReconciliationFinding[]>('/api/v1/accounts/posting-reconciliation', withSignal(signal)),
};
