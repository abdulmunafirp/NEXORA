import type { ApexOptions } from 'apexcharts';
import { Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { ApexChart } from '@/domains/dashboard/components/ApexChart';
import { baseChartOptions, SURFACE } from '@/domains/dashboard/components/chartTheme';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { brandColors, chartColors } from '@/shared/theme/theme';
import type { BoardRateChange, BoardRateHistory, BoardRateSeries } from '../../models/stockReportModels';

type PointAnnotations = NonNullable<NonNullable<ApexOptions['annotations']>['points']>[number];

/** The validated categorical slots, in their fixed order: a purity beyond them is listed in the table, never given a generated hue. */
const SLOTS: readonly string[] = chartColors.series;

/** End labels for the series (each line named at its last day, beside the legend). */
function endLabels(series: readonly BoardRateSeries[]): PointAnnotations[] {
  return series.flatMap((s, i) => {
    const last = s.days[s.days.length - 1];
    if (!last || last.rate === null) return [];
    return [{ x: formatAccountingDate(last.date), y: last.rate, marker: { size: 0 },
      label: { text: s.purityCode, borderColor: SLOTS[i] ?? brandColors.textSecondary, offsetX: 18, offsetY: 8, style: { color: brandColors.textPrimary, background: SURFACE, fontSize: '11px' } } }];
  });
}

/** One y-axis (₹ per gram), step lines (the rate in force until the next change), 2px strokes, a crosshair tooltip for every purity. */
function chartOptions(series: readonly BoardRateSeries[], categories: string[]): ApexOptions {
  const base = baseChartOptions();
  return {
    ...base,
    colors: series.map((_, i) => SLOTS[i] ?? SLOTS[0] ?? ''),
    stroke: { width: 2, curve: 'stepline' },
    markers: { size: 0, strokeColors: SURFACE, strokeWidth: 2, hover: { size: 5 } },
    xaxis: { ...base.xaxis, categories, crosshairs: { show: true }, tickAmount: Math.min(categories.length, 8) },
    yaxis: { labels: { style: { colors: [brandColors.textSecondary], fontSize: '12px' }, formatter: (v: number) => Math.round(v).toLocaleString('en-IN') } },
    tooltip: { ...base.tooltip, y: { formatter: (v: number) => `₹${formatAmount(v)} / g` } },
    annotations: { points: endLabels(series) },
    grid: { ...base.grid, padding: { left: 8, right: 48 } },
  };
}

/** The rate per day of up to three purities; carried days continue the step at the previous rate. */
export function BoardRateChart({ history }: { readonly history: BoardRateHistory }) {
  const shown = history.series.slice(0, SLOTS.length);
  const categories = (shown[0]?.days ?? []).map((d) => formatAccountingDate(d.date));
  const series = shown.map((s) => ({ name: s.purityCode, data: s.days.map((d) => d.rate) }));
  return (
    <div className="flex flex-col gap-1">
      <div role="img" aria-label={`Board rate per gram by day for ${shown.map((s) => s.purityCode).join(', ')}`}>
        <ApexChart type="line" height={320} series={series} options={chartOptions(shown, categories)} />
      </div>
      {history.series.length > SLOTS.length && (
        <Typography.Text type="secondary">The chart shows the first {SLOTS.length} purities; choose purities to compare others. The table lists every purity.</Typography.Text>
      )}
    </div>
  );
}

const statColumns: ColumnsType<BoardRateSeries> = [
  { key: 'purity', title: 'Purity', render: (_: unknown, s) => s.purityCode },
  ...(['first', 'last', 'min', 'max'] as const).map((k) => ({ key: k, title: { first: 'First', last: 'Last', min: 'Lowest', max: 'Highest' }[k], align: 'right' as const,
    render: (_: unknown, s: BoardRateSeries) => (s[k] === null ? '—' : <span className="tabular-nums">{formatAmount(s[k])}</span>) })),
];

const changeColumns: ColumnsType<BoardRateChange> = [
  { key: 'date', title: 'Rate date', width: 110, render: (_: unknown, c) => formatAccountingDate(c.rateDate) },
  { key: 'time', title: 'Effective', width: 170, render: (_: unknown, c) => formatDateTime(c.effectiveAt) },
  { key: 'purity', title: 'Purity', width: 80, render: (_: unknown, c) => c.purityCode },
  { key: 'rate', title: 'Rate / g', width: 130, align: 'right', render: (_: unknown, c) => <span className="tabular-nums">{formatAmount(c.ratePerGram)}</span> },
  { key: 'source', title: 'Source', width: 100, render: (_: unknown, c) => c.source },
  { key: 'by', title: 'Approved by', render: (_: unknown, c) => (c.approvedBy ? userLabel(c.approvedBy) : '') },
];

/** First / last / lowest / highest per purity and every rate change of the range. */
export function BoardRateTables({ history }: { readonly history: BoardRateHistory }) {
  return (
    <div className="flex flex-col gap-4">
      <Table<BoardRateSeries> rowKey={(s) => s.purityId} size="small" pagination={false} columns={statColumns} dataSource={[...history.series]} />
      <Typography.Title level={5} className="mb-0!">Rate changes</Typography.Title>
      <Table<BoardRateChange> rowKey={(c) => c.rateId} size="small" columns={changeColumns} dataSource={[...history.changes]} scroll={{ x: 'max-content' }}
        pagination={{ pageSize: 20, showSizeChanger: false, showTotal: (n) => `${n} changes` }} />
    </div>
  );
}
