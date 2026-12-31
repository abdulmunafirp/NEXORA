import { PlayCircleOutlined, ReloadOutlined } from '@ant-design/icons';
import { Button, Card, Skeleton, Space } from 'antd';
import { useCallback, useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { OperationalRunsTable } from '../components/operational/OperationalRunsTable';
import { OperationalStatusCards } from '../components/operational/OperationalStatusCards';
import { RunNowModal } from '../components/operational/RunNowModal';
import { OperationalPermissions, type OperationalStatus } from '../models/operationalModels';
import { RUNNING_REFRESH_MS } from '../models/projectionModels';
import { operationalReconciliationService } from '../services/operationalReconciliationService';

/** Reports → Operational reconciliation (OperationalAccountingEvents.md §4.4). */
export default function OperationalReconciliationPage() {
  const { has } = usePermissions();
  const { state, reload } = useAsyncData((signal) => operationalReconciliationService.status(signal), []);
  const [refreshToken, setRefreshToken] = useState(0);
  const [runOpen, setRunOpen] = useState(false);
  const refresh = useCallback(() => { void reload(); setRefreshToken((t) => t + 1); }, [reload]);
  const running = state.data?.latestRun?.outcome === 'Running';
  useRunningRefresh(running, refresh);
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Operational reconciliation" titleExtra={<ScreenHelpButton />}
        subtitle="Sales, Purchasing and Inventory against the Accounting Engine: documents and journals, stock, karigar metal payable, open items, stock legs and job-work accrual."
        actions={(
          <Space wrap>
            <Button icon={<ReloadOutlined />} onClick={refresh}>Refresh</Button>
            {has(OperationalPermissions.run) && <Button type="primary" icon={<PlayCircleOutlined />} disabled={running} onClick={() => setRunOpen(true)}>Run now</Button>}
          </Space>
        )} />
      {state.phase === 'failed' && !state.data ? <LoadError error={state.error} onRetry={() => void reload()} /> : <Body status={state.data} refreshToken={refreshToken} />}
      {runOpen && <RunNowModal onClose={() => setRunOpen(false)} onStarted={() => { setRunOpen(false); refresh(); }} />}
    </div>
  );
}

/** Refreshes every few seconds while a run is in progress. */
function useRunningRefresh(running: boolean, refresh: () => void) {
  useEffect(() => {
    if (!running) return undefined;
    const timer = window.setInterval(refresh, RUNNING_REFRESH_MS);
    return () => window.clearInterval(timer);
  }, [running, refresh]);
}

function Body({ status, refreshToken }: { readonly status: OperationalStatus | undefined; readonly refreshToken: number }) {
  if (!status) return <Skeleton active paragraph={{ rows: 10 }} />;
  return (
    <>
      <OperationalStatusCards status={status} />
      <Card title="Runs"><OperationalRunsTable refreshToken={refreshToken} /></Card>
    </>
  );
}
