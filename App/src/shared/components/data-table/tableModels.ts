import type { Breakpoint } from 'antd';
import type { ReactNode } from 'react';

/** Sort direction as sent to the API (`sortDirection`). */
export type SortDirection = 'asc' | 'desc';

export interface TableSort {
  /** Column key (server: the `sortBy` value). */
  readonly field: string;
  readonly direction: SortDirection;
}

/**
 * Everything a data table can be asked for: page, table search, column searches, column filters and sort. Server tables
 * send it as query parameters; client tables apply it in memory. Keys are column keys.
 */
export interface TableQuery {
  readonly pageNumber: number;
  readonly pageSize: number;
  readonly search: string;
  readonly columnSearch: Readonly<Record<string, string>>;
  readonly filters: Readonly<Record<string, string>>;
  readonly sort: TableSort | null;
}

export interface FilterOption {
  readonly label: string;
  readonly value: string;
}

/**
 * One column, written once per table: it drives the screen (title, render, sorting, column search, filter) and the
 * export (title and `exportValue`, so CSV/PDF show the same text as the screen).
 */
export interface DataColumn<T> {
  /** Unique key; for server tables also the API field name (`sortBy`, column-search and filter parameter). */
  readonly key: string;
  readonly title: string;
  /** Raw value used for client-side sorting, searching and filtering. */
  readonly value: (row: T) => unknown;
  /** Text shown in exports (default: the raw value as text). */
  readonly exportValue?: (row: T) => string;
  /** Cell content on screen (default: the export text). */
  readonly render?: (row: T) => ReactNode;
  readonly sortable?: boolean;
  /** Shows a search box in the column header. */
  readonly searchable?: boolean;
  /** Shows a single-choice filter in the column header. */
  readonly filterOptions?: readonly FilterOption[];
  readonly width?: number;
  readonly ellipsis?: boolean;
  readonly responsive?: Breakpoint[];
  /** Leave the column out of exports (e.g. action buttons). */
  readonly exportable?: boolean;
}

/** Result of an export endpoint: every matching row up to the server's cap. */
export interface ExportResult<T> {
  readonly rows: readonly T[];
  readonly totalCount: number;
  readonly truncated: boolean;
  readonly maxRows: number;
}

export type ExportFormat = 'csv' | 'pdf';

export const PAGE_SIZE_OPTIONS = [10, 20, 50, 100] as const;
export const DEFAULT_PAGE_SIZE = 20;

/** A query on page 1 with no search, filter or sort beyond the given defaults. */
export function initialTableQuery(overrides: Partial<TableQuery> = {}): TableQuery {
  return { pageNumber: 1, pageSize: DEFAULT_PAGE_SIZE, search: '', columnSearch: {}, filters: {}, sort: null, ...overrides };
}

/** Number of active search terms and filters (shown next to "Clear filters"). */
export function activeCriteriaCount(query: TableQuery): number {
  const searches = Object.values(query.columnSearch).filter((v) => v.trim() !== '').length;
  const filters = Object.values(query.filters).filter((v) => v !== '').length;
  return searches + filters + (query.search.trim() ? 1 : 0);
}
