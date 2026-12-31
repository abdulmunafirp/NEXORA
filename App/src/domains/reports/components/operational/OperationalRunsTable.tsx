import { Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { formatDate, formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { OperationalRun } from '../../models/operationalModels';
import { operationalReconciliationService } from '../../services/operationalReconciliationService';
import { runColor, runLabel } from '../statusLabels';
import { OperationalRunDrawer } from './OperationalRunDrawer';

const PAGE_SIZE = 10;

const COLUMNS: ColumnsType<OperationalRun> = [
  { title: 'Started', dataIndex: 'startedAt', render: (v: string) => formatDateTimeOrEmpty(v), width: 170 },
  { title: 'Trigger', dataIndex: 'trigger', render: (v: string) => runLabel(v), width: 100 },
  { title: 'Outcome', dataIndex: 'outcome', render: (v: string) => <Tag color={runColor(v)}>{v}</Tag>, width: 100 },
  { title: 'Window', key: 'window', render: (_: unknown, r: OperationalRun) => `${formatDate(r.windowFrom)} – ${formatDate(r.windowTo)}`, width: 210 },
  { title: 'Documents', dataIndex: 'documentsChecked', align: 'right', width: 100 },
  { title: 'D', dataIndex: 'differencesDocuments', align: 'right', width: 60 },
  { title: 'S', dataIndex: 'differencesStock', align: 'right', width: 60 },
  { title: 'M', dataIndex: 'differencesPayable', align: 'right', width: 60 },
  { title: 'C', dataIndex: 'differencesCustomerMetal', align: 'right', width: 60, render: (v: number, r: OperationalRun) => (r.customerMetalApplicable ? v : 'n/a') },
  { title: 'O', dataIndex: 'differencesOpenItems', align: 'right', width: 60 },
  { title: 'K', dataIndex: 'differencesStockLegs', align: 'right', width: 60 },
  { title: 'By', dataIndex: 'requestedByName', render: (v: string | null) => userLabel(v), width: 160 },
  { title: 'Reason', dataIndex: 'failureReason', render: (v: string | null) => v ?? '', ellipsis: true },
];

/** Runs of the company (newest first); a row opens the run drawer. */
export function OperationalRunsTable({ refreshToken }: { readonly refreshToken: number }) {
  const [page, setPage] = useState(1);
  const [opened, setOpened] = useState<OperationalRun | null>(null);
  const list = useAsyncData((signal) => operationalReconciliationService.runs(page, PAGE_SIZE, signal), [page, refreshToken]);
  if (list.state.phase === 'failed' && !list.state.data) return <LoadError error={list.state.error} onRetry={() => void list.reload()} />;
  return (
    <>
      <Table<OperationalRun> rowKey="id" size="small" columns={COLUMNS} dataSource={[...(list.state.data?.items ?? [])]} loading={list.state.phase === 'loading'}
        scroll={{ x: 1300 }} locale={{ emptyText: 'No operational reconciliation yet.' }}
        pagination={{ current: page, pageSize: PAGE_SIZE, total: list.state.data?.totalCount ?? 0, hideOnSinglePage: true, onChange: setPage }}
        onRow={(r) => ({ onClick: () => setOpened(r), className: 'cursor-pointer' })} />
      {opened && <OperationalRunDrawer run={opened} onClose={() => setOpened(null)} />}
    </>
  );
}
