import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import { toCriteriaParams, toListParams, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import type { AuditCriteria, AuditRecord, AuditRecordSummary, IntegrityCheckResult } from '../models/auditModels';

const AUDIT = '/api/v1/audit';

/** Filter-bar criteria added to the table's parameters (search, sort, category/outcome filters, paging). */
function withCriteria(params: URLSearchParams, criteria: AuditCriteria): string {
  for (const [name, value] of Object.entries(criteria)) {
    const text = String(value ?? '').trim();
    if (text) params.set(name, text);
  }
  return params.toString();
}

/**
 * Audit trail API (AuditTrail.md §1.3): read-only. The server limits results to the active organisation (and records
 * without organisation to System Administrators, S5-Q1) and audits every query and export itself.
 */
export const auditService = {
  search: (criteria: AuditCriteria, table: TableQuery, signal?: AbortSignal) =>
    requestData<PagedResult<AuditRecordSummary>>(`${AUDIT}/records?${withCriteria(toListParams(table), criteria)}`, signal ? { signal } : {}),
  /** Every visible record matching the same criteria (needs `audit.record.export`). */
  export: (criteria: AuditCriteria, table: TableQuery) =>
    requestData<ExportResult<AuditRecordSummary>>(`${AUDIT}/records/export?${withCriteria(toCriteriaParams(table), criteria)}`),
  get: (id: string, signal?: AbortSignal) => requestData<AuditRecord>(`${AUDIT}/records/${encodeURIComponent(id)}`, signal ? { signal } : {}),
  verifyIntegrity: (from: string, to: string) => requestData<IntegrityCheckResult>(`${AUDIT}/integrity-check`, { method: 'POST', body: { from, to } }),
};
