import type { PagedResult } from '@/shared/api/apiTypes';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { describeCriteria, useTableExport, useTableQuery, type DataColumn, type ExportResult, type TableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { StockPermissions } from '../models/stockModels';

interface ServerTableOptions<T> {
  readonly title: string;
  readonly fileName: string;
  readonly columns: readonly DataColumn<T>[];
  readonly load: (query: TableQuery, signal: AbortSignal) => Promise<PagedResult<T>>;
  readonly exportRows: (query: TableQuery) => Promise<ExportResult<T>>;
  /** Values that reload the list when they change (branch filter, incoming only). */
  readonly deps: readonly unknown[];
}

/** A server-paged stock list with its audited export (inventory.stock.export). */
export function useStockServerTable<T>({ title, fileName, columns, load, exportRows, deps }: ServerTableOptions<T>) {
  const { query, setQuery, reset } = useTableQuery();
  const list = useAsyncData((signal) => load(query, signal), [query, ...deps]);
  const exporter = useTableExport({
    title, fileName, columns,
    fetchRows: () => exportRows(query),
    criteria: describeCriteria(query, columns),
    generatedBy: useAuth().session?.claims.displayName ?? '',
    enabled: usePermissions().has(StockPermissions.export),
  });
  return { query, setQuery, reset, list, exporter };
}
