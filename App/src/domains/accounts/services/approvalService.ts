import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type { ApprovalInstance, ApprovalRule, ApprovalRuleRequest, ApproverRole, BulkApprovalResult } from '../models/approvalModels';

const WORKFLOW = '/api/v1/workflow';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const id = (value: string) => encodeURIComponent(value);

/** Approvals and approval rules of the Workflow service (through the gateway). Eligibility is always decided by the API. */
export const approvalService = {
  /** Pending approvals the caller may decide now (up to 100; the list is short by nature). */
  mine: (signal?: AbortSignal) => requestData<PagedResult<ApprovalInstance>>(`${WORKFLOW}/approvals/mine?pageSize=100`, withSignal(signal)),
  /** Approvals in which the caller decided a level. */
  history: (signal?: AbortSignal) => requestData<PagedResult<ApprovalInstance>>(`${WORKFLOW}/approvals/history?pageSize=100`, withSignal(signal)),
  /** Approval trail of one transaction, every submission oldest first. */
  trail: (transactionType: string, transactionId: string, signal?: AbortSignal) =>
    requestData<ApprovalInstance[]>(`${WORKFLOW}/approvals/by-transaction/${id(transactionType)}/${id(transactionId)}`, withSignal(signal)),
  approve: (instance: ApprovalInstance, comment: string | null) =>
    requestData<ApprovalInstance>(`${WORKFLOW}/approvals/${id(instance.id)}/approve`, { method: 'POST', body: { comment, rowVersion: instance.rowVersion } }),
  reject: (instance: ApprovalInstance, comment: string) =>
    requestData<ApprovalInstance>(`${WORKFLOW}/approvals/${id(instance.id)}/reject`, { method: 'POST', body: { comment, rowVersion: instance.rowVersion } }),
  /** Approves each item on its own (single-approval rules); the answer lists the outcome per item. */
  bulkApprove: (instances: readonly ApprovalInstance[], comment: string | null) =>
    requestData<BulkApprovalResult>(`${WORKFLOW}/approvals/bulk-approve`, {
      method: 'POST',
      body: { items: instances.map((i) => ({ instanceId: i.id, rowVersion: i.rowVersion })), comment },
    }),

  rules: (signal?: AbortSignal) => requestData<ApprovalRule[]>(`${WORKFLOW}/rules`, withSignal(signal)),
  createRule: (rule: ApprovalRuleRequest) => requestData<ApprovalRule>(`${WORKFLOW}/rules`, { method: 'POST', body: rule }),
  updateRule: (ruleId: string, rule: ApprovalRuleRequest, rowVersion: number) =>
    requestData<ApprovalRule>(`${WORKFLOW}/rules/${id(ruleId)}`, { method: 'PUT', body: { rule, rowVersion } }),
  setRuleActive: (rule: ApprovalRule, active: boolean) =>
    requestData<ApprovalRule>(`${WORKFLOW}/rules/${id(rule.id)}/${active ? 'reactivate' : 'deactivate'}`, { method: 'POST', body: { rowVersion: rule.rowVersion } }),
  roles: (signal?: AbortSignal) => requestData<ApproverRole[]>(`${WORKFLOW}/roles`, withSignal(signal)),
};
