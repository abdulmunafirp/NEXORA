import { ReloadOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton, Space, Tabs } from 'antd';
import { useCallback, useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { RebuildRunsTab, ReconciliationRunsTab } from '../components/RunHistoryTabs';
import { RunActions } from '../components/RunActions';
import { StatusCards } from '../components/StatusCards';
import { ReportsPermissions, RUNNING_REFRESH_MS, type ProjectionStatus } from '../models/projectionModels';
import { projectionService } from '../services/projectionService';

/** Reports → Reporting data status (ReportingProjections.md §1.8, C2 plan §6.2). */
export default function ReportingStatusPage() {
  const { has } = usePermissions();
  const { state, reload } = useAsyncData((signal) => projectionService.status(signal), []);
  const [refreshToken, setRefreshToken] = useState(0);
  const data = state.data;
  const refresh = useCallback(() => { void reload(); setRefreshToken((t) => t + 1); }, [reload]);
  useRunningRefresh(data?.running === true || data?.operational.running === true, refresh);
  const subtitle = data ? `${data.organizationCode} – ${data.organizationName}: how current and complete the reporting data is.` : 'How current and complete the reporting data is.';
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Reporting data status" titleExtra={<ScreenHelpButton />} subtitle={subtitle} actions={(
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={refresh}>Refresh</Button>
          {has(ReportsPermissions.projectionRebuild) && data && <RunActions status={data} onStarted={refresh} />}
        </Space>
      )} />
      {state.phase === 'failed' && !data ? <LoadError error={state.error} onRetry={() => void reload()} /> : <StatusBody data={data} refreshToken={refreshToken} />}
    </div>
  );
}

/** Refreshes every few seconds while a load or run is in progress; manual refresh otherwise. */
function useRunningRefresh(running: boolean, refresh: () => void) {
  useEffect(() => {
    if (!running) return undefined;
    const timer = window.setInterval(refresh, RUNNING_REFRESH_MS);
    return () => window.clearInterval(timer);
  }, [running, refresh]);
}

function StatusBody({ data, refreshToken }: { readonly data: ProjectionStatus | undefined; readonly refreshToken: number }) {
  const [tab, setTab] = useState('reconciliation');
  if (!data) return <Skeleton active paragraph={{ rows: 10 }} />;
  return (
    <>
      <StatusCards status={data} />
      <Card>
        <Tabs activeKey={tab} onChange={setTab} items={[
          { key: 'reconciliation', label: 'Reconciliation runs', children: <ReconciliationRunsTab refreshToken={refreshToken} /> },
          { key: 'rebuild', label: 'Rebuild runs', children: <RebuildRunsTab refreshToken={refreshToken} /> },
        ]} />
      </Card>
    </>
  );
}
