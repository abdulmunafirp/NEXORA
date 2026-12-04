import { Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { RebuildRun, ReconciliationRun } from '../models/projectionModels';
import { projectionService } from '../services/projectionService';
import { ReconciliationRunDrawer } from './ReconciliationRunDrawer';
import { checksumLabel, runColor, runLabel } from './statusLabels';

const PAGE_SIZE = 10;
const statusTag = (v: string) => <Tag color={runColor(v)}>{v}</Tag>;

const RECONCILIATION_COLUMNS: ColumnsType<ReconciliationRun> = [
  { title: 'Started', dataIndex: 'startedAt', render: (v: string) => formatDateTimeOrEmpty(v), width: 170 },
  { title: 'Trigger', dataIndex: 'trigger', render: (v: string) => runLabel(v), width: 110 },
  { title: 'Result', dataIndex: 'status', render: statusTag, width: 110 },
  { title: 'Differences', dataIndex: 'differences', align: 'right', width: 110 },
  { title: 'Keys compared', dataIndex: 'keysCompared', align: 'right', width: 130 },
  { title: 'By', dataIndex: 'requestedByName', render: (v: string | null) => userLabel(v), width: 160 },
  { title: 'Message', dataIndex: 'message', ellipsis: true },
];

const REBUILD_COLUMNS: ColumnsType<RebuildRun> = [
  { title: 'Requested', dataIndex: 'requestedAt', render: (v: string) => formatDateTimeOrEmpty(v), width: 170 },
  { title: 'Kind', dataIndex: 'kind', render: (v: string) => runLabel(v), width: 120 },
  { title: 'Result', dataIndex: 'status', render: statusTag, width: 110 },
  { title: 'By', dataIndex: 'requestedByName', render: (v: string | null) => userLabel(v), width: 160 },
  { title: 'Ledger lines', dataIndex: 'entriesLoaded', align: 'right', width: 120 },
  { title: 'Posted during copy', dataIndex: 'liveRowsMerged', align: 'right', width: 150 },
  { title: 'Checksums', dataIndex: 'matched', render: (v: boolean | null) => checksumLabel(v), width: 110 },
  { title: 'Reason / message', key: 'text', render: (_: unknown, r: RebuildRun) => r.message ?? r.reason ?? '', ellipsis: true },
];

/** Reconciliation history (newest first); a row opens its differences. */
export function ReconciliationRunsTab({ refreshToken }: { readonly refreshToken: number }) {
  const [page, setPage] = useState(1);
  const [opened, setOpened] = useState<ReconciliationRun | null>(null);
  const list = useAsyncData((signal) => projectionService.reconciliationRuns(page, PAGE_SIZE, signal), [page, refreshToken]);
  if (list.state.phase === 'failed' && !list.state.data) return <LoadError error={list.state.error} onRetry={() => void list.reload()} />;
  return (
    <>
      <Table<ReconciliationRun> rowKey="id" size="small" columns={RECONCILIATION_COLUMNS} dataSource={[...(list.state.data?.items ?? [])]} loading={list.state.phase === 'loading'}
        scroll={{ x: 900 }} locale={{ emptyText: 'No reconciliation yet.' }}
        pagination={{ current: page, pageSize: PAGE_SIZE, total: list.state.data?.totalCount ?? 0, hideOnSinglePage: true, onChange: setPage }}
        onRow={(r) => ({ onClick: () => setOpened(r), className: 'cursor-pointer' })} />
      {opened && <ReconciliationRunDrawer run={opened} onClose={() => setOpened(null)} />}
    </>
  );
}

/** Rebuild and initial-load history (newest first). */
export function RebuildRunsTab({ refreshToken }: { readonly refreshToken: number }) {
  const [page, setPage] = useState(1);
  const list = useAsyncData((signal) => projectionService.rebuildRuns(page, PAGE_SIZE, signal), [page, refreshToken]);
  if (list.state.phase === 'failed' && !list.state.data) return <LoadError error={list.state.error} onRetry={() => void list.reload()} />;
  return (
    <Table<RebuildRun> rowKey="id" size="small" columns={REBUILD_COLUMNS} dataSource={[...(list.state.data?.items ?? [])]} loading={list.state.phase === 'loading'}
      scroll={{ x: 1000 }} locale={{ emptyText: 'No rebuild yet.' }}
      pagination={{ current: page, pageSize: PAGE_SIZE, total: list.state.data?.totalCount ?? 0, hideOnSinglePage: true, onChange: setPage }} />
  );
}
