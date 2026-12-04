import type { ApexOptions } from 'apexcharts';
import { Table } from 'antd';
import { ApexChart } from './ApexChart';
import { useNavigate } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import type { CashFlowPoint, CashFlowTrend, DashboardFilter, DashboardGranularity } from '../models/dashboardModels';
import { ChartCard } from './ChartCard';
import { baseChartOptions, pointLabel, SERIES, SURFACE } from './chartTheme';
import { SeriesStat } from './SeriesStat';
import { pointClickEvents, trendDrillUrl } from './trendDrill';

interface Props {
  readonly trend: CashFlowTrend;
  readonly granularity: DashboardGranularity;
  readonly filter: DashboardFilter;
  /** Accounts of cash-flow category Cash (General Ledger drill-down of a day / week point). */
  readonly cashAccountIds: readonly string[];
}

/** Cash in / out columns, closing cash as a soft area under a 2px line – one amount axis. */
function cashFlowOptions(categories: string[], onPick: (index: number) => void): ApexOptions {
  const base = baseChartOptions();
  return {
    ...base,
    chart: { ...base.chart, events: pointClickEvents(onPick) },
    colors: [SERIES.third, SERIES.first, SERIES.second],
    legend: { show: false },
    stroke: { width: [2, 2, 2], colors: [SERIES.third, SURFACE, SURFACE], curve: 'monotoneCubic' },
    fill: { type: ['gradient', 'solid', 'solid'], gradient: { shadeIntensity: 0, opacityFrom: 0.28, opacityTo: 0.02, stops: [0, 95] } },
    plotOptions: { bar: { columnWidth: '55%', borderRadius: 4, borderRadiusApplication: 'end' } },
    markers: { size: [4, 0, 0], strokeColors: SURFACE, strokeWidth: 2, hover: { size: 6 } },
    xaxis: { ...base.xaxis, categories },
  };
}

function CashFlowChart({ trend, granularity, filter, cashAccountIds }: Props) {
  const navigate = useNavigate();
  const open = (index: number) => {
    const point = trend.points[index];
    if (point) void navigate(trendDrillUrl('/reports/cash-flow', point, filter, cashAccountIds));
  };
  const series = [
    { name: 'Closing cash', type: 'area', data: trend.points.map((p) => p.closingCash) },
    { name: 'Cash in', type: 'column', data: trend.points.map((p) => p.cashIn) },
    { name: 'Cash out', type: 'column', data: trend.points.map((p) => p.cashOut) },
  ];
  const options = cashFlowOptions(trend.points.map((p) => pointLabel(granularity, p.label)), open);
  return <div className="cursor-pointer" role="img" aria-label="Cash in, cash out and closing cash by point"><ApexChart type="line" height={300} series={series} options={options} /></div>;
}

function CashFlowTable({ trend, granularity }: Pick<Props, 'trend' | 'granularity'>) {
  const amount = (v: number) => <span className="tabular-nums">{formatAmount(v)}</span>;
  return (
    <Table<CashFlowPoint> size="small" pagination={false} rowKey={(p) => `${p.from}-${p.to}`} dataSource={[...trend.points]} scroll={{ x: 'max-content', y: 300 }} columns={[
      { key: 'label', title: 'Point', render: (_: unknown, p) => pointLabel(granularity, p.label) },
      { key: 'opening', title: 'Opening cash', align: 'right', render: (_: unknown, p) => amount(p.openingCash) },
      { key: 'in', title: 'Cash in', align: 'right', render: (_: unknown, p) => amount(p.cashIn) },
      { key: 'out', title: 'Cash out', align: 'right', render: (_: unknown, p) => amount(p.cashOut) },
      { key: 'net', title: 'Net change', align: 'right', render: (_: unknown, p) => amount(p.netChange) },
      { key: 'closing', title: 'Closing cash', align: 'right', render: (_: unknown, p) => amount(p.closingCash) },
    ]} />
  );
}

/** Cash flow trend (ManagementDashboard.md §2.1): cash in / out columns and the closing-cash area (Cash Flow rule). */
export function CashFlowTrendCard(props: Props) {
  const { trend } = props;
  const summary = (
    <div className="flex flex-wrap gap-x-8 gap-y-2">
      <SeriesStat label="Cash in" value={trend.cashIn} color={SERIES.first} />
      <SeriesStat label="Cash out" value={trend.cashOut} color={SERIES.second} />
      <SeriesStat label="Closing cash" value={trend.closingCash} color={SERIES.third} line />
    </div>
  );
  return <ChartCard title="Cash flow" subtitle={`Opening ${formatAmount(trend.openingCash)} · net change ${formatAmount(trend.netChange)}`} summary={summary} chart={<CashFlowChart {...props} />} table={<CashFlowTable trend={trend} granularity={props.granularity} />} />;
}
