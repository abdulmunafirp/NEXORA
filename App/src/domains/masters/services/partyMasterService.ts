import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type {
  PartyFormOptions, PartyInput, PartyKyc, PartyKycNumber, PartyKycStatus, PartyMaster, PartyMasterListItem, PartySide, PartyTaxDetails, PartyUsage,
} from '../models/partyMasterModels';

const PARTIES = '/api/v1/parties';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** The table criteria plus the screen's fixed side (`type`). */
function withSide(params: URLSearchParams, side: PartySide): URLSearchParams {
  params.set('type', side);
  return params;
}

/** Customers, suppliers and karigars API of the Party service (through the gateway, PartyMaster.md §1.1–§1.7). */
export const partyMasterService = {
  /** One page of one side (customers include "both", suppliers include "both"); search, filters and sort. */
  search: (side: PartySide, query: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<PartyMasterListItem>>(`${PARTIES}?${withSide(toListParams(query), side)}`, withSignal(signal)),
  /** Every party of the side matching the criteria (export permission; tax ids masked; audited). */
  export: (side: PartySide, query: TableQuery) => requestData<ExportResult<PartyMasterListItem>>(`${PARTIES}/export?${withSide(toCriteriaParams(query), side)}`),
  formOptions: (signal?: AbortSignal) => requestData<PartyFormOptions>(`${PARTIES}/form-options`, withSignal(signal)),
  get: (partyId: string, signal?: AbortSignal) => requestData<PartyMaster>(`${PARTIES}/${id(partyId)}`, withSignal(signal)),
  /** Full GSTIN, PAN and other tax id (`parties.taxid.reveal`; audited). */
  taxDetails: (partyId: string) => requestData<PartyTaxDetails>(`${PARTIES}/${id(partyId)}/tax-details`),
  usage: (partyId: string, signal?: AbortSignal) => requestData<PartyUsage>(`${PARTIES}/${id(partyId)}/usage`, withSignal(signal)),
  create: (input: PartyInput) => requestData<PartyMaster>(PARTIES, { method: 'POST', body: input }),
  update: (partyId: string, input: PartyInput, rowVersion: number) =>
    requestData<PartyMaster>(`${PARTIES}/${id(partyId)}`, { method: 'PUT', body: { party: input, rowVersion } }),
  setStatus: (party: PartyMaster, action: 'deactivate' | 'reactivate') =>
    requestData<PartyMaster>(`${PARTIES}/${id(party.id)}/${action}`, { method: 'POST', body: { rowVersion: party.rowVersion } }),
  /** The walk-in customer of the company (unitId null) or of one branch (PartyMaster.md §1.7). */
  createWalkIn: (unitId: string | null, receivableAccountId: string) =>
    requestData<PartyMaster>(`${PARTIES}/walk-in`, { method: 'POST', body: { unitId, receivableAccountId } }),
  kyc: (partyId: string, signal?: AbortSignal) => requestData<PartyKyc[]>(`${PARTIES}/${id(partyId)}/kyc`, withSignal(signal)),
  kycStatus: (partyId: string, signal?: AbortSignal) => requestData<PartyKycStatus>(`${PARTIES}/${id(partyId)}/kyc/status`, withSignal(signal)),
  /** Adds a KYC record; it replaces the active record of the same type (kept as history). */
  addKyc: (partyId: string, kycTypeId: string, number: string) =>
    requestData<PartyKyc>(`${PARTIES}/${id(partyId)}/kyc`, { method: 'POST', body: { kycTypeId, number, documentId: null } }),
  verifyKyc: (partyId: string, kycId: string) => requestData<PartyKyc>(`${PARTIES}/${id(partyId)}/kyc/${id(kycId)}/verify`, { method: 'POST' }),
  /** The stored KYC number (audited reveal). */
  kycNumber: (partyId: string, kycId: string) => requestData<PartyKycNumber>(`${PARTIES}/${id(partyId)}/kyc/${id(kycId)}/number`),
};
