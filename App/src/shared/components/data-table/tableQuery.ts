import type { SorterResult } from 'antd/es/table/interface';
import type { DataColumn, TableQuery, TableSort } from './tableModels';

type AntFilters = Record<string, readonly (string | number | boolean | bigint)[] | null>;

/** Plain text of a cell: the export text when defined, otherwise the raw value ('' for empty, Yes/No for booleans). */
export function cellText<T>(column: DataColumn<T>, row: T): string {
  if (column.exportValue) {
    return column.exportValue(row);
  }
  const value = column.value(row);
  if (value === null || value === undefined) {
    return '';
  }
  if (typeof value === 'boolean') {
    return value ? 'Yes' : 'No';
  }
  return String(value);
}

function firstValue(values: AntFilters[string] | undefined): string {
  const first = values?.[0];
  return first === undefined || first === null ? '' : String(first);
}

/** Splits Ant Design's filter state into column searches and column filters, by column definition. */
export function readFilters<T>(columns: readonly DataColumn<T>[], filters: AntFilters) {
  const columnSearch: Record<string, string> = {};
  const selected: Record<string, string> = {};
  for (const column of columns) {
    const value = firstValue(filters[column.key]).trim();
    if (!value) continue;
    if (column.searchable) columnSearch[column.key] = value;
    else if (column.filterOptions) selected[column.key] = value;
  }
  return { columnSearch, filters: selected };
}

/** The sort Ant Design reports, as a TableSort (null when the column's sort was cleared). */
export function readSort<T>(sorter: SorterResult<T> | SorterResult<T>[]): TableSort | null {
  const single = Array.isArray(sorter) ? sorter[0] : sorter;
  if (!single?.order || single.columnKey === undefined) {
    return null;
  }
  return { field: String(single.columnKey), direction: single.order === 'descend' ? 'desc' : 'asc' };
}

/** A new query with changed criteria; always back on page 1 so the user never lands on an empty page. */
export function withCriteria(query: TableQuery, changes: Partial<Omit<TableQuery, 'pageNumber' | 'pageSize'>>): TableQuery {
  return { ...query, ...changes, pageNumber: 1 };
}

/**
 * Query parameters for a server table: `search`, one parameter per column search / filter (named after the column
 * key), `sortBy` and `sortDirection`. Paging parameters are added separately (export endpoints have none).
 */
export function toCriteriaParams(query: TableQuery): URLSearchParams {
  const params = new URLSearchParams();
  if (query.search.trim()) params.set('search', query.search.trim());
  for (const [key, value] of Object.entries({ ...query.columnSearch, ...query.filters })) {
    if (value.trim()) params.set(key, value.trim());
  }
  if (query.sort) {
    params.set('sortBy', query.sort.field);
    params.set('sortDirection', query.sort.direction);
  }
  return params;
}

/** Criteria plus `pageNumber`/`pageSize`, for the list request of a server table. */
export function toListParams(query: TableQuery): URLSearchParams {
  const params = toCriteriaParams(query);
  params.set('pageNumber', String(query.pageNumber));
  params.set('pageSize', String(query.pageSize));
  return params;
}

/** Human-readable summary of the active criteria, printed on PDF exports (e.g. "Search: smith · Status: Active"). */
export function describeCriteria<T>(query: TableQuery, columns: readonly DataColumn<T>[]): string {
  const titleOf = (key: string) => columns.find((c) => c.key === key)?.title ?? key;
  const labelOf = (key: string, value: string) => columns.find((c) => c.key === key)?.filterOptions?.find((o) => o.value === value)?.label ?? value;
  const parts = [
    ...(query.search.trim() ? [`Search: ${query.search.trim()}`] : []),
    ...Object.entries(query.columnSearch).filter(([, v]) => v.trim()).map(([k, v]) => `${titleOf(k)} contains: ${v.trim()}`),
    ...Object.entries(query.filters).filter(([, v]) => v).map(([k, v]) => `${titleOf(k)}: ${labelOf(k, v)}`),
    ...(query.sort ? [`Sorted by ${titleOf(query.sort.field)} (${query.sort.direction === 'asc' ? 'ascending' : 'descending'})`] : []),
  ];
  return parts.length > 0 ? parts.join(' · ') : 'All rows';
}
