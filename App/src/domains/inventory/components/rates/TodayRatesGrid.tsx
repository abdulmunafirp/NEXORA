import { Table, Tag, type TableColumnsType } from 'antd';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { formatPercent, formatRate, type TodayRateRow } from '../../models/inventoryModels';

function rateCell(row: TodayRateRow) {
  if (row.missing) return <span className="font-semibold text-red-600">Missing</span>;
  return <span className="tabular-nums font-semibold">{formatRate(row.rate?.ratePerGram)}</span>;
}

function sourceCell(row: TodayRateRow) {
  if (!row.rate) return null;
  return row.rate.source === 'Manual' ? 'Entered' : 'Derived';
}

const COLUMNS: TableColumnsType<TodayRateRow> = [
  { key: 'metal', title: 'Metal', width: 90, render: (_, r) => <b>{r.metalCode}</b> },
  { key: 'purity', title: 'Purity', width: 160, render: (_, r) => <>{r.purityCode} {r.isRateBasis && <Tag color="gold">Basis</Tag>}</> },
  { key: 'percent', title: 'Purity %', width: 100, responsive: ['md'], render: (_, r) => formatPercent(r.purityPercent) },
  { key: 'rate', title: 'Rate / g', width: 150, render: (_, r) => rateCell(r) },
  { key: 'time', title: 'In force from', width: 180, responsive: ['md'], render: (_, r) => (r.rate ? formatDateTime(r.rate.effectiveAt) : '') },
  { key: 'source', title: 'Source', width: 100, responsive: ['lg'], render: (_, r) => sourceCell(r) },
  { key: 'pending', title: '', width: 160, render: (_, r) => (r.pending ? <Tag color="gold">Approval pending</Tag> : null) },
];

/** Today's rate of every active purity: the rate in force now, missing ones in red, pending entries marked (BoardRates.md §1.3). */
export function TodayRatesGrid({ rows }: { readonly rows: readonly TodayRateRow[] }) {
  return (
    <Table<TodayRateRow> rowKey={(r) => r.purityId} size="middle" pagination={false} dataSource={[...rows]} columns={COLUMNS} scroll={{ x: 640 }}
      locale={{ emptyText: 'No active purities: set up metals and purities first.' }} />
  );
}
