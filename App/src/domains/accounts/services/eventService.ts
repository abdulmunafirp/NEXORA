import { requestData } from '@/shared/api/httpClient';
import type { EventDefinition, MappingAccountOption, MappingRule, MappingRuleRequest, ResolutionResult, SimulateRequest } from '../models/eventModels';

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
};
