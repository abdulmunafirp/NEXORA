import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type { ExportResult } from '@/shared/components/data-table';
import {
  toAddressInputs,
  type AddressType,
  type CreateOrganizationRequest,
  type CreateUnitTypeRequest,
  type Currency,
  type OrganizationDetails,
  type OrganizationTreeNode,
  type OrganizationUnit,
  type OrganizationUnitType,
  type UnitTypeRequest,
} from '../models/organizationModels';

const UNITS = '/api/v1/organizations';
const TYPES = '/api/v1/organization-unit-types';

/** Organisation API of the User Administration service (through the gateway). */
export const organizationService = {
  tree: (signal?: AbortSignal) => requestData<OrganizationTreeNode[]>(`${UNITS}/tree?includeInactive=true`, signal ? { signal } : {}),
  get: (id: string, signal?: AbortSignal) => requestData<OrganizationUnit>(`${UNITS}/${encodeURIComponent(id)}`, signal ? { signal } : {}),
  create: (request: CreateOrganizationRequest) =>
    requestData<OrganizationUnit>(UNITS, { method: 'POST', body: { ...request, addresses: toAddressInputs(request.addresses) ?? [] } }),
  update: (id: string, details: OrganizationDetails, rowVersion: number) =>
    requestData<OrganizationUnit>(`${UNITS}/${encodeURIComponent(id)}`, { method: 'PUT', body: { ...details, addresses: toAddressInputs(details.addresses), rowVersion } }),
  /** Address types offered for organisation units, in display order. */
  addressTypes: (signal?: AbortSignal) => requestData<AddressType[]>(`${UNITS}/address-types`, signal ? { signal } : {}),
  setStatus: (id: string, action: 'deactivate' | 'reactivate', rowVersion: number) =>
    requestData<OrganizationUnit>(`${UNITS}/${encodeURIComponent(id)}/${action}`, { method: 'POST', body: { rowVersion } }),

  /** Active financial entities (companies) for user assignments. */
  financialEntities: async (signal?: AbortSignal) => {
    const page = await requestData<PagedResult<OrganizationUnit>>(`${UNITS}?active=true&pageSize=100`, signal ? { signal } : {});
    return page.items.filter((unit) => unit.isFinancialEntity);
  },

  types: (signal?: AbortSignal) => requestData<OrganizationUnitType[]>(TYPES, signal ? { signal } : {}),
  /** All unit types for an export (needs `admin.organization.export`; audited by the server). */
  exportTypes: () => requestData<ExportResult<OrganizationUnitType>>(`${TYPES}/export`),
  createType: (request: CreateUnitTypeRequest) => requestData<OrganizationUnitType>(TYPES, { method: 'POST', body: request }),
  updateType: (id: string, request: UnitTypeRequest, rowVersion: number) =>
    requestData<OrganizationUnitType>(`${TYPES}/${encodeURIComponent(id)}`, { method: 'PUT', body: { ...request, rowVersion } }),
  setTypeStatus: (id: string, action: 'deactivate' | 'reactivate', rowVersion: number) =>
    requestData<OrganizationUnitType>(`${TYPES}/${encodeURIComponent(id)}/${action}`, { method: 'POST', body: { rowVersion } }),

  currencies: (signal?: AbortSignal) => requestData<Currency[]>('/api/v1/currencies?activeOnly=true', signal ? { signal } : {}),
};
