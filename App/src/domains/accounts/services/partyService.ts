import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { PostableAccount } from '../models/journalModels';
import type { AddressType, Allocation, AllocationPair, AllocationSuggestion, OpenItem, Party, PartyLedger, PartyListItem, PartyRequest } from '../models/partyModels';

const PARTIES = '/api/v1/accounts/parties';
const ALLOCATIONS = '/api/v1/accounts/allocations';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Customers and suppliers API of the Accounting Engine (through the gateway). */
export const partyService = {
  /** One page; search (code, name, category), filters (partyType, active) and sort. */
  search: (query: TableQuery, signal?: AbortSignal) => requestData<PagedResult<PartyListItem>>(`${PARTIES}?${toListParams(query)}`, withSignal(signal)),
  /** Every party matching the same criteria (needs `accounts.party.export`; tax ids masked; audited). */
  export: (query: TableQuery) => requestData<ExportResult<PartyListItem>>(`${PARTIES}/export?${toCriteriaParams(query)}`),
  get: (partyId: string, signal?: AbortSignal) => requestData<Party>(`${PARTIES}/${id(partyId)}`, withSignal(signal)),
  /** The full tax id (needs `accounts.party.edit`; audited). */
  taxId: (partyId: string) => requestData<{ partyId: string; taxId: string | null }>(`${PARTIES}/${id(partyId)}/tax-id`),
  create: (request: PartyRequest) => requestData<Party>(PARTIES, { method: 'POST', body: request }),
  update: (partyId: string, request: PartyRequest, rowVersion: number) => requestData<Party>(`${PARTIES}/${id(partyId)}`, { method: 'PUT', body: { party: request, rowVersion } }),
  setStatus: (party: Party, action: 'deactivate' | 'reactivate') =>
    requestData<Party>(`${PARTIES}/${id(party.id)}/${action}`, { method: 'POST', body: { rowVersion: party.rowVersion } }),
  addressTypes: (signal?: AbortSignal) => requestData<AddressType[]>(`${PARTIES}/address-types`, withSignal(signal)),
  controlAccounts: (signal?: AbortSignal) => requestData<PostableAccount[]>(`${PARTIES}/form/control-accounts`, withSignal(signal)),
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
