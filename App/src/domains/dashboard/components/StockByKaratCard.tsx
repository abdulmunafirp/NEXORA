import { ArrowRightOutlined } from '@ant-design/icons';
import type { ApexOptions } from 'apexcharts';
import { Table, Typography } from 'antd';
import { Link } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import { toSearch } from '@/domains/reports/models/reportParams';
import { brandColors } from '@/shared/theme/theme';
import type { DashboardFilter, StockByKarat } from '../models/dashboardModels';
import { ApexChart } from './ApexChart';
import { ChartCard } from './ChartCard';
import { baseChartOptions, SERIES, SURFACE } from './chartTheme';

const code = (r: StockByKarat) => r.purityCode ?? 'No purity';

/** One horizontal bar of net weight per purity, one hue (identity is the axis name); the tooltip adds pieces, fine weight and value. */
function barOptions(rows: readonly StockByKarat[], costHidden: boolean): ApexOptions {
  const base = baseChartOptions();
  return {
    ...base,
    colors: [SERIES.first],
    plotOptions: { bar: { horizontal: true, borderRadius: 4, borderRadiusApplication: 'end', barHeight: '60%' } },
    stroke: { show: true, width: 2, colors: [SURFACE] },
    dataLabels: { enabled: true, formatter: (v: number) => formatWeight(v), offsetX: 8, style: { fontSize: '11px', fontWeight: 500, colors: [SURFACE] } },
    xaxis: { ...base.xaxis, categories: rows.map(code), labels: { ...base.xaxis?.labels, formatter: (v: string) => `${Math.round(Number(v)).toLocaleString('en-IN')} g` } },
    yaxis: { labels: { style: { colors: [brandColors.textSecondary], fontSize: '12px' } } },
    legend: { show: false },
    tooltip: { theme: 'light', shared: false, intersect: true, y: { formatter: (v: number, o: { dataPointIndex: number }) => tooltipText(rows[o.dataPointIndex], v, costHidden) } },
  };
}

function tooltipText(row: StockByKarat | undefined, net: number, costHidden: boolean): string {
  if (!row) return formatWeight(net);
  const value = costHidden || row.value === null ? '' : ` · value ${formatAmount(row.value)}`;
  return `${formatWeight(net)} net · ${formatWeight(row.fineWeight)} fine · ${row.pieces} pcs${value}`;
}

function KaratTable({ rows, costHidden }: { readonly rows: readonly StockByKarat[]; readonly costHidden: boolean }) {
  const columns = [
    { key: 'purity', title: 'Purity', render: (_: unknown, r: StockByKarat) => code(r) },
    { key: 'pieces', title: 'Pieces', align: 'right' as const, render: (_: unknown, r: StockByKarat) => r.pieces },
    { key: 'net', title: 'Net weight', align: 'right' as const, render: (_: unknown, r: StockByKarat) => formatWeight(r.netWeight) },
    { key: 'fine', title: 'Fine weight', align: 'right' as const, render: (_: unknown, r: StockByKarat) => formatWeight(r.fineWeight) },
    ...(costHidden ? [] : [{ key: 'value', title: 'Value', align: 'right' as const, render: (_: unknown, r: StockByKarat) => (r.value === null ? '—' : formatAmount(r.value)) }]),
  ];
  return <Table<StockByKarat> rowKey={(r) => r.purityId ?? 'none'} size="small" pagination={false} columns={columns} dataSource={[...rows]} />;
}

/** Stock by karat as of the end of the range (stock summary grouped by purity). */
export function StockByKaratCard({ rows, costHidden, filter }: { readonly rows: readonly StockByKarat[]; readonly costHidden: boolean; readonly filter: DashboardFilter }) {
  const units = filter.unitIds.length > 0 ? { unitIds: filter.unitIds } : {};
  const chart = rows.length === 0 ? <Typography.Text type="secondary">No stock on hand.</Typography.Text> : (
    <div role="img" aria-label={`Net weight on hand by purity: ${rows.map((r) => `${code(r)} ${formatWeight(r.netWeight)}`).join(', ')}`}>
      <ApexChart type="bar" height={Math.max(140, rows.length * 40 + 40)} series={[{ name: 'Net weight', data: rows.map((r) => r.netWeight) }]} options={barOptions(rows, costHidden)} />
    </div>
  );
  return (
    <ChartCard title="Stock by karat" subtitle={costHidden ? 'Net weight on hand · values hidden' : 'Net weight on hand'} chart={chart} table={<KaratTable rows={rows} costHidden={costHidden} />}
      footer={<Link to={`/reports/stock-summary?${toSearch({ asOf: filter.to, groupBy: ['purity'], ...units })}`} className="text-sm">Open the stock summary <ArrowRightOutlined /></Link>} />
  );
}
