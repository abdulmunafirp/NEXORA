import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { ExportCell, ExportTable } from '../../hooks/useReportExport';
import { formatSideAmount } from '../../models/reportFormat';
import type { LedgerReport, LedgerReportAccount, LedgerReportLine } from '../../models/reportModels';

const EXPORT_HEADERS = ['Account', 'Date', 'Journal', 'Type', 'Description', 'Party', 'Document', 'Branch', 'Debit', 'Credit', 'Balance (Dr +)'];

function balanceRow(a: LedgerReportAccount, label: string, balance: number, debit: number | null, credit: number | null): ExportCell[] {
  return [`${a.code} ${a.name}`, null, null, null, label, null, null, null, debit, credit, balance];
}

function lineRow(a: LedgerReportAccount, l: LedgerReportLine): ExportCell[] {
  return [a.code, formatAccountingDate(l.postingDate), l.journalNumber, l.journalType, l.description, l.partyName, l.documentRef, l.unitCode, l.debit, l.credit, l.runningBalance];
}

/** Export table: per account its opening row, its lines and its closing row (every page of the answer). */
export function ledgerExport(report: LedgerReport, lines: readonly LedgerReportLine[], notes: readonly string[]): ExportTable {
  const rows = report.accounts.flatMap((a) => [
    balanceRow(a, 'Opening balance', a.openingBalance, null, null),
    ...lines.filter((l) => l.accountId === a.id).map((l) => lineRow(a, l)),
    balanceRow(a, 'Closing balance', a.closingBalance, a.totalDebit, a.totalCredit),
  ]);
  return { headers: EXPORT_HEADERS, rows, notes, formatNumber: formatSideAmount };
}
