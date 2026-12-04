import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { USER_COLUMNS } from '../components/userColumns';
import { UserPermissions } from '../models/userPermissions';
import { userService } from '../services/userService';
import { useUserList } from './useUserData';

/** State of the user list: server query, the loaded page and the export (shown with `admin.user.export`). */
export function useUsersTable() {
  const { query, setQuery, reset } = useTableQuery({ sort: { field: 'username', direction: 'asc' } });
  const list = useUserList(query);
  const { has } = usePermissions();
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const exporter = useTableExport({
    title: 'Users',
    fileName: 'users',
    columns: USER_COLUMNS,
    fetchRows: () => userService.export(query),
    criteria: describeCriteria(query, USER_COLUMNS),
    generatedBy,
    enabled: has(UserPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}
