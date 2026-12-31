import { useAuth } from '@/domains/authentication/hooks/authContext';
import {
  applyQueryToExport, describeCriteria, useClientTable, useTableExport, useTableQuery, type DataColumn, type ExportResult,
} from '@/shared/components/data-table';

interface InventoryListOptions<T> {
  readonly rows: readonly T[] | undefined;
  readonly columns: readonly DataColumn<T>[];
  readonly title: string;
  readonly fileName: string;
  /** The server's audited export; without it the loaded rows are exported. */
  readonly exportRows?: (() => Promise<ExportResult<T>>) | undefined;
}

/** Search, filter, sort and export of a list loaded whole (one company's masters are small). */
export function useInventoryList<T>({ rows, columns, title, fileName, exportRows }: InventoryListOptions<T>) {
  const { query, setQuery, reset } = useTableQuery();
  const { page, matching } = useClientTable(rows, columns, query);
  const local = (): Promise<ExportResult<T>> => Promise.resolve({ rows: matching, totalCount: matching.length, truncated: false, maxRows: matching.length });
  const exporter = useTableExport({
    title, fileName, columns,
    fetchRows: async () => applyQueryToExport(await (exportRows ?? local)(), columns, query),
    criteria: describeCriteria(query, columns),
    generatedBy: useAuth().session?.claims.displayName ?? '', enabled: true,
  });
  return { query, setQuery, reset, page, exporter };
}
