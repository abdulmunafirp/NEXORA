import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Empty, Select, Skeleton, Tag } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { insetCardHeaderStyles } from '@/shared/theme/theme';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { CreateYearDialog } from '../components/periods/CreateYearDialog';
import { PeriodTable } from '../components/periods/PeriodTable';
import { YearEndControls } from '../components/periods/YearEndControls';
import { useClosingRefresh, useFinancialYears } from '../hooks/useCalendarData';
import { useAccountingContext } from '../hooks/useChartData';
import { AccountsPermissions } from '../models/accountsPermissions';
import { anyYearClosing, type FinancialYear } from '../models/calendarModels';
import type { AccountingContext } from '../models/chartModels';

/** Accounts → Years and periods (FinancialPeriods.md §1.5). */
export default function FinancialPeriodsPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <CalendarWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Years and periods" titleExtra={<ScreenHelpButton />} subtitle="Financial years of the active company and the status of their monthly periods." />
      {body()}
    </div>
  );
}

function CalendarWorkspace({ context }: { readonly context: AccountingContext }) {
  const years = useFinancialYears(context.isFinancialEntity);
  const list = years.state.data ?? [];
  useClosingRefresh(anyYearClosing(list), years.reload);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const { has } = usePermissions();
  const canCreate = context.canHoldAccounts && has(AccountsPermissions.yearCreate);
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  if (years.state.phase === 'failed' && !years.state.data) return <LoadError error={years.state.error} onRetry={() => void years.reload()} />;
  const year = list.find((y) => y.id === selectedId) ?? list[0];
  const created = (id: string) => { setCreating(false); setSelectedId(id); void years.reload(); };
  const reload = () => void years.reload();
  return (
    <>
      <AccountingContextNotice context={context} />
      <Card title="Financial year" styles={insetCardHeaderStyles} extra={canCreate && <Button icon={<PlusOutlined />} onClick={() => setCreating(true)}>Create year</Button>}>
        {year
          ? <YearOverview years={list} year={year} canChange={context.canHoldAccounts} onSelect={setSelectedId} onChanged={reload} />
          : <Empty description={years.state.phase === 'loading' ? 'Loading...' : 'No financial year yet. Create the first one.'} />}
      </Card>
      {year && <Card title={`Periods of ${year.code}`} styles={insetCardHeaderStyles}><PeriodTable key={`${year.id}:${year.status}`} year={year} canChange={context.canHoldAccounts && year.status === 'Open'} onChanged={reload} /></Card>}
      {creating && <CreateYearDialog latest={list[0] ?? null} onClose={() => setCreating(false)} onCreated={(y) => created(y.id)} />}
    </>
  );
}

interface YearOverviewProps {
  readonly years: readonly FinancialYear[];
  readonly year: FinancialYear;
  readonly canChange: boolean;
  readonly onSelect: (id: string) => void;
  readonly onChanged: () => void;
}

/** Year selector with period counts, then the year-end status and actions of the selected year (YearEndClosing.md §1.5). */
function YearOverview({ years, year, canChange, onSelect, onChanged }: YearOverviewProps) {
  return (
    <div className="flex flex-col gap-3">
      <YearPicker years={years} value={year.id} onChange={onSelect} />
      <YearEndControls year={year} years={years} canChange={canChange} onChanged={onChanged} />
    </div>
  );
}

function YearPicker({ years, value, onChange }: { readonly years: readonly FinancialYear[]; readonly value: string; readonly onChange: (id: string) => void }) {
  return (
    <div className="flex flex-wrap items-center gap-3">
      <Select className="min-w-48" value={value} onChange={onChange} options={years.map((y) => ({ value: y.id, label: y.code }))} />
      {years.filter((y) => y.id === value).map((y) => (
        <span key={y.id} className="text-ink-muted">
          {formatAccountingDate(y.startDate)} – {formatAccountingDate(y.endDate)} · <Tag color="success">{y.openPeriods} open</Tag><Tag color="warning">{y.softClosedPeriods} soft-closed</Tag><Tag color="error">{y.closedPeriods} closed</Tag><Tag>{y.futurePeriods} future</Tag>
        </span>
      ))}
    </div>
  );
}
