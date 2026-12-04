import { App } from 'antd';
import { useCallback } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import { logger } from '@/shared/logging/logger';
import { toExportKey } from '@/shared/pdf/pdfSettingsMerge';
import type { PdfOverrides } from '@/shared/pdf/pdfSettingsModel';
import type { TableExportControl } from './DataTableToolbar';
import { toCsv } from './export/csvWriter';
import { downloadFile, exportFileName } from './export/downloadFile';
import { cellText } from './tableQuery';
import type { DataColumn, ExportFormat, ExportResult } from './tableModels';

export interface TableExportOptions<T> {
  /** Shown in the PDF heading, e.g. "Users". */
  readonly title: string;
  /** File name stem, e.g. "users". */
  readonly fileName: string;
  readonly columns: readonly DataColumn<T>[];
  /** Calls the export endpoint (through the domain service) with the table's current criteria. */
  readonly fetchRows: () => Promise<ExportResult<T>>;
  /** Active criteria in words (see `describeCriteria`), printed on the PDF. */
  readonly criteria: string;
  /** Name of the signed-in user, printed on the PDF. */
  readonly generatedBy: string;
  /** False when the user lacks the export permission: no export menu is shown. */
  readonly enabled: boolean;
  /**
   * PDF page/header settings this table prefers over the client defaults (e.g. portrait for a narrow table). The
   * client's `exports.<fileName>` entry in `pdf-settings.json` still overrides them.
   */
  readonly pdf?: PdfOverrides;
}

function toCells<T>(columns: readonly DataColumn<T>[], rows: readonly T[]) {
  const exported = columns.filter((c) => c.exportable !== false);
  return { headers: exported.map((c) => c.title), cells: rows.map((row) => exported.map((c) => cellText(c, row))) };
}

async function buildFile<T>(options: TableExportOptions<T>, result: ExportResult<T>, format: ExportFormat): Promise<Blob> {
  const { headers, cells } = toCells(options.columns, result.rows);
  if (format === 'csv') {
    return toCsv(headers, cells);
  }
  const { toPdf } = await import('./export/pdfWriter');
  const truncationNote = result.truncated ? `Only the first ${result.maxRows} of ${result.totalCount} matching rows are included.` : undefined;
  const info = { exportKey: toExportKey(options.fileName), title: options.title, criteria: options.criteria, generatedBy: options.generatedBy, generatedAt: new Date() };
  return toPdf({ ...info, truncationNote, overrides: options.pdf }, headers, cells);
}

/**
 * Export of a data table (DT-2): fetches every matching row from the export endpoint, writes CSV or PDF in the browser
 * and downloads it. Warns when the server cut the result off at its row limit. Returns undefined when not enabled.
 */
export function useTableExport<T>(options: TableExportOptions<T>): TableExportControl | undefined {
  const { message } = App.useApp();
  const { run, busy } = useAction();
  const exportAs = useCallback((format: ExportFormat) => {
    void run(async () => {
      const result = await options.fetchRows();
      downloadFile(await buildFile(options, result, format), exportFileName(options.fileName, format));
      logger.info('Table exported.', { table: options.fileName, format, rows: result.rows.length, truncated: result.truncated });
      if (result.truncated) {
        void message.warning(`Only the first ${result.maxRows} of ${result.totalCount} matching rows were exported. Narrow the filters to export the rest.`);
      }
    }, { success: 'Export ready.' });
  }, [run, options, message]);
  return options.enabled ? { busy, run: exportAs } : undefined;
}
