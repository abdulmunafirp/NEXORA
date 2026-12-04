import { Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatStatementAmount } from '../../models/reportFormat';
import type { Ageing, AgeingItem, AgeingRow } from '../../models/registerModels';

const money = (value: number) => <span className="tabular-nums">{formatStatementAmount(value)}</span>;

const itemColumns: ColumnsType<AgeingItem> = [
  { key: 'journal', title: 'Journal', render: (_: unknown, i) => i.journalNumber },
  { key: 'kind', title: 'Kind', render: (_: unknown, i) => i.kind },
  { key: 'ref', title: 'Document', render: (_: unknown, i) => i.documentRef ?? '' },
  { key: 'date', title: 'Document date', render: (_: unknown, i) => formatAccountingDate(i.documentDate) },
  { key: 'due', title: 'Due date', render: (_: unknown, i) => formatAccountingDate(i.dueDate) },
  { key: 'days', title: 'Days', align: 'right', render: (_: unknown, i) => i.days },
  { key: 'bucket', title: 'Bucket', render: (_: unknown, i) => (i.unallocated ? <Tag color="blue">Unallocated</Tag> : i.bucket) },
  { key: 'open', title: 'Open amount', align: 'right', render: (_: unknown, i) => money(i.openAmount) },
];

/** Open items of a party / group (document, dates, days, bucket, open amount). */
export function AgeingItems({ items }: { readonly items: readonly AgeingItem[] }) {
  return <Table<AgeingItem> rowKey={(i) => i.id} size="small" pagination={false} columns={itemColumns} dataSource={items} scroll={{ x: 'max-content' }} />;
}

interface AgeingTableProps {
  readonly ageing: Ageing;
  readonly unallocatedLabel: string;
  /** Statement URL of a party row (grouping by party only). */
  readonly statement: ((partyId: string) => string) | null;
}

function LabelCell({ row, statement, total }: { readonly row: AgeingRow; readonly statement: AgeingTableProps['statement']; readonly total: boolean }) {
  if (total) return <b>Total</b>;
  return statement ? <Link to={statement(row.key)}>{row.label}</Link> : <>{row.label}</>;
}

function columns({ ageing, unallocatedLabel, statement }: AgeingTableProps): ColumnsType<AgeingRow> {
  return [
    { key: 'label', title: ageing.groupBy === 'party' ? 'Party' : 'Group', fixed: 'left', render: (_: unknown, r) => <LabelCell row={r} statement={statement} total={r === ageing.totals} /> },
    ...(ageing.groupBy === 'party' ? [{ key: 'category', title: 'Category', responsive: ['md' as const], render: (_: unknown, r: AgeingRow) => r.category ?? '' }] : []),
    ...ageing.bucketLabels.map((label, i) => ({ key: `b${i}`, title: label, align: 'right' as const, width: 120, render: (_: unknown, r: AgeingRow) => money(r.buckets[i] ?? 0) })),
    { key: 'unallocated', title: unallocatedLabel, align: 'right', width: 140, render: (_: unknown, r) => money(r.unallocated) },
    { key: 'balance', title: 'Balance', align: 'right', width: 140, render: (_: unknown, r) => <b className="tabular-nums">{formatStatementAmount(r.balance)}</b> },
  ];
}

/** Ageing rows by party / category / branch with bucket columns from the answer, unallocated and balance; totals row in bold. */
export function AgeingTable(props: AgeingTableProps) {
  const { ageing } = props;
  const expandable = ageing.rows.some((r) => r.items !== null)
    ? { expandedRowRender: (r: AgeingRow) => <AgeingItems items={r.items ?? []} />, rowExpandable: (r: AgeingRow) => (r.items?.length ?? 0) > 0 }
    : undefined;
  return (
    <Table<AgeingRow> rowKey={(r) => (r === ageing.totals ? 'total' : r.key)} size="small" pagination={false} sticky scroll={{ x: 'max-content' }} columns={columns(props)}
      dataSource={[...ageing.rows, ageing.totals]} rowClassName={(r) => (r === ageing.totals ? 'font-semibold' : '')} {...(expandable ? { expandable } : {})} />
  );
}
