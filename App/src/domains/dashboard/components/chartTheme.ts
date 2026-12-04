import type { ApexOptions } from 'apexcharts';
import dayjs from 'dayjs';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { brandColors, chartColors } from '@/shared/theme/theme';
import type { DashboardGranularity } from '../models/dashboardModels';

/** Series colours in their fixed slot order (never cycled, never by rank). */
export const SERIES = { first: chartColors.series[0], second: chartColors.series[1], third: chartColors.series[2] } as const;

/** The card surface: the 2px gap between adjacent bars and the ring around line markers. */
export const SURFACE = brandColors.surface;

const FONT = "'Roboto Variable', Roboto, ui-sans-serif, system-ui, sans-serif";

/** Axis label of a chart point: "12 Nov" (day), "w/c 10 Nov" (week, the Monday), the period name otherwise. */
export function pointLabel(granularity: DashboardGranularity, label: string): string {
  if (granularity === 'Day') return dayjs(label).format('D MMM');
  if (granularity === 'Week') return `w/c ${dayjs(label).format('D MMM')}`;
  return label;
}

/** Compact amounts for axes and data labels: 1.2k, 3.4M. */
export function compactAmount(value: number): string {
  const abs = Math.abs(value);
  if (abs >= 1_000_000) return `${(value / 1_000_000).toFixed(1)}M`;
  if (abs >= 1_000) return `${(value / 1_000).toFixed(1)}k`;
  return String(Math.round(value));
}

const hex = (value: number) => Math.round(value).toString(16).padStart(2, '0');

function mix(a: string, b: string, t: number): string {
  const channel = (c: string, i: number) => parseInt(c.slice(1 + i * 2, 3 + i * 2), 16);
  return `#${[0, 1, 2].map((i) => hex(channel(a, i) + (channel(b, i) - channel(a, i)) * t)).join('')}`;
}

/**
 * Light→dark colours for `count` ordered marks (ageing buckets, youngest first). Up to six use the validated ramp; more
 * are blended between its steps – every bar is named on its axis, so colour is never the only cue.
 */
export function ordinalColors(count: number): string[] {
  const ramp: readonly string[] = chartColors.ordinal;
  const last = ramp.length - 1;
  const step = (i: number) => ramp[Math.min(Math.max(i, 0), last)] ?? chartColors.ordinal[0];
  if (count <= 1) return [step(2)];
  return Array.from({ length: count }, (_, i) => {
    const position = (i * last) / (count - 1);
    const low = Math.floor(position);
    return low >= last ? step(last) : mix(step(low), step(low + 1), position - low);
  });
}

/** Options every dashboard chart shares: no toolbar or zoom, brand font, recessive grid and axes, amount tooltips. */
export function baseChartOptions(): ApexOptions {
  return {
    chart: { fontFamily: FONT, toolbar: { show: false }, zoom: { enabled: false }, animations: { enabled: true, speed: 350 }, parentHeightOffset: 0 },
    grid: { borderColor: chartColors.grid, strokeDashArray: 4, padding: { left: 8, right: 8 } },
    dataLabels: { enabled: false },
    legend: { position: 'top', horizontalAlign: 'left', fontSize: '12px', labels: { colors: brandColors.textSecondary }, markers: { size: 6, shape: 'circle' }, itemMargin: { horizontal: 10 } },
    tooltip: { theme: 'light', shared: true, intersect: false, y: { formatter: (v: number) => formatAmount(v) } },
    xaxis: { axisBorder: { color: chartColors.axis }, axisTicks: { show: false }, labels: { rotate: 0, hideOverlappingLabels: true, trim: false, style: { colors: brandColors.textSecondary, fontSize: '12px' } } },
    yaxis: { labels: { style: { colors: [brandColors.textSecondary], fontSize: '12px' }, formatter: compactAmount } },
    states: { hover: { filter: { type: 'darken' } } },
  };
}
