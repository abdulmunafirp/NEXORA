import { Alert, Card, Descriptions, Tag, Typography } from 'antd';
import { formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import type { ProjectionStatus } from '../models/projectionModels';
import { OperationalDataCard } from './OperationalDataCard';
import { checksumLabel, companyStatusColor, companyStatusLabel, count, freshnessTag, runColor, runLabel } from './statusLabels';

const orDash = (value: string) => value || '—';

/** Load state, freshness, reconciliation and last rebuild of the active company (C2 plan §6.2). */
export function StatusCards({ status }: { readonly status: ProjectionStatus }) {
  return (
    <div className="grid grid-cols-1 gap-4 lg:grid-cols-2 2xl:grid-cols-4">
      <LoadCard status={status} />
      <FreshnessCard status={status} />
      <ReconciliationCard status={status} />
      <RebuildCard status={status} />
      <OperationalDataCard status={status.operational} />
    </div>
  );
}

function LoadCard({ status }: { readonly status: ProjectionStatus }) {
  return (
    <Card title="Load state" size="small">
      <Descriptions column={1} size="small" items={[
        { key: 's', label: 'Status', children: <Tag color={companyStatusColor(status.status)}>{companyStatusLabel(status.status)}</Tag> },
        { key: 'l', label: 'Loaded at', children: orDash(formatDateTimeOrEmpty(status.loadedAt)) },
        { key: 'r', label: 'Ledger lines', children: count(status.ledgerLines) },
        { key: 'c', label: 'Reference data', children: `${status.counts.accounts} accounts · ${status.counts.periods} periods · ${status.counts.parties} parties` },
        ...(status.pendingSyncs.length > 0 ? [{ key: 'p', label: 'Waiting to sync', children: status.pendingSyncs.join(', ') }] : []),
      ]} />
      {status.faultMessage && (
        <Alert className="mt-2" type="warning" showIcon message={status.faultMessage}
          {...(status.nextAttemptAt ? { description: `Next attempt at ${formatDateTimeOrEmpty(status.nextAttemptAt)}.` } : {})} />
      )}
    </Card>
  );
}

function FreshnessCard({ status }: { readonly status: ProjectionStatus }) {
  const f = status.freshness;
  const tag = freshnessTag(f.stale, f.pendingPostings);
  return (
    <Card title="Freshness" size="small" extra={<Tag color={tag.color}>{tag.text}</Tag>}>
      <Descriptions column={1} size="small" items={[
        { key: 'd', label: 'Data as of', children: formatDateTimeOrEmpty(f.dataAsOf) || 'No postings yet' },
        { key: 'p', label: 'Postings waiting', children: count(f.pendingPostings) },
        { key: 'g', label: 'Waiting for', children: f.pendingPostings > 0 ? `${f.lagSeconds} s` : '—' },
        { key: 'e', label: 'Accounting Engine checked', children: formatDateTimeOrEmpty(f.engineCheckedAt) || 'Not checked yet' },
      ]} />
    </Card>
  );
}

function ReconciliationCard({ status }: { readonly status: ProjectionStatus }) {
  const last = status.lastReconciliation;
  return (
    <Card title="Reconciliation" size="small" extra={<Tag color={runColor(status.reconciliationStatus)}>{runLabel(status.reconciliationStatus)}</Tag>}>
      <Descriptions column={1} size="small" items={[
        { key: 'r', label: 'Last reconciled', children: orDash(formatDateTimeOrEmpty(status.lastReconciledAt)) },
        { key: 'l', label: 'Last run', children: last ? <Tag color={runColor(last.status)}>{last.status}</Tag> : '—' },
        { key: 'd', label: 'Differences', children: last ? count(last.differences) : '—' },
      ]} />
      {status.reconciliationStatus === 'Drift' && (
        <Alert className="mt-2" type="warning" showIcon message="Reporting data differs from the Accounting Engine."
          description="Open the drifted run below to see the differences. A user with the rebuild permission can rebuild the reporting data." />
      )}
    </Card>
  );
}

function RebuildCard({ status }: { readonly status: ProjectionStatus }) {
  const last = status.lastRebuild;
  return (
    <Card title="Last rebuild" size="small" extra={last ? <Tag color={runColor(last.status)}>{last.status}</Tag> : null}>
      {last ? (
        <Descriptions column={1} size="small" items={[
          { key: 'k', label: 'Kind', children: runLabel(last.kind) },
          { key: 'a', label: 'Requested', children: `${formatDateTimeOrEmpty(last.requestedAt)} · ${userLabel(last.requestedByName)}` },
          { key: 'n', label: 'Rows', children: `${count(last.entriesLoaded)} ledger lines · ${count(last.openItemsLoaded)} open items` },
          { key: 'm', label: 'Checksums', children: checksumLabel(last.matched, true) },
          ...(last.message ? [{ key: 'x', label: 'Message', children: last.message }] : []),
        ]} />
      ) : <Typography.Text type="secondary">No rebuild yet.</Typography.Text>}
    </Card>
  );
}
