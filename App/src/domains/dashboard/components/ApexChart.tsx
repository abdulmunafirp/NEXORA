import type { ComponentType } from 'react';
import * as ReactApexCharts from 'react-apexcharts';
import type { Props } from 'react-apexcharts';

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

/** The ApexCharts React component used by every dashboard chart. */
export const ApexChart = resolveChart(ReactApexCharts as unknown as ChartModule);
