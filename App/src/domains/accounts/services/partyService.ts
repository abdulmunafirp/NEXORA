import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type { Allocation, AllocationPair, AllocationSuggestion, OpenItem, PartyLedger } from '../models/partyModels';

const PARTIES = '/api/v1/accounts/parties';
const ALLOCATIONS = '/api/v1/accounts/allocations';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/**
 * Party ledger, open items and allocations of the Accounting Engine (through the gateway). Since Phase 4 C1 the party master
 * itself (create, edit, tax ids) is the Party service: domains/masters/services/partyMasterService.ts.
 */
export const partyService = {
  ledger: (partyId: string, from: string, to: string, signal?: AbortSignal) =>
    requestData<PartyLedger>(`${PARTIES}/${id(partyId)}/ledger?from=${from}&to=${to}`, withSignal(signal)),
  openItems: (partyId: string, status: string | null, signal?: AbortSignal) =>
    requestData<PagedResult<OpenItem>>(`${PARTIES}/${id(partyId)}/open-items?pageSize=200${status ? `&status=${status}` : ''}`, withSignal(signal)),
  allocations: (partyId: string, signal?: AbortSignal) => requestData<Allocation[]>(`${ALLOCATIONS}?partyId=${id(partyId)}`, withSignal(signal)),
  /** Oldest-due-first pairs for one open item (needs `accounts.allocation.manage`). */
  suggest: (partyId: string, openItemId: string) => requestData<AllocationSuggestion>(`${ALLOCATIONS}/suggest?partyId=${id(partyId)}&openItemId=${id(openItemId)}`),
  allocate: (partyId: string, items: readonly AllocationPair[]) => requestData<Allocation[]>(ALLOCATIONS, { method: 'POST', body: { partyId, items } }),
  reverseAllocation: (allocationId: string, reason: string) => requestData<Allocation>(`${ALLOCATIONS}/${id(allocationId)}/reverse`, { method: 'POST', body: { reason } }),
};
