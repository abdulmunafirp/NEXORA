import { ArrowRightOutlined } from '@ant-design/icons';
import { Table } from 'antd';
import type { ApexOptions } from 'apexcharts';
import { Link } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { toSearch } from '@/domains/reports/models/reportParams';
import { brandColors } from '@/shared/theme/theme';
import type { DashboardFilter, DashboardGranularity, SalesPoint, SalesWidget } from '../models/dashboardModels';
import { ApexChart } from './ApexChart';
import { ChartCard } from './ChartCard';
import { baseChartOptions, compactAmount, pointLabel, SERIES } from './chartTheme';

interface Props {
  readonly sales: SalesWidget;
  readonly granularity: DashboardGranularity;
  readonly filter: DashboardFilter;
}

/** Above this many points only the axis and the tooltip carry the figures. */
const MAX_LABELLED_POINTS = 12;

function salesOptions(categories: string[]): ApexOptions {
  const base = baseChartOptions();
  return {
    ...base,
    colors: [SERIES.first],
    legend: { show: false },
    plotOptions: { bar: { columnWidth: '46%', borderRadius: 4, borderRadiusApplication: 'end', dataLabels: { position: 'top' } } },
    dataLabels: {
      enabled: categories.length <= MAX_LABELLED_POINTS, offsetY: -20, formatter: (v: number) => (v === 0 ? '' : compactAmount(v)),
      style: { fontSize: '11px', fontWeight: 500, colors: [brandColors.textSecondary] },
    },
    xaxis: { ...base.xaxis, categories },
  };
}

function SalesTable({ sales, granularity }: Pick<Props, 'sales' | 'granularity'>) {
  return (
    <Table<SalesPoint> size="small" pagination={false} rowKey={(p) => `${p.from}-${p.to}`} dataSource={[...sales.points]} scroll={{ y: 300 }} columns={[
      { key: 'label', title: 'Point', render: (_: unknown, p) => pointLabel(granularity, p.label) },
      { key: 'total', title: 'Net sales', align: 'right', render: (_: unknown, p) => <span className="tabular-nums">{formatAmount(p.total)}</span> },
    ]} />
  );
}

/** Net sales per chart point (sales register totals: invoices less returns, tax included). */
export function SalesTrendCard({ sales, granularity, filter }: Props) {
  const labels = sales.points.map((p) => pointLabel(granularity, p.label));
  const units = filter.unitIds.length > 0 ? { unitIds: filter.unitIds } : {};
  const chart = (
    <div role="img" aria-label="Net sales by point">
      <ApexChart type="bar" height={300} series={[{ name: 'Net sales', data: sales.points.map((p) => p.total) }]} options={salesOptions(labels)} />
    </div>
  );
  return (
    <ChartCard title="Sales trend" subtitle={`Invoices less returns, tax included · ${sales.returns} returns`} chart={chart} table={<SalesTable sales={sales} granularity={granularity} />}
      footer={<Link to={`/reports/sales-register?${toSearch({ from: filter.from, to: filter.to, ...units })}`} className="text-sm">Open the sales register <ArrowRightOutlined /></Link>} />
  );
}
