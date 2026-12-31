import { requestData } from '@/shared/api/httpClient';
import type {
  ApplyMappingSetResult, EventDefinition, MappingAccountOption, MappingRule, MappingRuleRequest, MappingSetPlan, MappingSets, ResolutionResult, SimulateRequest,
} from '../models/eventModels';

const EVENTS = '/api/v1/accounts/events';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Accounting event catalogue, mapping rules and simulation (Accounting Configuration, through the gateway). */
export const eventService = {
  definitions: (signal?: AbortSignal) => requestData<EventDefinition[]>(`${EVENTS}/definitions`, withSignal(signal)),
  mappings: (eventCode: string, signal?: AbortSignal) => requestData<MappingRule[]>(`${EVENTS}/mappings?eventCode=${id(eventCode)}`, withSignal(signal)),
  accounts: (signal?: AbortSignal) => requestData<MappingAccountOption[]>(`${EVENTS}/form/accounts`, withSignal(signal)),
  create: (rule: MappingRuleRequest) => requestData<MappingRule>(`${EVENTS}/mappings`, { method: 'POST', body: rule }),
  update: (ruleId: string, rule: MappingRuleRequest, rowVersion: number) => requestData<MappingRule>(`${EVENTS}/mappings/${id(ruleId)}`, { method: 'PUT', body: { rule, rowVersion } }),
  setStatus: (rule: MappingRule, action: 'deactivate' | 'reactivate') =>
    requestData<MappingRule>(`${EVENTS}/mappings/${id(rule.id)}/${action}`, { method: 'POST', body: { rowVersion: rule.rowVersion } }),
  /** What a sample payload would post; nothing is written. */
  simulate: (request: SimulateRequest) => requestData<ResolutionResult>(`${EVENTS}/simulate`, { method: 'POST', body: request }),
  /** Seeded mapping sets, the company's chart standard and the sets applied so far. */
  mappingSets: (signal?: AbortSignal) => requestData<MappingSets>(`${EVENTS}/mapping-sets`, withSignal(signal)),
  /** What applying the set would create, use, add, keep or refuse; nothing is written. */
  previewMappingSet: (code: string, version: number, signal?: AbortSignal) =>
    requestData<MappingSetPlan>(`${EVENTS}/mapping-sets/${id(code)}/preview?version=${version}`, withSignal(signal)),
  /** Applies the set in one step (accounts and company-wide rules); refused as a whole on any conflict. */
  applyMappingSet: (code: string, version: number) =>
    requestData<ApplyMappingSetResult>(`${EVENTS}/mapping-sets/${id(code)}/apply`, { method: 'POST', body: { version } }),
};
