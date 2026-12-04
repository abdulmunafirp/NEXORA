import type { TableColumnsType } from 'antd';
import type { ColumnType } from 'antd/es/table';
import type { SortOrder } from 'antd/es/table/interface';
import { ColumnSearch, ColumnSearchIcon } from './ColumnSearch';
import { cellText } from './tableQuery';
import type { DataColumn, TableQuery } from './tableModels';

function sortOrder<T>(column: DataColumn<T>, query: TableQuery): SortOrder {
  if (query.sort?.field !== column.key) {
    return null;
  }
  return query.sort.direction === 'asc' ? 'ascend' : 'descend';
}

/** Header search box of a searchable column, controlled by the query. */
function searchProps<T>(column: DataColumn<T>, query: TableQuery): Partial<ColumnType<T>> {
  const value = query.columnSearch[column.key] ?? '';
  return {
    filterDropdown: (props) => <ColumnSearch {...props} title={column.title} />,
    filterIcon: () => <ColumnSearchIcon active={value !== ''} />,
    filteredValue: value ? [value] : null,
  };
}

/** Single-choice header filter of a column with options, controlled by the query. */
function filterProps<T>(column: DataColumn<T>, query: TableQuery): Partial<ColumnType<T>> {
  const value = query.filters[column.key] ?? '';
  return {
    filters: column.filterOptions?.map((o) => ({ text: o.label, value: o.value })) ?? [],
    filterMultiple: false,
    filteredValue: value ? [value] : null,
  };
}

function toAntColumn<T>(column: DataColumn<T>, query: TableQuery): ColumnType<T> {
  return {
    key: column.key,
    title: column.title,
    ...(column.width !== undefined ? { width: column.width } : {}),
    ...(column.ellipsis ? { ellipsis: true } : {}),
    ...(column.responsive ? { responsive: column.responsive } : {}),
    render: (_: unknown, row: T) => (column.render ? column.render(row) : cellText(column, row) || '—'),
    ...(column.sortable ? { sorter: true, sortOrder: sortOrder(column, query), showSorterTooltip: { title: `Sort by ${column.title.toLowerCase()}` } } : {}),
    ...(column.searchable ? searchProps(column, query) : {}),
    ...(column.filterOptions && !column.searchable ? filterProps(column, query) : {}),
  };
}

/** Width of the serial-number column, also added to the table's minimum scroll width. */
export const SERIAL_COLUMN_WIDTH = 64;

/**
 * Leading `#` column: the row's position across all pages, computed in the browser from the page being shown, so it
 * follows the current sort and continues across pages (page 2 of 10 starts at 11). Not sortable or filterable.
 */
export function serialColumn<T>(page: { readonly pageNumber: number; readonly pageSize: number } | undefined): ColumnType<T> {
  const offset = page ? (page.pageNumber - 1) * page.pageSize : 0;
  return {
    key: '__serial',
    title: '#',
    width: SERIAL_COLUMN_WIDTH,
    align: 'center',
    render: (_: unknown, _row: T, index: number) => offset + index + 1,
  };
}

/**
 * Ant Design columns whose sort and filter state is fully controlled by the query. Sorting and filtering are never
 * done by Ant Design itself (`sorter: true`, no `onFilter`): server tables ask the API, client tables use clientRows.
 */
export function toAntColumns<T>(columns: readonly DataColumn<T>[], query: TableQuery): TableColumnsType<T> {
  return columns.map((column) => toAntColumn(column, query));
}
