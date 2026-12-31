import type { AsyncData } from '@/shared/hooks/useAsyncData';
import type { DashboardFilter, DashboardGranularity, SalesWidget } from '../models/dashboardModels';
import type { SalesInsights } from '../models/salesInsights';
import { SERIES } from './chartTheme';
import { SalesShareCard } from './SalesShareCard';
import { SalesTrendCard } from './SalesTrendCard';

interface Props {
  readonly sales: SalesWidget;
  readonly granularity: DashboardGranularity;
  readonly filter: DashboardFilter;
  readonly insights: AsyncData<SalesInsights | null>;
  readonly onRetry: () => void;
}

/** Sales of the range: the trend, the category split and – with several branches – the branch split. */
export function SalesSection({ sales, granularity, filter, insights, onRetry }: Props) {
  const compareBranches = (insights.data?.branches.length ?? 0) > 1;
  return (
    <section className="grid grid-cols-1 gap-4 lg:grid-cols-2 xl:grid-cols-4" aria-label="Sales">
      <div className={compareBranches ? 'min-w-0 lg:col-span-2' : 'min-w-0 lg:col-span-2 xl:col-span-3'}><SalesTrendCard sales={sales} granularity={granularity} filter={filter} /></div>
      <SalesShareCard title="Sales by category" subtitle="Net sales, largest first" color={SERIES.first} state={insights} pick={(i) => i.categories} onRetry={onRetry} />
      {compareBranches && <SalesShareCard title="Sales by branch" subtitle="Net sales, largest first" color={SERIES.third} state={insights} pick={(i) => i.branches} onRetry={onRetry} />}
    </section>
  );
}
