import { Table } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router';
import { formatStatementAmount } from '../../models/reportFormat';
import type { SummaryRow, TransactionSummary } from '../../models/registerModels';
import { Amount } from './registerCells';

interface SummaryTableProps {
  readonly summary: TransactionSummary;
  readonly groupLabel: string;
  readonly thenLabel: string | null;
  /** Account Ledger URL of an account group row (grouping by account only). */
  readonly drill: ((accountId: string) => string) | null;
}

function LabelCell({ row, drill, total }: { readonly row: SummaryRow; readonly drill: SummaryTableProps['drill']; readonly total: boolean }) {
  if (total) return <b>Total</b>;
  const label = row.label ?? '–';
  return drill && row.key ? <Link to={drill(row.key)}>{label}</Link> : <>{label}</>;
}

function columns({ groupLabel, thenLabel, drill }: Omit<SummaryTableProps, 'summary'>, totals: SummaryRow): ColumnsType<SummaryRow> {
  return [
    { key: 'group', title: groupLabel, render: (_: unknown, r) => <LabelCell row={r} drill={drill} total={r === totals} /> },
    ...(thenLabel ? [{ key: 'then', title: thenLabel, render: (_: unknown, r: SummaryRow) => r.thenLabel ?? '' }] : []),
    { key: 'lines', title: 'Lines', width: 90, align: 'right', render: (_: unknown, r) => r.lines },
    { key: 'debit', title: 'Debit', width: 140, align: 'right', render: (_: unknown, r) => <Amount value={r.debit} /> },
    { key: 'credit', title: 'Credit', width: 140, align: 'right', render: (_: unknown, r) => <Amount value={r.credit} /> },
    { key: 'net', title: 'Net (Dr − Cr)', width: 150, align: 'right', render: (_: unknown, r) => <span className="tabular-nums">{formatStatementAmount(r.net)}</span> },
  ];
}

/** Σ debit, credit, net and line count per group with the totals row in bold; account rows open the Account Ledger. */
export function SummaryTable({ summary, ...options }: SummaryTableProps) {
  const totals: SummaryRow = { key: null, label: 'Total', thenKey: null, thenLabel: null, lines: summary.lines, debit: summary.debit, credit: summary.credit, net: summary.debit - summary.credit };
  return (
    <Table<SummaryRow> rowKey={(r) => (r === totals ? 'total' : `${r.key ?? '-'}|${r.thenKey ?? '-'}`)} size="small" pagination={false} sticky scroll={{ x: 'max-content' }}
      columns={columns(options, totals)} dataSource={[...summary.rows, totals]} rowClassName={(r) => (r === totals ? 'font-semibold' : '')} />
  );
}
