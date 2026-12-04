import type { PagedResult } from '@/shared/api/apiTypes';
import { DataTable, type TableExportControl, type TableQuery } from '@/shared/components/data-table';
import type { AuditRecordSummary } from '../models/auditModels';
import { AUDIT_COLUMNS } from './auditColumns';

interface AuditTableProps {
  readonly page: PagedResult<AuditRecordSummary> | undefined;
  readonly loading: boolean;
  readonly query: TableQuery;
  readonly onQueryChange: (query: TableQuery) => void;
  readonly onReset: () => void;
  readonly onOpen: (id: string) => void;
  readonly exporter: TableExportControl | undefined;
}

/** Audit records, newest first by default (AuditTrail.md §1.5), sorted and filtered by the server. Click a row to see its values. */
export function AuditTable({ onOpen, ...table }: AuditTableProps) {
  return (
    <DataTable<AuditRecordSummary> {...table} rowKey={(r) => r.id} columns={AUDIT_COLUMNS} onRowClick={(r) => onOpen(r.id)}
      searchPlaceholder="Search summary, action, entity id or user" scrollX={1160} />
  );
}
