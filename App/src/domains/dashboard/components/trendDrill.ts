import type { ApexOptions } from 'apexcharts';
import { toSearch } from '@/domains/reports/models/reportParams';
import type { DashboardFilter } from '../models/dashboardModels';

interface DrillPoint {
  readonly from: string;
  readonly to: string;
  readonly periodId: string | null;
  readonly wholePeriod: boolean;
}

/**
 * Drill-down of a chart point: a whole accounting period opens the statement for that period; a day, a week or a cut
 * period opens the General Ledger for the same dates (the statements accept whole periods only). Same branches.
 */
export function trendDrillUrl(statementRoute: string, point: DrillPoint, filter: DashboardFilter, accountIds: readonly string[] = []): string {
  const units = filter.unitIds.length > 0 ? { unitIds: filter.unitIds } : {};
  if (point.wholePeriod && point.periodId) return `${statementRoute}?${toSearch({ periodFrom: point.periodId, periodTo: point.periodId, ...units })}`;
  const accounts = accountIds.length > 0 ? { accountIds } : {};
  return `/reports/general-ledger?${toSearch({ from: point.from, to: point.to, ...accounts, ...units })}`;
}

type PointConfig = { readonly dataPointIndex?: number } | undefined;

/** Chart events that report the clicked point index (a bar, or a marker of a line / area). */
export function pointClickEvents(onPick: (index: number) => void): NonNullable<NonNullable<ApexOptions['chart']>['events']> {
  const pick = (_e: unknown, _chart: unknown, config: PointConfig) => {
    const index = config?.dataPointIndex;
    if (typeof index === 'number' && index >= 0) onPick(index);
  };
  return { dataPointSelection: pick, markerClick: pick };
}
