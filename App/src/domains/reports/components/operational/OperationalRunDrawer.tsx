import { Alert, Descriptions, Drawer, Table, Tabs, Tag } from 'antd';
import { useMemo, useState } from 'react';
import { JournalViewDrawer } from '@/domains/accounts/components/journals/JournalViewDrawer';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { LoadError } from '@/shared/components/LoadError';
import { formatDate, formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { CHECK_LABEL, type OperationalCheck, type OperationalDifference, type OperationalRun } from '../../models/operationalModels';
import { operationalReconciliationService } from '../../services/operationalReconciliationService';
import { count, runColor, runLabel } from '../statusLabels';
import { differenceColumns } from './operationalDifferenceColumns';

const PAGE_SIZE = 20;
const CHECKS: readonly OperationalCheck[] = ['D', 'S', 'M', 'C', 'O', 'K', 'J'];
const pair = (expected: number | null, gl: number | null) => (expected === null && gl === null ? '—' : `${formatAmount(expected ?? 0)} · GL ${formatAmount(gl ?? 0)}`);

/** One run: counts and totals, then its differences grouped by check (paged per check). */
export function OperationalRunDrawer({ run, onClose }: { readonly run: OperationalRun; readonly onClose: () => void }) {
  const [check, setCheck] = useState<OperationalCheck | null>(null);
  const [journalId, setJournalId] = useState<string | null>(null);
  return (
    <Drawer open width={1200} title={`Operational reconciliation of ${formatDateTimeOrEmpty(run.startedAt)}`} onClose={onClose} destroyOnHidden>
      <RunSummary run={run} />
      {run.failureReason && <Alert className="my-3" type="error" showIcon message={run.failureReason} />}
      {run.truncated && <Alert className="my-3" type="info" showIcon message="More differences were found than are stored; the first ones are listed." />}
      <Tabs activeKey={check ?? 'all'} onChange={(k) => setCheck(k === 'all' ? null : (k as OperationalCheck))}
        items={[{ key: 'all', label: 'All' }, ...CHECKS.map((c) => ({ key: c, label: CHECK_LABEL[c] }))]} />
      <DifferencesTable key={check ?? 'all'} run={run} check={check} onOpenJournal={setJournalId} />
      {journalId && <JournalViewDrawer journalId={journalId} onClose={() => setJournalId(null)} onOpen={setJournalId} />}
    </Drawer>
  );
}

function RunSummary({ run }: { readonly run: OperationalRun }) {
  return (
    <Descriptions size="small" column={{ xs: 1, md: 3 }} items={[
      { key: 'o', label: 'Outcome', children: <Tag color={runColor(run.outcome)}>{run.outcome}</Tag> },
      { key: 't', label: 'Trigger', children: runLabel(run.trigger) },
      { key: 'b', label: 'By', children: userLabel(run.requestedByName) },
      { key: 'w', label: 'Document window', children: `${formatDate(run.windowFrom)} – ${formatDate(run.windowTo)}` },
      { key: 'd', label: 'Documents checked', children: count(run.documentsChecked) },
      { key: 'e', label: 'Open exceptions / pending events', children: `${count(run.openExceptions)} / ${count(run.pendingEvents)}` },
      { key: 's', label: 'Stock (Inventory · GL)', children: pair(run.stockExpected, run.stockGl) },
      { key: 'm', label: 'Metal payable (Purchasing · GL)', children: pair(run.payableExpected, run.payableGl) },
      { key: 'c', label: 'Customer old-gold payable (Sales · GL)', children: run.customerMetalApplicable ? pair(run.customerMetalExpected, run.customerMetalGl) : 'Not applicable' },
      { key: 'j', label: 'Unbilled job work · accrual GL', children: pair(run.accrualUnbilled, run.accrualGl) },
    ]} />
  );
}

interface TableProps { readonly run: OperationalRun; readonly check: OperationalCheck | null; readonly onOpenJournal: (id: string) => void }

function DifferencesTable({ run, check, onOpenJournal }: TableProps) {
  const [page, setPage] = useState(1);
  const detail = useAsyncData((signal) => operationalReconciliationService.run(run.id, check, page, PAGE_SIZE, signal), [run.id, check, page]);
  const columns = useMemo(() => differenceColumns(onOpenJournal), [onOpenJournal]);
  const differences = detail.state.data?.differences;
  if (detail.state.phase === 'failed' && !detail.state.data) return <LoadError error={detail.state.error} onRetry={() => void detail.reload()} />;
  return (
    <Table<OperationalDifference> rowKey="seq" size="small" columns={columns} dataSource={[...(differences?.items ?? [])]} loading={detail.state.phase === 'loading'}
      scroll={{ x: 1300 }} locale={{ emptyText: run.outcome === 'Matched' ? 'No differences – everything matches.' : 'No differences stored.' }}
      pagination={{ current: page, pageSize: PAGE_SIZE, total: differences?.totalCount ?? 0, hideOnSinglePage: true, onChange: setPage }} />
  );
}
