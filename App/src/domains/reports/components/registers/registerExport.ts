import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { ExportCell, ExportTable } from '../../hooks/useReportExport';
import { formatSideAmount, formatStatementAmount } from '../../models/reportFormat';
import type { JournalRegister, RegisterRow, TransactionSummary, VoucherRegister, VoucherRow } from '../../models/registerModels';

const date = (value: string | null) => (value ? formatAccountingDate(value) : null);
const status = (r: { readonly status: string; readonly reversedByNumber: string | null }) => (r.reversedByNumber ? `${r.status} by ${r.reversedByNumber}` : r.status);

/** Journal register: every journal of the range (all pages) and a totals row. */
export function journalRegisterExport(register: JournalRegister, rows: readonly RegisterRow[]): ExportTable {
  const headers = ['Date', 'Number', 'Type', 'Class', 'Narration', 'Branch', 'Source', 'Posted by', 'Status', 'Reverses', 'Debit', 'Credit'];
  const body: ExportCell[][] = rows.map((r) => [
    date(r.date), r.number, r.type, r.journalClass, r.narration, r.headerUnitCode, r.sourceDocumentType ? `${r.sourceModule} / ${r.sourceDocumentType}` : r.sourceModule, r.postedBy, status(r),
    r.reversalOfNumber, r.debit, r.credit,
  ]);
  const totals: ExportCell[] = ['Total', `${register.journals.totalCount} journals`, null, null, null, null, null, null, null, null, register.totalDebit, register.totalCredit];
  return { headers, rows: [...body, totals], notes: [], formatNumber: formatSideAmount };
}

/** Voucher register: every voucher (all pages), then the totals per bank / cash account and type. */
export function voucherRegisterExport(register: VoucherRegister, rows: readonly VoucherRow[]): ExportTable {
  const headers = ['Date', 'Number', 'Type', 'Mode', 'Bank / cash account', 'Counter account', 'Instrument', 'Instrument date', 'Payee', 'Party', 'Narration', 'Status', 'Amount'];
  const body: ExportCell[][] = rows.map((r) => [
    date(r.date), r.number, r.type, r.mode, r.bankAccountName, r.counterBankAccountName, r.instrumentNo, date(r.instrumentDate), r.payee, r.partyName, r.narration, status(r), r.amount,
  ]);
  const blank = (label: string, amount: number | null): ExportCell[] => [label, null, null, null, null, null, null, null, null, null, null, null, amount];
  const totals: ExportCell[][] = register.totals.map((t) => [null, `${t.count} vouchers`, t.type, null, t.bankAccountName ?? 'No account', null, null, null, null, null, null, 'Total', t.amount]);
  return { headers, rows: [...body, ...totals, blank('Total receipts', register.totalReceipts), blank('Total payments', register.totalPayments)], notes: [], formatNumber: formatSideAmount };
}

/** Transaction summary: one row per group (and second group) and the totals. */
export function summaryExport(summary: TransactionSummary, groupLabel: string, thenLabel: string | null): ExportTable {
  const headers = [groupLabel, ...(thenLabel ? [thenLabel] : []), 'Lines', 'Debit', 'Credit', 'Net'];
  const row = (label: string | null, then: string | null, lines: number, debit: number, credit: number): ExportCell[] =>
    [label, ...(thenLabel ? [then] : []), String(lines), debit, credit, debit - credit];
  const rows = summary.rows.map((r) => row(r.label, r.thenLabel, r.lines, r.debit, r.credit));
  return { headers, rows: [...rows, row('Total', null, summary.lines, summary.debit, summary.credit)], notes: [], formatNumber: formatStatementAmount };
}
