import type { ComponentType } from 'react';
import * as ReactApexCharts from 'react-apexcharts';
import type { Props } from 'react-apexcharts';
import { CHART_PALETTES, chartColors } from '@/shared/theme/theme';
import { useTheme } from '@/shared/theme/themeContext';

type ChartComponent = ComponentType<Props>;
type ChartModule = { readonly default?: ChartComponent | { readonly default?: ChartComponent } };

/**
 * react-apexcharts 1.7.0 (the last MIT release) ships CommonJS with `exports.default`. The dev pre-bundler hands back the
 * exports object as the default import, the production bundler the component itself – take whichever is the component.
 */
function resolveChart(module: ChartModule): ChartComponent {
  const candidate = module.default;
  if (typeof candidate === 'function') return candidate;
  if (candidate && typeof candidate.default === 'function') return candidate.default;
  throw new Error('react-apexcharts did not export a chart component.');
}

const Chart = resolveChart(ReactApexCharts as unknown as ChartModule);

/** ApexCharts calculates with its colours and needs real values: replaces the series variables, at any depth. */
function withRealColors<T>(value: T, series: readonly string[]): T {
  if (typeof value === 'string') return (series[(chartColors.series as readonly string[]).indexOf(value)] ?? value) as T;
  if (Array.isArray(value)) return value.map((item: unknown) => withRealColors(item, series)) as T;
  if (value === null || typeof value !== 'object') return value;
  return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, withRealColors<unknown>(item, series)])) as T;
}

/** The ApexCharts React component used by every chart, in the colours of the chosen theme. */
export function ApexChart({ options, ...props }: Props) {
  const { series } = CHART_PALETTES[useTheme().choice];
  return <Chart {...props} {...(options ? { options: withRealColors(options, series) } : {})} />;
}
