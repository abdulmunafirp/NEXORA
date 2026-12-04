import { Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router';
import { formatBalance, formatSideAmount } from '../../models/reportFormat';
import type { ReportTrialBalance, ReportTrialBalanceRow } from '../../models/reportModels';
import { branchesOf, branchNet, sidesOf, type Side } from './trialBalanceRows';

function NameCell({ row, drill }: { readonly row: ReportTrialBalanceRow; readonly drill: (accountId: string) => string }) {
  const name = row.isGroup ? <Typography.Text strong>{row.name}</Typography.Text> : <Link to={drill(row.id)}>{row.name}</Link>;
  return (
    <span className={row.isOpeningDifference ? 'text-amber-700' : ''}>
      {name}{!row.active && <Tag className="ml-2">inactive</Tag>}{row.isUnsynchronised && <Tag className="ml-2">not synchronised</Tag>}
      {row.isOpeningDifference && <Tag color="gold" className="ml-2">opening difference</Tag>}
    </span>
  );
}

function columns(tb: ReportTrialBalance, drill: (accountId: string) => string): ColumnsType<ReportTrialBalanceRow> {
  const amount = (key: Side) => (_: unknown, r: ReportTrialBalanceRow) => <span className="tabular-nums">{formatSideAmount(r[key])}</span>;
  return [
    { key: 'code', title: 'Code', width: 120, fixed: 'left', render: (_: unknown, r) => r.code },
    { key: 'name', title: 'Name', render: (_: unknown, r) => (r === tb.totals ? <b>{r.name}</b> : <NameCell row={r} drill={drill} />) },
    ...sidesOf(tb).map((s) => ({ key: s.key, title: s.title, align: 'right' as const, width: 140, render: amount(s.key) })),
    ...branchesOf(tb).map((b) => ({
      key: `unit-${b.unitId}`, title: `${b.code} closing`, align: 'right' as const, width: 150,
      render: (_: unknown, r: ReportTrialBalanceRow) => <span className="tabular-nums">{formatBalance(branchNet(r, b.unitId))}</span>,
    })),
  ];
}

/** Trial balance rows with the totals row in bold; account names open the Account Ledger (W3). */
export function TrialBalanceTable({ tb, drill }: { readonly tb: ReportTrialBalance; readonly drill: (accountId: string) => string }) {
  return (
    <Table<ReportTrialBalanceRow> rowKey={(r) => (r === tb.totals ? 'totals' : r.id)} size="small" pagination={false} sticky scroll={{ x: 'max-content' }}
      columns={columns(tb, drill)} dataSource={[...tb.rows, tb.totals]} rowClassName={(r) => (r === tb.totals ? 'font-semibold' : '')} />
  );
}
