import { useCallback, useMemo, useState } from 'react';
import type { PagedResult } from '@/shared/api/apiTypes';
import { filterRows, pageRows, sortRows } from './clientRows';
import { initialTableQuery, type DataColumn, type TableQuery } from './tableModels';

/** Query state of one table (page, search, column searches, filters, sort) with a reset to the initial query. */
export function useTableQuery(initial: Partial<TableQuery> = {}) {
  const [start] = useState(() => initialTableQuery(initial));
  const [query, setQuery] = useState<TableQuery>(start);
  const reset = useCallback(() => setQuery({ ...start, pageSize: query.pageSize }), [start, query.pageSize]);
  return { query, setQuery, reset };
}

/**
 * Client mode: applies the query to a fully loaded list in memory. Returns the visible page and every matching row in
 * the current order (what an export of this table contains).
 */
export function useClientTable<T>(rows: readonly T[] | undefined, columns: readonly DataColumn<T>[], query: TableQuery) {
  const matching = useMemo(
    () => sortRows(filterRows(rows ?? [], columns, query), columns, query.sort),
    [rows, columns, query],
  );
  const page: PagedResult<T> = useMemo(() => pageRows(matching, query), [matching, query]);
  return { page, matching };
}
