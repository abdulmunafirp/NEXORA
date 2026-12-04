import type { PagedResult } from '@/shared/api/apiTypes';
import { DataTable, type DataColumn, type ExpandedRowConfig, type TableExportControl, type TableQuery } from '@/shared/components/data-table';
import type { RoleSummary } from '../models/roleModels';

interface RoleTableProps {
  /** Data columns plus the row-action column (see useRolesTable). */
  readonly columns: readonly DataColumn<RoleSummary>[];
  readonly page: PagedResult<RoleSummary>;
  readonly loading: boolean;
  readonly query: TableQuery;
  readonly onQueryChange: (query: TableQuery) => void;
  readonly onReset: () => void;
  readonly onOpen: (id: string) => void;
  readonly exporter: TableExportControl | undefined;
  /** Rows expanded by their Permissions button (see useRoleRowActions). */
  readonly expandedRow: ExpandedRowConfig<RoleSummary>;
}

/**
 * Role list (RolePermissionManagement.md §1.3), searched, filtered and sorted in the browser. Click a row to open the
 * role; its Permissions button expands the row to list the role's permissions.
 */
export function RoleTable({ onOpen, ...table }: RoleTableProps) {
  return (
    <DataTable<RoleSummary> {...table} rowKey={(r) => r.id} onRowClick={(r) => onOpen(r.id)}
      searchPlaceholder="Search code or name" scrollX={760} />
  );
}
