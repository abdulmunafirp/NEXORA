/**
 * Common data table (Phase1_DataTable_Plan.md §4.1): fixed header, pagination, sorting, column search, column filters,
 * table search and CSV/PDF export. Server tables pass the query to their service (`toListParams`/`toCriteriaParams`);
 * client tables apply it with `useClientTable`.
 */
export { DataTable, type DataTableProps, type ExpandedRowConfig, type RowSelectionConfig } from './DataTable';
export type { TableExportControl } from './DataTableToolbar';
export { ACTIVE_FILTER_OPTIONS, activeColumn } from './activeColumn';
export { applyQueryToExport, filterRows, sortRows } from './clientRows';
export {
  activeCriteriaCount,
  initialTableQuery,
  type DataColumn,
  type ExportFormat,
  type ExportResult,
  type FilterOption,
  type SortDirection,
  type TableQuery,
  type TableSort,
} from './tableModels';
export { cellText, describeCriteria, toCriteriaParams, toListParams } from './tableQuery';
export { downloadFile, exportFileName } from './export/downloadFile';
export { useClientTable, useTableQuery } from './useTableQuery';
export { useTableExport, type TableExportOptions } from './useTableExport';
