import { requestData } from '@/shared/api/httpClient';
import type {
  CreateTaxCodeRequest, CreateTaxRegistrationRequest, HsnCode, HsnCodeDetails, PreviewTaxRequest, TaxCode, TaxCodeDetails, TaxRateInput, TaxRegion,
  TaxRegistration, TaxRegistrationDetails, TaxResolution, TaxTemplateResult, TaxUnit,
} from '../models/taxModels';

const TAX = '/api/v1/accounts/tax';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);
type StatusAction = 'deactivate' | 'reactivate';

/** GST configuration API of Accounting Configuration (through the gateway). */
export const taxService = {
  regions: (signal?: AbortSignal) => requestData<TaxRegion[]>(`${TAX}/regions`, withSignal(signal)),
  units: (signal?: AbortSignal) => requestData<TaxUnit[]>(`${TAX}/units`, withSignal(signal)),

  registrations: (signal?: AbortSignal) => requestData<TaxRegistration[]>(`${TAX}/registrations`, withSignal(signal)),
  /** The full GSTIN (needs `accounts.tax.configure`; audited). */
  revealGstin: (registrationId: string) => requestData<{ id: string; gstin: string }>(`${TAX}/registrations/${id(registrationId)}/gstin`),
  createRegistration: (request: CreateTaxRegistrationRequest) => requestData<TaxRegistration>(`${TAX}/registrations`, { method: 'POST', body: request }),
  updateRegistration: (registration: TaxRegistration, details: TaxRegistrationDetails) =>
    requestData<TaxRegistration>(`${TAX}/registrations/${id(registration.id)}`, { method: 'PUT', body: { registration: details, rowVersion: registration.rowVersion } }),
  setRegistrationStatus: (registration: TaxRegistration, action: StatusAction) =>
    requestData<TaxRegistration>(`${TAX}/registrations/${id(registration.id)}/${action}`, { method: 'POST', body: { rowVersion: registration.rowVersion } }),

  codes: (signal?: AbortSignal) => requestData<TaxCode[]>(`${TAX}/codes`, withSignal(signal)),
  createCode: (request: CreateTaxCodeRequest) => requestData<TaxCode>(`${TAX}/codes`, { method: 'POST', body: request }),
  updateCode: (code: TaxCode, details: TaxCodeDetails) =>
    requestData<TaxCode>(`${TAX}/codes/${id(code.id)}`, { method: 'PUT', body: { taxCode: details, rowVersion: code.rowVersion } }),
  setCodeStatus: (code: TaxCode, action: StatusAction) =>
    requestData<TaxCode>(`${TAX}/codes/${id(code.id)}/${action}`, { method: 'POST', body: { rowVersion: code.rowVersion } }),
  addRate: (codeId: string, rate: TaxRateInput) => requestData<TaxCode>(`${TAX}/codes/${id(codeId)}/rates`, { method: 'POST', body: rate }),
  changeRate: (codeId: string, rateId: string, rate: TaxRateInput) =>
    requestData<TaxCode>(`${TAX}/codes/${id(codeId)}/rates/${id(rateId)}`, { method: 'PUT', body: rate }),
  removeRate: (codeId: string, rateId: string) => requestData<TaxCode>(`${TAX}/codes/${id(codeId)}/rates/${id(rateId)}`, { method: 'DELETE' }),
  applyTemplate: () => requestData<TaxTemplateResult>(`${TAX}/codes/apply-template`, { method: 'POST' }),

  hsnCodes: (signal?: AbortSignal) => requestData<HsnCode[]>(`${TAX}/hsn`, withSignal(signal)),
  createHsn: (details: HsnCodeDetails) => requestData<HsnCode>(`${TAX}/hsn`, { method: 'POST', body: details }),
  updateHsn: (hsn: HsnCode, details: HsnCodeDetails) =>
    requestData<HsnCode>(`${TAX}/hsn/${id(hsn.id)}`, { method: 'PUT', body: { hsn: details, rowVersion: hsn.rowVersion } }),
  setHsnStatus: (hsn: HsnCode, action: StatusAction) =>
    requestData<HsnCode>(`${TAX}/hsn/${id(hsn.id)}/${action}`, { method: 'POST', body: { rowVersion: hsn.rowVersion } }),

  /** The same calculation documents use, for the session's company; nothing is saved. */
  preview: (request: PreviewTaxRequest) => requestData<TaxResolution>(`${TAX}/resolve-preview`, { method: 'POST', body: request }),
};
