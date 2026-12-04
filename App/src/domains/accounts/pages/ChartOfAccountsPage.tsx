import { Card, Segmented, Skeleton, Switch } from 'antd';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { AccountingContextNotice } from '../components/AccountingContextNotice';
import { AccountListView } from '../components/chart/AccountListView';
import { ChartEditorDrawer } from '../components/chart/ChartEditorDrawer';
import { ChartStandardTag } from '../components/chart/ChartStandardTag';
import { ChartTreePanel } from '../components/chart/ChartTreePanel';
import { useAccountingContext } from '../hooks/useChartData';
import { useChartWorkspace, type ChartView } from '../hooks/useChartWorkspace';
import type { AccountingContext } from '../models/chartModels';

/** Accounts → Chart of accounts (ChartOfAccounts.md §1.7). */
export default function ChartOfAccountsPage() {
  const { state, reload } = useAccountingContext();
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <ChartWorkspace context={state.data} />;
  };
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Chart of accounts" titleExtra={<ScreenHelpButton />} subtitle="Account groups and ledger accounts of the active company, by account type." />
      {body()}
    </div>
  );
}

function ChartWorkspace({ context }: { readonly context: AccountingContext }) {
  const ws = useChartWorkspace(context.isFinancialEntity);
  const ref = ws.reference.state.data;
  if (!context.isFinancialEntity) return <AccountingContextNotice context={context} />;
  if (ws.reference.state.phase === 'failed' && !ref) return <LoadError error={ws.reference.state.error} onRetry={() => void ws.reference.reload()} />;
  if (!ref) return <Skeleton active paragraph={{ rows: 8 }} />;
  return (
    <>
      <AccountingContextNotice context={context} />
      <div className="flex flex-wrap items-center gap-4">
        <Segmented<ChartView> value={ws.view} onChange={ws.setView} options={[{ label: 'Tree', value: 'tree' }, { label: 'List', value: 'list' }]} />
        {ws.view === 'tree' && <label className="inline-flex items-center gap-2"><Switch size="small" checked={ws.includeInactive} onChange={ws.setIncludeInactive} />Show inactive</label>}
        {ws.profile.state.data && <ChartStandardTag profile={ws.profile.state.data} canChange={context.canHoldAccounts} onChanged={ws.changed} />}
      </div>
      {ws.view === 'tree'
        ? <ChartTreePanel tree={ws.tree} profile={ws.profile} types={ref.types} classifications={ref.classifications} templates={ref.templates} canChange={context.canHoldAccounts}
            selected={ws.selected} onSelect={ws.setSelected} onEdit={ws.setEditor} onChanged={ws.changed} version={ws.listVersion} />
        : <Card><AccountListView key={ws.listVersion} onOpen={ws.openAccount} /></Card>}
      <ChartEditorDrawer editor={context.canHoldAccounts ? ws.editor : null} types={ref.types} groups={ref.groups} classifications={ref.classifications}
        onClose={() => ws.setEditor(null)} onSaved={ws.saved} />
    </>
  );
}
