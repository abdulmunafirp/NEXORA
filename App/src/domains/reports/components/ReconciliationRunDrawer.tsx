import { Alert, Descriptions, Drawer, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { ReconciliationDifference, ReconciliationRun } from '../models/projectionModels';
import { projectionService } from '../services/projectionService';

const PAGE_SIZE = 20;
const KIND_LABEL: Readonly<Record<ReconciliationDifference['kind'], string>> = { Balance: 'Balance', EntryCount: 'Ledger line count', OpenItem: 'Open item', Reference: 'Reference data', Allocation: 'Allocation' };

const COLUMNS: ColumnsType<ReconciliationDifference> = [
  { title: 'Kind', dataIndex: 'kind', render: (v: ReconciliationDifference['kind']) => KIND_LABEL[v], width: 140 },
  { title: 'Account', dataIndex: 'account', render: (v: string | null) => v ?? '—', width: 220 },
  { title: 'Branch', dataIndex: 'branch', render: (v: string | null) => v ?? '—', width: 160 },
  { title: 'Period', dataIndex: 'period', render: (v: string | null) => v ?? '—', width: 110 },
  { title: 'Party', dataIndex: 'party', render: (v: string | null) => v ?? '—', width: 180 },
  { title: 'Reporting', key: 'reporting', align: 'right', width: 190, render: (_: unknown, d: ReconciliationDifference) => amounts(d.kind, d.reportingDebit, d.reportingCredit) },
  { title: 'Accounting Engine', key: 'engine', align: 'right', width: 190, render: (_: unknown, d: ReconciliationDifference) => amounts(d.kind, d.engineDebit, d.engineCredit) },
  { title: 'Detail', dataIndex: 'detail', render: (v: string | null) => v ?? '', ellipsis: true },
];

/** Balances show debit / credit; counts and open items one figure (count, or open amount); reference data has no figures (see Detail). */
function amounts(kind: ReconciliationDifference['kind'], debit: number, credit: number): string {
  if (kind === 'Reference') return '—';
  if (kind === 'EntryCount') return debit.toLocaleString('en-US');
  if (kind === 'OpenItem' || kind === 'Allocation') return formatAmount(debit);
  return `Dr ${formatAmount(debit)} · Cr ${formatAmount(credit)}`;
}

/** One reconciliation run with its stored differences (names instead of ids, paged). */
export function ReconciliationRunDrawer({ run, onClose }: { readonly run: ReconciliationRun; readonly onClose: () => void }) {
  const [page, setPage] = useState(1);
  const detail = useAsyncData((signal) => projectionService.reconciliationRun(run.id, page, PAGE_SIZE, signal), [run.id, page]);
  const differences = detail.state.data?.differences;
  return (
    <Drawer open width={1100} title={`Reconciliation of ${formatDateTimeOrEmpty(run.startedAt)}`} onClose={onClose} destroyOnHidden>
      <Descriptions size="small" column={{ xs: 1, md: 3 }} items={[
        { key: 'r', label: 'Result', children: <Tag>{run.status}</Tag> },
        { key: 't', label: 'Trigger', children: run.trigger },
        { key: 'b', label: 'By', children: userLabel(run.requestedByName) },
        { key: 'e', label: 'Engine ledger lines', children: run.engineEntryCount.toLocaleString('en-US') },
        { key: 'p', label: 'Reporting ledger lines', children: run.reportingEntryCount.toLocaleString('en-US') },
        { key: 'k', label: 'Keys compared', children: run.keysCompared.toLocaleString('en-US') },
      ]} />
      {run.message && <Alert className="my-3" type={run.status === 'Failed' ? 'error' : 'info'} showIcon message={run.message} />}
      {run.differences > (differences?.totalCount ?? 0) && (
        <Alert className="my-3" type="info" showIcon message={`${run.differences} differences found; the first ${differences?.totalCount ?? 0} are listed.`} />
      )}
      {detail.state.phase === 'failed' && !detail.state.data
        ? <LoadError error={detail.state.error} onRetry={() => void detail.reload()} />
        : (
          <Table<ReconciliationDifference> rowKey="seq" size="small" columns={COLUMNS} dataSource={[...(differences?.items ?? [])]} loading={detail.state.phase === 'loading'}
            scroll={{ x: 1200 }} locale={{ emptyText: run.status === 'Matched' ? 'No differences – Reporting matches the Accounting Engine.' : 'No differences stored.' }}
            pagination={{ current: page, pageSize: PAGE_SIZE, total: differences?.totalCount ?? 0, hideOnSinglePage: true, onChange: setPage }} />
        )}
    </Drawer>
  );
}
