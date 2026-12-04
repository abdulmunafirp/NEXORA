import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { ROLE_COLUMNS, ROLE_EXPORT_COLUMNS } from '../components/roleColumns';
import { RolePermissions } from '../models/rolePermissions';
import { roleService } from '../services/roleService';
import { useRoleList } from './useRoleData';
/** State of the role list: the whole list (loaded once), the table query applied in the browser, and the export. */
export function useRolesTable() {
  const list = useRoleList();
  const { query, setQuery, reset } = useTableQuery();
  const { page } = useClientTable(list.state.data, ROLE_COLUMNS, query);
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const enabled = usePermissions().has(RolePermissions.export);
  const exporter = useTableExport({
    title: 'Roles',
    fileName: 'roles',
    columns: ROLE_EXPORT_COLUMNS,
    fetchRows: async () => applyQueryToExport(await roleService.export(), ROLE_EXPORT_COLUMNS, query),
    criteria: describeCriteria(query, ROLE_COLUMNS),
    generatedBy,
    enabled,
  });
  return { list, page, query, setQuery, reset, exporter };
}
