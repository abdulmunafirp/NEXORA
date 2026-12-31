import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { RETURN_COLUMNS } from '../components/returns/returnColumns';
import { ReturnPermissions } from '../models/returnModels';
import { returnService } from '../services/returnService';

/** The server-paged return list with its audited export (purchasing.return.export); `version` reloads it after a change. */
export function useReturnsTable(version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => returnService.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: 'Purchase returns', fileName: 'purchasing-purchase-returns', columns: RETURN_COLUMNS,
    fetchRows: () => returnService.export(query),
    criteria: describeCriteria(query, RETURN_COLUMNS),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(ReturnPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}
