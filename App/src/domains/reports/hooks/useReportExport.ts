import { useCallback } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { downloadFile, exportFileName } from '@/shared/components/data-table';
import { toCsv } from '@/shared/components/data-table/export/csvWriter';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { logger } from '@/shared/logging/logger';
import type { PageOrientation } from '@/shared/pdf/pdfSettingsModel';
import { exportPermission, printPermission, REPORT_FAMILY, REPORT_TITLES, type ReportExportFormat, type ReportKey } from '../models/reportModels';
import { toLogParameters, type ReportParams } from '../models/reportParams';
import { reportService } from '../services/reportService';

/** A cell of an export: numbers stay unformatted in CSV (invariant decimal) and are formatted in the PDF. */
export type ExportCell = string | number | null;

/** The table of an export, built from the rows as shown (all pages for the ledgers). */
export interface ExportTable {
  readonly headers: readonly string[];
  readonly rows: readonly (readonly ExportCell[])[];
  /** Check / reconciliation notes printed under the title block. */
  readonly notes: readonly string[];
  /** Formats a number for the PDF / print. */
  readonly formatNumber: (value: number) => string;
}

export interface ReportExportOptions {
  readonly report: ReportKey;
  readonly params: ReportParams;
  readonly unitIds: readonly string[];
  readonly companyName: string;
  /** Parameters in words (range, branches, level …) and the "data as of" line. */
  readonly criteria: readonly string[];
  readonly orientation: PageOrientation;
  /** False while no report is shown. */
  readonly ready: boolean;
  readonly build: () => Promise<ExportTable>;
}

export interface ReportExportControl {
  readonly busy: boolean;
  readonly canExport: boolean;
  readonly canPrint: boolean;
  readonly run: (format: ReportExportFormat) => void;
}

function csvOf(options: ReportExportOptions, table: ExportTable, generatedBy: string): Blob {
  const text = (cell: ExportCell) => (cell === null ? '' : String(cell));
  const preamble = [[options.companyName], ...options.criteria.map((c) => [c]), [`Generated ${formatDateTime(new Date())} by ${generatedBy}`], ...table.notes.map((n) => [n]), []];
  return toCsv([REPORT_TITLES[options.report]], [...preamble, [...table.headers], ...table.rows.map((r) => r.map(text))]);
}

async function pdfOf(options: ReportExportOptions, table: ExportTable, generatedBy: string): Promise<Blob> {
  const { toPdf } = await import('@/shared/components/data-table/export/pdfWriter');
  const text = (cell: ExportCell) => (typeof cell === 'number' ? table.formatNumber(cell) : (cell ?? ''));
  const info = {
    exportKey: `reports.${options.report}`, title: REPORT_TITLES[options.report], criteria: options.criteria.join('\n'), generatedBy, generatedAt: new Date(),
    overrides: { page: { orientation: options.orientation } }, ...(table.notes.length > 0 ? { truncationNote: table.notes.join('\n') } : {}),
  };
  return toPdf(info, table.headers, table.rows.map((r) => r.map(text)));
}

/** Print = the PDF in a new tab for the browser's print dialog (§2.4 item 4). */
function openForPrint(blob: Blob): void {
  const url = URL.createObjectURL(blob);
  window.open(url, '_blank', 'noopener');
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/**
 * CSV / PDF / print of a report (§2.4): builds the table, asks `export-log` (permission, scope, size; audited), then writes
 * the file in the browser. The menu items are shown only with the family's export / print permission.
 */
export function useReportExport(options: ReportExportOptions): ReportExportControl {
  const { has } = usePermissions();
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const { run, busy } = useAction();
  const family = REPORT_FAMILY[options.report];
  const exportAs = useCallback((format: ReportExportFormat) => {
    void run(async () => {
      const table = await options.build();
      await reportService.exportLog(options.report, { format, parameters: toLogParameters(options.params), rowCount: table.rows.length, unitIds: options.unitIds });
      if (format === 'csv') downloadFile(csvOf(options, table, generatedBy), exportFileName(options.report, 'csv'));
      else if (format === 'pdf') downloadFile(await pdfOf(options, table, generatedBy), exportFileName(options.report, 'pdf'));
      else openForPrint(await pdfOf(options, table, generatedBy));
      logger.info('Report exported.', { report: options.report, format, rows: table.rows.length });
    }, { success: format === 'print' ? 'Print view opened.' : 'Export ready.' });
  }, [run, options, generatedBy]);
  return { busy, canExport: options.ready && has(exportPermission(family)), canPrint: options.ready && has(printPermission(family)), run: exportAs };
}
