import { Skeleton, Typography } from 'antd';
import { useState } from 'react';
import { StatusStrip } from '@/domains/reports/components/viewer/StatusStrip';
import type { ReportForm } from '@/domains/reports/models/reportModels';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useDashboard, useDashboardForm, useNeedsAttention } from '../hooks/useDashboardData';
import { useDashboardFilter } from '../hooks/useDashboardFilter';
import type { Dashboard, DashboardFilter } from '../models/dashboardModels';
import { AgeingCard } from './AgeingCard';
import { CashCard } from './CashCard';
import { CashFlowTrendCard } from './CashFlowTrendCard';
import { DashboardFilterBar } from './DashboardFilterBar';
import { KpiTiles } from './KpiTiles';
import { NeedsAttentionCard } from './NeedsAttentionCard';
import { ProfitTrendCard } from './ProfitTrendCard';
import { RecentPostingsCard } from './RecentPostingsCard';

/** Trends side by side, then the ledgers and cash accounts; widgets the user may not see leave no empty box. */
function Widgets({ data, filter, form }: { readonly data: Dashboard; readonly filter: DashboardFilter; readonly form: ReportForm }) {
  const cashAccountIds = form.accounts.filter((a) => a.cashFlowCategory === 'Cash').map((a) => a.id);
  return (
    <>
      <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
        {data.profitTrend && <ProfitTrendCard trend={data.profitTrend} granularity={data.granularity} filter={filter} />}
        {data.cashFlowTrend && <CashFlowTrendCard trend={data.cashFlowTrend} granularity={data.granularity} filter={filter} cashAccountIds={cashAccountIds} />}
      </div>
      <div className="grid grid-cols-1 gap-4 lg:grid-cols-2 xl:grid-cols-3">
        {data.receivables && <AgeingCard ageing={data.receivables} filter={filter} />}
        {data.payables && <AgeingCard ageing={data.payables} filter={filter} />}
        {data.cash && <CashCard cash={data.cash} filter={filter} />}
      </div>
      {data.recentPostings && <RecentPostingsCard postings={data.recentPostings} filter={filter} />}
    </>
  );
}

function Body({ form }: { readonly form: ReportForm }) {
  const range = useDashboardFilter(form);
  const { state, reload } = useDashboard(range.filter);
  const [refreshKey, setRefreshKey] = useState(0);
  const attention = useNeedsAttention(refreshKey);
  const refresh = () => { void reload(); setRefreshKey((k) => k + 1); };
  return (
    <div className="flex flex-col gap-4">
      <header className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <Typography.Title level={4} className="mb-0!">{form.company.name}</Typography.Title>
          <Typography.Text type="secondary">{formatAccountingDate(range.filter.from)} – {formatAccountingDate(range.filter.to)}</Typography.Text>
        </div>
        <DashboardFilterBar form={form} preset={range.preset} presets={range.presets} filter={range.filter} loading={state.phase === 'loading'}
          onPreset={range.setPreset} onCustom={range.setCustom} onUnits={range.setUnits} onRefresh={refresh} />
      </header>
      {state.data && <StatusStrip meta={state.data.meta} form={form} />}
      {state.phase === 'failed' && !state.data && <LoadError error={state.error} onRetry={() => void reload()} />}
      {!state.data && state.phase === 'loading' && <Skeleton active paragraph={{ rows: 8 }} />}
      {state.data && <KpiTiles data={state.data} />}
      {attention.visible && <NeedsAttentionCard state={attention.state} onRetry={() => void attention.reload()} />}
      {state.data && <Widgets data={state.data} filter={range.filter} form={form} />}
    </div>
  );
}

/**
 * Management dashboard (ManagementDashboard.md §3) on the Overview page for holders of reports.dashboard.view: filters,
 * KPI tiles, Needs attention, P&L and cash flow trends, receivables, payables, cash and bank, recent postings.
 */
export function ManagementDashboard() {
  const { state, reload } = useDashboardForm();
  return (
    <section className="flex flex-col gap-4" aria-label="Management dashboard">
      {state.phase === 'failed' && !state.data && <LoadError error={state.error} onRetry={() => void reload()} />}
      {!state.data && state.phase === 'loading' && <Skeleton active paragraph={{ rows: 2 }} />}
      {state.data && <Body form={state.data} />}
    </section>
  );
}
