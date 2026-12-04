import { DatePicker, Tag } from 'antd';
import dayjs from 'dayjs';
import { datePattern, formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { formatAmount } from '../../models/amountFormat';
import { RECONCILIATION_STATUS_VIEW, type ReconciliationRow, type ReconciliationSummary } from '../../models/reconciliationModels';

/** Columns of a bank account's reconciliation list (latest first). */
export const RECONCILIATION_LIST_COLUMNS = [
  { key: 'date', title: 'Statement date', width: 140, render: (_: unknown, r: ReconciliationSummary) => <b>{formatAccountingDate(r.statementDate)}</b> },
  { key: 'balance', title: 'Statement balance', width: 170, align: 'right' as const, render: (_: unknown, r: ReconciliationSummary) => formatAmount(r.statementBalance) },
  {
    key: 'status', title: 'Status', width: 130,
    render: (_: unknown, r: ReconciliationSummary) => <Tag color={RECONCILIATION_STATUS_VIEW[r.status].color}>{RECONCILIATION_STATUS_VIEW[r.status].label}</Tag>,
  },
  { key: 'uncleared', title: 'Uncleared', width: 150, align: 'right' as const, responsive: ['md' as const], render: (_: unknown, r: ReconciliationSummary) => formatAmount(r.unclearedTotal) },
  { key: 'completed', title: 'Completed', width: 180, responsive: ['lg' as const], render: (_: unknown, r: ReconciliationSummary) => (r.completedAt ? formatDateTime(r.completedAt) : '—') },
];

interface RowColumnOptions {
  readonly ticks: ReadonlyMap<string, string>;
  readonly editable: boolean;
  readonly statementDate: string;
  readonly onClearedDate: (glEntryId: string, date: string) => void;
}

/** Cleared date: a date picker for ticked rows while editable (posting date … statement date), else the stored date. */
function clearedDateCell(row: ReconciliationRow, options: RowColumnOptions) {
  const date = options.ticks.get(row.glEntryId);
  if (!date) return <span className="text-ink-muted">—</span>;
  if (!options.editable) return formatAccountingDate(date);
  return (
    <DatePicker size="small" allowClear={false} format={datePattern()} value={dayjs(date)} aria-label={`Cleared date of ${row.journalNumber}`}
      disabledDate={(d) => d.isBefore(dayjs(row.postingDate), 'day') || d.isAfter(dayjs(options.statementDate), 'day')}
      onChange={(d) => d && options.onClearedDate(row.glEntryId, d.format('YYYY-MM-DD'))} />
  );
}

/** Columns of the GL rows a reconciliation may tick. */
export function reconciliationRowColumns(options: RowColumnOptions) {
  return [
    { key: 'date', title: 'Date', width: 110, render: (_: unknown, r: ReconciliationRow) => formatAccountingDate(r.postingDate) },
    { key: 'number', title: 'Number', width: 170, render: (_: unknown, r: ReconciliationRow) => r.journalNumber },
    { key: 'description', title: 'Description', ellipsis: true, responsive: ['md' as const], render: (_: unknown, r: ReconciliationRow) => r.description },
    { key: 'debit', title: 'Receipts', width: 120, align: 'right' as const, render: (_: unknown, r: ReconciliationRow) => formatAmount(r.debit || null) },
    { key: 'credit', title: 'Payments', width: 120, align: 'right' as const, render: (_: unknown, r: ReconciliationRow) => formatAmount(r.credit || null) },
    { key: 'cleared', title: 'Cleared on statement', width: 170, render: (_: unknown, r: ReconciliationRow) => clearedDateCell(r, options) },
  ];
}
