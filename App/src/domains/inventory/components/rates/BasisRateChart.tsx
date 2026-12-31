import type { ApexOptions } from 'apexcharts';
import { ApexChart } from '@/domains/dashboard/components/ApexChart';
import { baseChartOptions, SERIES, SURFACE } from '@/domains/dashboard/components/chartTheme';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { formatRate, type BoardRate } from '../../models/inventoryModels';

/** One series, so no legend; 2px line, small markers, the crosshair tooltip of the dashboard charts, one rupee axis. */
function chartOptions(): ApexOptions {
  const base = baseChartOptions();
  return {
    ...base,
    colors: [SERIES.first],
    legend: { show: false },
    stroke: { width: 2, curve: 'straight' },
    markers: { size: 4, strokeColors: SURFACE, strokeWidth: 2, hover: { size: 6 } },
    xaxis: { ...base.xaxis, type: 'datetime', labels: { ...base.xaxis?.labels, datetimeUTC: false } },
    yaxis: { ...base.yaxis, labels: { ...(Array.isArray(base.yaxis) ? {} : base.yaxis?.labels), formatter: (v: number) => formatRate(v) } },
    tooltip: { ...base.tooltip, x: { formatter: (v: number) => formatDateTime(new Date(v)) }, y: { formatter: (v: number) => `${formatRate(v)} / g` } },
  };
}

/** The basis purity's active rates over time (BoardRates.md §1.3, History tab). Values are the server's; nothing is computed. */
export function BasisRateChart({ rates, purityCode }: { readonly rates: readonly BoardRate[]; readonly purityCode: string }) {
  const points = rates.filter((r) => r.status === 'Active').map((r) => ({ x: new Date(r.effectiveAt).getTime(), y: r.ratePerGram })).sort((a, b) => a.x - b.x);
  if (points.length < 2) return null;
  return (
    <div role="img" aria-label={`${purityCode} board rate per gram over time`}>
      <ApexChart type="line" height={260} series={[{ name: `${purityCode} rate / g`, data: points }]} options={chartOptions()} />
    </div>
  );
}
