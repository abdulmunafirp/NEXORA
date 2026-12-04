import type { ApexOptions } from 'apexcharts';
import { ApexChart } from './ApexChart';
import { formatAmount } from '@/domains/accounts/models/amountFormat';

interface Props {
  readonly name: string;
  readonly values: readonly number[];
  readonly labels: readonly string[];
  readonly color: string;
}

function sparkOptions(color: string, labels: readonly string[]): ApexOptions {
  return {
    chart: { sparkline: { enabled: true }, animations: { enabled: false } },
    colors: [color],
    stroke: { width: 2, curve: 'monotoneCubic' },
    fill: { type: 'gradient', gradient: { shadeIntensity: 0, opacityFrom: 0.3, opacityTo: 0, stops: [0, 100] } },
    labels: [...labels],
    tooltip: { theme: 'light', x: { show: true }, y: { formatter: (v: number) => formatAmount(v) }, marker: { show: false } },
  };
}

/** A small trend line under a KPI figure; hover shows each point's amount. Hidden with fewer than two points. */
export function Sparkline({ name, values, labels, color }: Props) {
  if (values.length < 2) return null;
  return <div role="img" aria-label={`${name} trend`}><ApexChart type="area" height={44} series={[{ name, data: [...values] }]} options={sparkOptions(color, labels)} /></div>;
}
