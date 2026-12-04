import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery, type TableQuery } from '@/shared/components/data-table';
import { AUDIT_COLUMNS } from '../components/auditColumns';
import { defaultFilterValues, describeFilterBar, toAuditCriteria, type AuditFilterValues } from '../models/auditFilters';
import { AuditPermissions, type AuditCriteria } from '../models/auditModels';
import { auditService } from '../services/auditService';
import { useAuditSearch } from './useAuditData';

const INITIAL = defaultFilterValues();
const NEWEST_FIRST = { sort: { field: 'occurredAt', direction: 'desc' as const } };

/** Export of the audit log with the same filter bar and table query (shown with `audit.record.export`). */
function useAuditExport(filters: AuditFilterValues, criteria: AuditCriteria, query: TableQuery) {
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const enabled = usePermissions().has(AuditPermissions.export);
  return useTableExport({
    title: 'Audit log',
    fileName: 'audit-log',
    columns: AUDIT_COLUMNS,
    fetchRows: () => auditService.export(criteria, query),
    criteria: `${describeFilterBar(filters)} · ${describeCriteria(query, AUDIT_COLUMNS)}`,
    generatedBy,
    enabled,
  });
}

/** State of the audit log: submitted filter bar (a new search starts on page 1), table query, loaded page and export. */
export function useAuditTable() {
  const [filters, setFilters] = useState<AuditFilterValues>(INITIAL);
  const [criteria, setCriteria] = useState(() => toAuditCriteria(INITIAL));
  const { query, setQuery, reset } = useTableQuery(NEWEST_FIRST);
  const search = useAuditSearch(criteria, query);
  const exporter = useAuditExport(filters, criteria, query);
  const submit = (values: AuditFilterValues) => {
    setFilters(values);
    setCriteria(toAuditCriteria(values));
    setQuery({ ...query, pageNumber: 1 });
  };
  return { initialFilters: INITIAL, filters, submit, query, setQuery, reset, search, exporter };
}
