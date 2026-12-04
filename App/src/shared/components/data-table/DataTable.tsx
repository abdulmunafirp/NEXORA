import { Table, type TablePaginationConfig, type TableProps } from 'antd';
import { useMemo, type KeyboardEvent, type ReactNode } from 'react';
import type { PagedResult } from '@/shared/api/apiTypes';
import { useDisplayPreferences } from '@/shared/formatting/displayPreferencesContext';
import { useViewport } from '@/shared/layout/useViewport';
import { DataTableToolbar, type TableExportControl } from './DataTableToolbar';
import { TABLE_BODY_MAX_HEIGHT } from './tableLayout';
import { SERIAL_COLUMN_WIDTH, serialColumn, toAntColumns } from './toAntColumns';
import { activeCriteriaCount, PAGE_SIZE_OPTIONS, type DataColumn, type TableQuery } from './tableModels';
import { readFilters, readSort, withCriteria } from './tableQuery';

export interface DataTableProps<T> {
  readonly rowKey: (row: T) => string;
  readonly columns: readonly DataColumn<T>[];
  /** The visible page (server: the API's page; client: from `useClientTable`). */
  readonly page: PagedResult<T> | undefined;
  readonly loading: boolean;
  readonly query: TableQuery;
  readonly onQueryChange: (query: TableQuery) => void;
  /** Back to the initial query (clears search, column searches, filters and sort). */
  readonly onReset: () => void;
  readonly searchPlaceholder?: string;
  readonly onRowClick?: (row: T) => void;
  /** Export menu; omit when the user has no export permission. */
  readonly exporter?: TableExportControl | undefined;
  /** Page-specific toolbar content (e.g. a "New" button). */
  readonly toolbarExtra?: ReactNode;
  /** Minimum table width before it scrolls horizontally. */
  readonly scrollX?: number;
  readonly emptyText?: string;
  /** Expandable rows driven by the page (e.g. a row button): which rows are open and what each shows. */
  readonly expandedRow?: ExpandedRowConfig<T>;
  /** Checkbox row selection driven by the page (e.g. bulk actions); omit for tables without selection. */
  readonly selection?: RowSelectionConfig<T>;
}

/** Controlled checkbox selection: the page owns the selected keys; `isSelectable` disables rows that cannot be chosen. */
export interface RowSelectionConfig<T> {
  readonly selectedKeys: readonly string[];
  readonly onChange: (keys: string[]) => void;
  readonly isSelectable?: (row: T) => boolean;
}

/** Selection column; a click on a checkbox never opens the row. */
function rowSelection<T>(config: RowSelectionConfig<T>): NonNullable<TableProps<T>['rowSelection']> {
  return {
    selectedRowKeys: [...config.selectedKeys],
    onChange: (keys) => config.onChange(keys.map(String)),
    getCheckboxProps: (row: T) => ({ disabled: config.isSelectable ? !config.isSelectable(row) : false }),
    renderCell: (_checked, _row, _index, node) => <span onClick={(event) => event.stopPropagation()}>{node}</span>,
    columnWidth: 44,
    fixed: true,
  };
}

/** Controlled row expansion using Ant Design's expandable rows; the page owns the open keys, no expand-icon column. */
export interface ExpandedRowConfig<T> {
  readonly keys: readonly string[];
  readonly render: (row: T) => ReactNode;
}

function expandable<T>(config: ExpandedRowConfig<T>): NonNullable<TableProps<T>['expandable']> {
  return { expandedRowKeys: [...config.keys], expandedRowRender: config.render, showExpandColumn: false };
}

/** Pagination; on phones it is compact (small buttons, fewer page links) but keeps the page-size choice and totals. */
function pagination<T>(page: PagedResult<T> | undefined, query: TableQuery, mobile: boolean): TablePaginationConfig {
  return {
    current: query.pageNumber,
    pageSize: query.pageSize,
    total: page?.totalCount ?? 0,
    size: mobile ? 'small' : 'medium',
    showLessItems: mobile,
    showSizeChanger: true,
    pageSizeOptions: PAGE_SIZE_OPTIONS.map(String),
    showTotal: (total, [from, to]) => (total === 0 ? 'No rows' : `${from}–${to} of ${total}`),
  };
}

/** A row that opens on click and, for keyboard users, on Enter (rows are focusable). */
function clickableRow<T>(row: T, onRowClick: (row: T) => void) {
  return {
    onClick: () => onRowClick(row),
    onKeyDown: (event: KeyboardEvent) => { if (event.key === 'Enter') onRowClick(row); },
    tabIndex: 0,
    className: 'cursor-pointer',
  };
}

/** Turns Ant Design's change event into a new query: paging keeps the criteria, sorting/filtering restarts at page 1. */
function changeHandler<T>(props: DataTableProps<T>): NonNullable<TableProps<T>['onChange']> {
  return (paging, filters, sorter, extra) => {
    if (extra.action === 'paginate') {
      props.onQueryChange({ ...props.query, pageNumber: paging.current ?? 1, pageSize: paging.pageSize ?? props.query.pageSize });
      return;
    }
    const { columnSearch, filters: selected } = readFilters(props.columns, filters);
    props.onQueryChange(withCriteria(props.query, { columnSearch, filters: selected, sort: readSort(sorter) }));
  };
}

/**
 * The common NEXORA data table: header fixed while the page scrolls, pagination, column sorting, column search,
 * column filters, table search and CSV/PDF export. Presentation only – the query is owned by the page (server tables
 * load data with it, client tables use `useClientTable`).
 */
export function DataTable<T extends object>(props: DataTableProps<T>) {
  const { columns, query, page, onRowClick } = props;
  // Re-render the cells when the organisation's date format or time zone changes (next_step.md R5).
  const preferences = useDisplayPreferences()?.preferences;
  const { isMobile } = useViewport();
  const dataColumns = useMemo(() => toAntColumns(columns, query), [columns, query, preferences]); // eslint-disable-line react-hooks/exhaustive-deps
  // Serial numbers come from the page actually shown (not the requested one), so they never run ahead of loading data.
  const antColumns = useMemo(() => [serialColumn<T>(page), ...dataColumns], [page, dataColumns]);
  return (
    <div>
      <DataTableToolbar search={query.search} onSearch={(search) => props.onQueryChange(withCriteria(query, { search }))}
        searchPlaceholder={props.searchPlaceholder ?? 'Search'} activeCriteria={activeCriteriaCount(query)} onClear={props.onReset}
        exporter={props.exporter} extra={props.toolbarExtra} />
      <Table<T>
        rowKey={props.rowKey} size="middle" loading={props.loading} columns={antColumns} dataSource={page ? [...page.items] : []}
        pagination={pagination(page, query, isMobile)} onChange={changeHandler(props)} scroll={{ x: (props.scrollX ?? 720) + SERIAL_COLUMN_WIDTH, y: TABLE_BODY_MAX_HEIGHT }}
        locale={{ emptyText: props.emptyText ?? 'No matching rows' }}
        {...(props.expandedRow ? { expandable: expandable(props.expandedRow) } : {})}
        {...(props.selection ? { rowSelection: rowSelection(props.selection) } : {})}
        {...(onRowClick ? { onRow: (row: T) => clickableRow(row, onRowClick) } : {})}
      />
    </div>
  );
}
