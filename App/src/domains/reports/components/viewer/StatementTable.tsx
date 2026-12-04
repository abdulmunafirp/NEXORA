import { Alert, Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router';
import { formatStatementAmount, formatVariancePercent } from '../../models/reportFormat';
import type { StatementReport } from '../../models/reportModels';
import { branchColumns, statementRows, type BranchColumn, type StatementRow } from './statementRows';

const STRONG_KINDS = new Set(['Total', 'NetProfit', 'Check', 'CashMovement']);

const amount = (value: number | null, flagged = false) => (
  <span className={`tabular-nums ${flagged ? 'font-semibold text-red-600' : ''}`}>{formatStatementAmount(value)}</span>
);

function LabelCell({ row, drill }: { readonly row: StatementRow; readonly drill: (accountId: string) => string }) {
  const style = { paddingLeft: `${Math.max(0, row.depth - 1) * 16}px` };
  if (row.accountId) {
    return <span style={style}><Link to={drill(row.accountId)}>{row.label}</Link>{row.unsynchronised && <Tag className="ml-2">not synchronised</Tag>}</span>;
  }
  const strong = row.kind === 'Heading' || STRONG_KINDS.has(row.kind);
  return (
    <span style={style} className={row.flagged ? 'text-red-600' : ''}>
      {strong ? <Typography.Text strong>{row.label}</Typography.Text> : row.label}
      {row.kind === 'CurrentProfit' && <Tag color="gold" className="ml-2">not yet closed</Tag>}
    </span>
  );
}

function branchCols(branches: readonly BranchColumn[]): ColumnsType<StatementRow> {
  return branches.map((b) => ({
    key: `unit-${b.unitId}`, title: b.code, align: 'right' as const, width: 140, render: (_: unknown, r: StatementRow) => amount(r.amount === null ? null : (r.branches.get(b.unitId) ?? 0)),
  }));
}

const COMPARATIVE_COLUMNS: ColumnsType<StatementRow> = [
  { key: 'comparative', title: 'Comparative', align: 'right', width: 150, render: (_: unknown, r: StatementRow) => amount(r.comparative) },
  { key: 'variance', title: 'Variance', align: 'right', width: 150, render: (_: unknown, r: StatementRow) => amount(r.variance) },
  { key: 'percent', title: 'Variance %', align: 'right', width: 110, render: (_: unknown, r: StatementRow) => formatVariancePercent(r.variance, r.comparative) },
];

function columns(report: StatementReport, drill: (accountId: string) => string): ColumnsType<StatementRow> {
  const comparative = report.comparative?.available === true;
  return [
    { key: 'label', title: 'Line', render: (_: unknown, r: StatementRow) => <LabelCell row={r} drill={drill} /> },
    ...branchCols(branchColumns(report)),
    { key: 'amount', title: 'Amount', align: 'right', width: 160, render: (_: unknown, r: StatementRow) => amount(r.amount, r.flagged) },
    ...(comparative ? COMPARATIVE_COLUMNS : []),
  ];
}

/** "Comparative not available: <reason>" when the API had no comparable range (columns hidden). */
export function ComparativeNote({ report }: { readonly report: StatementReport }) {
  const comparative = report.comparative;
  if (!comparative || comparative.available) return null;
  return <Alert type="info" showIcon message={`Comparative not available: ${comparative.reason ?? 'no comparable range.'}`} />;
}

/** A statement in layout order: lines indented by depth, headings without amount, accounts expandable, branch and comparative columns. */
export function StatementTable({ report, drill }: { readonly report: StatementReport; readonly drill: (accountId: string) => string }) {
  return (
    <Table<StatementRow> rowKey={(r) => r.key} size="small" pagination={false} sticky scroll={{ x: 'max-content' }}
      columns={columns(report, drill)} dataSource={statementRows(report)} expandable={{ indentSize: 0 }} />
  );
}
