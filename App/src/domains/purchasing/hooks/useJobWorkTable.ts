import type { PagedResult } from '@/shared/api/apiTypes';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery, type DataColumn, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';

interface JobWorkTableSource<T> {
  readonly title: string;
  readonly fileName: string;
  readonly columns: readonly DataColumn<T>[];
  readonly list: (query: TableQuery, signal?: AbortSignal) => Promise<PagedResult<T>>;
  readonly export: (query: TableQuery) => Promise<ExportResult<T>>;
}

/** A server-paged job-work list with its audited export (purchasing.jobwork.export); `version` reloads it after a change. */
export function useJobWorkTable<T>(source: JobWorkTableSource<T>, exportPermission: string, version: number) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => source.list(query, signal), [query, version]);
  const exporter = useTableExport({
    title: source.title, fileName: source.fileName, columns: source.columns,
    fetchRows: () => source.export(query),
    criteria: describeCriteria(query, source.columns),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(exportPermission),
  });
  return { query, setQuery, reset, list, exporter };
}
