import type { ApexOptions } from 'apexcharts';
import { Table } from 'antd';
import { ApexChart } from './ApexChart';
import { useNavigate } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import type { DashboardFilter, DashboardGranularity, ProfitPoint, ProfitTrend } from '../models/dashboardModels';
import { ChartCard } from './ChartCard';
import { baseChartOptions, pointLabel, SERIES, SURFACE } from './chartTheme';
import { SeriesStat } from './SeriesStat';
import { pointClickEvents, trendDrillUrl } from './trendDrill';

interface Props {
  readonly trend: ProfitTrend;
  readonly granularity: DashboardGranularity;
  readonly filter: DashboardFilter;
}

/** Income and expense columns with 4px rounded tops and a 2px surface gap, net profit as a 2px line with markers. */
function profitOptions(categories: string[], onPick: (index: number) => void): ApexOptions {
  const base = baseChartOptions();
  return {
    ...base,
    chart: { ...base.chart, events: pointClickEvents(onPick) },
    colors: [SERIES.first, SERIES.second, SERIES.third],
    legend: { show: false },
    stroke: { width: [2, 2, 2], colors: [SURFACE, SURFACE, SERIES.third], curve: 'monotoneCubic' },
    plotOptions: { bar: { columnWidth: '55%', borderRadius: 4, borderRadiusApplication: 'end' } },
    markers: { size: [0, 0, 4], strokeColors: SURFACE, strokeWidth: 2, hover: { size: 6 } },
    xaxis: { ...base.xaxis, categories },
  };
}

function ProfitChart({ trend, granularity, filter }: Props) {
  const navigate = useNavigate();
  const open = (index: number) => {
    const point = trend.points[index];
    if (point) void navigate(trendDrillUrl('/reports/profit-and-loss', point, filter));
  };
  const series = [
    { name: 'Income', type: 'column', data: trend.points.map((p) => p.income) },
    { name: 'Expense', type: 'column', data: trend.points.map((p) => p.expense) },
    { name: 'Net profit', type: 'line', data: trend.points.map((p) => p.netProfit) },
  ];
  const options = profitOptions(trend.points.map((p) => pointLabel(granularity, p.label)), open);
  return <div className="cursor-pointer" role="img" aria-label="Income, expense and net profit by point"><ApexChart type="line" height={300} series={series} options={options} /></div>;
}

function ProfitTable({ trend, granularity }: Omit<Props, 'filter'>) {
  const amount = (v: number) => <span className="tabular-nums">{formatAmount(v)}</span>;
  return (
    <Table<ProfitPoint> size="small" pagination={false} rowKey={(p) => `${p.from}-${p.to}`} dataSource={[...trend.points]} scroll={{ x: 'max-content', y: 300 }} columns={[
      { key: 'label', title: 'Point', render: (_: unknown, p) => pointLabel(granularity, p.label) },
      { key: 'income', title: 'Income', align: 'right', render: (_: unknown, p) => amount(p.income) },
      { key: 'expense', title: 'Expense', align: 'right', render: (_: unknown, p) => amount(p.expense) },
      { key: 'net', title: 'Net profit', align: 'right', render: (_: unknown, p) => amount(p.netProfit) },
    ]} />
  );
}

/** Profit and loss trend (ManagementDashboard.md §2.1): income and expense columns, net-profit line; click → the statement or ledger. */
export function ProfitTrendCard(props: Props) {
  const { trend } = props;
  const summary = (
    <div className="flex flex-wrap gap-x-8 gap-y-2">
      <SeriesStat label="Income" value={trend.income} color={SERIES.first} />
      <SeriesStat label="Expense" value={trend.expense} color={SERIES.second} />
      <SeriesStat label="Net profit" value={trend.netProfit} color={SERIES.third} line />
    </div>
  );
  return <ChartCard title="Profit and loss" subtitle="Click a point to open the statement" summary={summary} chart={<ProfitChart {...props} />} table={<ProfitTable trend={trend} granularity={props.granularity} />} />;
}
