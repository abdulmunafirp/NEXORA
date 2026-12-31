import { Skeleton, Typography } from 'antd';
import { useState, type ReactNode } from 'react';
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
import { OperationsTiles } from './OperationsTiles';
import { ProfitTrendCard } from './ProfitTrendCard';
import { RecentPostingsCard } from './RecentPostingsCard';

/** A wide card with a narrow one beside it (2 : 1); a card whose partner is not shown takes the whole row. */
function CardRow({ wide, narrow }: { readonly wide: ReactNode; readonly narrow: ReactNode }) {
  if (!wide && !narrow) return null;
  if (!wide || !narrow) return <div className="min-w-0">{wide || narrow}</div>;
  return (
    <div className="grid grid-cols-1 gap-4 xl:grid-cols-3">
      <div className="min-w-0 xl:col-span-2">{wide}</div>
      <div className="min-w-0">{narrow}</div>
    </div>
  );
}

/** Rows after docs/UI/reference/dashboard_ui.jpeg; widgets the user may not see leave no empty box. */
function Widgets({ data, filter, form }: { readonly data: Dashboard; readonly filter: DashboardFilter; readonly form: ReportForm }) {
  const cashAccountIds = form.accounts.filter((a) => a.cashFlowCategory === 'Cash').map((a) => a.id);
  return (
    <>
      <CardRow
        wide={data.cashFlowTrend && <CashFlowTrendCard trend={data.cashFlowTrend} granularity={data.granularity} filter={filter} cashAccountIds={cashAccountIds} />}
        narrow={data.cash && <CashCard cash={data.cash} filter={filter} />} />
      <CardRow
        wide={data.recentPostings && <RecentPostingsCard postings={data.recentPostings} filter={filter} />}
        narrow={data.receivables && <AgeingCard ageing={data.receivables} filter={filter} />} />
      <CardRow
        wide={data.profitTrend && <ProfitTrendCard trend={data.profitTrend} granularity={data.granularity} filter={filter} />}
        narrow={data.payables && <AgeingCard ageing={data.payables} filter={filter} />} />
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
          <Typography.Title level={3} className="mb-0!">Dashboard</Typography.Title>
          <Typography.Text type="secondary">{form.company.name} · {formatAccountingDate(range.filter.from)} – {formatAccountingDate(range.filter.to)}</Typography.Text>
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
      {state.data && <OperationsTiles data={state.data} filter={range.filter} />}
    </div>
  );
}

/**
 * Management dashboard (ManagementDashboard.md §3) on the Overview page for holders of reports.dashboard.view: filters,
 * KPI tiles, Needs attention, P&L and cash flow trends, receivables, payables, cash and bank, recent postings, and the
 * Operations row (sales, board rates, overdue orders, karigar metal, stock by karat; OperationalReports.md §3).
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
