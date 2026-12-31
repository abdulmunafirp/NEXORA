import { ArrowRightOutlined, WarningOutlined } from '@ant-design/icons';
import type { ApexOptions } from 'apexcharts';
import { Progress, Table, Tooltip, Typography } from 'antd';
import { ApexChart } from './ApexChart';
import { Link } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { toSearch } from '@/domains/reports/models/reportParams';
import { CHART_PALETTES, brandColors } from '@/shared/theme/theme';
import { useTheme } from '@/shared/theme/themeContext';
import { overdueOf, type AgeingSummary, type DashboardFilter } from '../models/dashboardModels';
import { ChartCard } from './ChartCard';
import { baseChartOptions, compactAmount, ordinalColors, SERIES, SURFACE } from './chartTheme';
import { SeriesStat } from './SeriesStat';

interface Props {
  readonly ageing: AgeingSummary;
  readonly filter: DashboardFilter;
}

const ROUTES = { receivable: '/reports/receivable-ageing', payable: '/reports/payable-ageing' } as const;
const TITLES = { receivable: 'Receivables', payable: 'Payables' } as const;

function ageingUrl(ageing: AgeingSummary, filter: DashboardFilter): string {
  return `${ROUTES[ageing.ledger]}?${toSearch({ asOf: ageing.asOf, ...(filter.unitIds.length > 0 ? { unitIds: filter.unitIds } : {}) })}`;
}

/** Labels only on non-empty buckets, so a row of zeros does not crowd the chart. */
const bucketLabel = (v: number) => (v === 0 ? '' : compactAmount(v));

/** One horizontal bar per bucket, youngest at the top, coloured light→dark with age; each bar is named on its axis. */
function bucketOptions(ageing: AgeingSummary, ramp: readonly string[]): ApexOptions {
  const base = baseChartOptions();
  const largest = Math.max(...ageing.buckets, 0);
  return {
    ...base,
    colors: ordinalColors(ageing.bucketLabels.length, ramp),
    legend: { show: false },
    plotOptions: { bar: { horizontal: true, distributed: true, barHeight: '68%', borderRadius: 4, borderRadiusApplication: 'end', dataLabels: { position: 'top' } } },
    stroke: { width: 2, colors: [SURFACE] },
    dataLabels: { enabled: true, formatter: bucketLabel, offsetX: 28, style: { fontSize: '11px', fontWeight: 500, colors: [brandColors.textSecondary] } },
    tooltip: { ...base.tooltip, shared: false, intersect: true },
    grid: { ...base.grid, padding: { left: 8, right: 24 }, xaxis: { lines: { show: true } }, yaxis: { lines: { show: false } } },
    xaxis: { ...base.xaxis, categories: [...ageing.bucketLabels], labels: { ...base.xaxis?.labels, formatter: (v: string) => compactAmount(Number(v)) } },
    // Headroom past the longest bar so its value label stays inside the plot.
    yaxis: { max: largest > 0 ? largest * 1.18 : 1, labels: { style: { colors: [brandColors.textSecondary], fontSize: '12px' } } },
  };
}

function BucketChart({ ageing }: { readonly ageing: AgeingSummary }) {
  const { ordinal } = CHART_PALETTES[useTheme().choice];
  const height = Math.max(180, ageing.bucketLabels.length * 34 + 40);
  return <div role="img" aria-label={`${TITLES[ageing.ledger]} by ageing bucket`}><ApexChart type="bar" height={height} series={[{ name: 'Open', data: [...ageing.buckets] }]} options={bucketOptions(ageing, ordinal)} /></div>;
}

function BucketTable({ ageing }: { readonly ageing: AgeingSummary }) {
  const rows = ageing.bucketLabels.map((label, i) => ({ label, amount: ageing.buckets[i] ?? 0 }));
  return <Table size="small" pagination={false} rowKey="label" dataSource={rows} columns={[{ key: 'b', title: 'Bucket', dataIndex: 'label' }, { key: 'a', title: 'Amount', align: 'right', render: (_: unknown, r) => <span className="tabular-nums">{formatAmount(r.amount)}</span> }]} />;
}

/** The largest open balances, each with its share of the ledger balance. */
function TopParties({ ageing }: { readonly ageing: AgeingSummary }) {
  if (ageing.topParties.length === 0) return <Typography.Text type="secondary">No open balances.</Typography.Text>;
  const total = Math.max(...ageing.topParties.map((p) => Math.abs(p.balance)), 1);
  return (
    <div className="flex flex-col gap-2">
      <Typography.Text type="secondary" className="text-xs uppercase tracking-wide">Largest balances</Typography.Text>
      {ageing.topParties.map((p) => (
        <div key={p.id} className="flex flex-col">
          <div className="flex justify-between gap-3 text-sm"><span className="truncate">{p.label}</span><span className="tabular-nums">{formatAmount(p.balance)}</span></div>
          <Progress percent={(Math.abs(p.balance) / total) * 100} showInfo={false} size="small" strokeColor={SERIES.first} aria-hidden />
        </div>
      ))}
    </div>
  );
}

function Summary({ ageing }: { readonly ageing: AgeingSummary }) {
  const flag = ageing.reconciliationFlagged
    ? <Tooltip title="Open items differ from the control-account balance – see the ageing report."><Typography.Text type="warning"><WarningOutlined aria-hidden /> Reconciliation difference</Typography.Text></Tooltip>
    : null;
  return (
    <div className="flex flex-wrap items-end gap-x-8 gap-y-2">
      <SeriesStat label="Balance" value={ageing.balance} />
      <SeriesStat label="Overdue" value={overdueOf(ageing)} />
      <SeriesStat label="Unallocated" value={ageing.unallocated} />
      {flag}
    </div>
  );
}

/** Receivables or payables as at the end date (the ageing report's arithmetic): bucket split and the largest parties. */
export function AgeingCard({ ageing, filter }: Props) {
  const footer = (
    <>
      <TopParties ageing={ageing} />
      <Link to={ageingUrl(ageing, filter)} className="text-sm">Open the ageing report <ArrowRightOutlined /></Link>
    </>
  );
  return <ChartCard title={TITLES[ageing.ledger]} subtitle="Open items by age" summary={<Summary ageing={ageing} />} chart={<BucketChart ageing={ageing} />} table={<BucketTable ageing={ageing} />} footer={footer} />;
}
