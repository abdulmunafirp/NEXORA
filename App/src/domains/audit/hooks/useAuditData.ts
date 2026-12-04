import type { TableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { AuditCriteria } from '../models/auditModels';
import { auditService } from '../services/auditService';

/** One page of audit records for the submitted filter bar and the table query. */
export function useAuditSearch(criteria: AuditCriteria, table: TableQuery) {
  return useAsyncData((signal) => auditService.search(criteria, table, signal), [criteria, table]);
}

/** One record with its values (null while no record is open). */
export function useAuditRecord(id: string | null) {
  return useAsyncData((signal) => (id ? auditService.get(id, signal) : Promise.resolve(null)), [id]);
}
