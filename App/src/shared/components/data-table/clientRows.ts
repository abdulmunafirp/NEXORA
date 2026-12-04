import type { PagedResult } from '@/shared/api/apiTypes';
import { cellText } from './tableQuery';
import type { DataColumn, ExportResult, TableQuery, TableSort } from './tableModels';

const collator = new Intl.Collator(undefined, { sensitivity: 'base', numeric: true });

function isEmpty(value: unknown): boolean {
  return value === null || value === undefined || value === '';
}

/** Compares two raw values: numbers and booleans numerically, everything else as text; empty values sort last. */
export function compareValues(a: unknown, b: unknown): number {
  if (isEmpty(a) || isEmpty(b)) {
    return Number(isEmpty(a)) - Number(isEmpty(b));
  }
  if ((typeof a === 'number' || typeof a === 'boolean') && typeof b === typeof a) {
    return Number(a) - Number(b);
  }
  return collator.compare(String(a), String(b));
}

function includesText(text: string, term: string): boolean {
  return text.toLocaleLowerCase().includes(term.toLocaleLowerCase());
}

/** Rows matching the table search (any column), every column search and every column filter. */
export function filterRows<T>(rows: readonly T[], columns: readonly DataColumn<T>[], query: TableQuery): T[] {
  const term = query.search.trim();
  const searches = Object.entries(query.columnSearch).filter(([, v]) => v.trim() !== '');
  const filters = Object.entries(query.filters).filter(([, v]) => v !== '');
  const byKey = new Map(columns.map((c) => [c.key, c]));
  return rows.filter((row) => {
    if (term && !columns.some((c) => includesText(cellText(c, row), term))) return false;
    if (searches.some(([key, v]) => !includesText(cellText(byKey.get(key)!, row), v.trim()))) return false;
    return filters.every(([key, v]) => String(byKey.get(key)?.value(row) ?? '') === v);
  });
}

/** A sorted copy (stable: equal keys keep their original order). */
export function sortRows<T>(rows: readonly T[], columns: readonly DataColumn<T>[], sort: TableSort | null): T[] {
  const column = sort ? columns.find((c) => c.key === sort.field) : undefined;
  if (!sort || !column) {
    return [...rows];
  }
  const sign = sort.direction === 'asc' ? 1 : -1;
  return rows
    .map((row, index) => ({ row, index }))
    .sort((a, b) => sign * compareValues(column.value(a.row), column.value(b.row)) || a.index - b.index)
    .map((entry) => entry.row);
}

/**
 * Client tables: the complete list from an export endpoint, narrowed and ordered like the screen (search, column
 * searches, filters, sort), so the file contains exactly what the user is looking at.
 */
export function applyQueryToExport<T>(result: ExportResult<T>, columns: readonly DataColumn<T>[], query: TableQuery): ExportResult<T> {
  const rows = sortRows(filterRows(result.rows, columns, query), columns, query.sort);
  return { ...result, rows, totalCount: result.truncated ? result.totalCount : rows.length };
}

/** One page of already filtered and sorted rows. */
export function pageRows<T>(rows: readonly T[], query: TableQuery): PagedResult<T> {
  const start = (query.pageNumber - 1) * query.pageSize;
  return {
    items: rows.slice(start, start + query.pageSize),
    pageNumber: query.pageNumber,
    pageSize: query.pageSize,
    totalCount: rows.length,
    totalPages: Math.ceil(rows.length / query.pageSize),
  };
}
