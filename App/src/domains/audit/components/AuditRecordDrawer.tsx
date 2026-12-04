import { Descriptions, Drawer, Skeleton, Typography } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useAuditRecord } from '../hooks/useAuditData';
import { formatValue, userLabel, type AuditRecord } from '../models/auditModels';
import { OutcomeTag } from './AuditCells';
import { ValueDiffTable } from './ValueDiffTable';

const dash = (value: string | number | null | undefined) => (value === null || value === undefined || value === '' ? '—' : value);

function RecordFacts({ record }: { readonly record: AuditRecord }) {
  return (
    <Descriptions size="small" bordered column={1} className="mb-6">
      <Descriptions.Item label="When">{formatDateTime(record.occurredAt)}</Descriptions.Item>
      <Descriptions.Item label="Action">{record.action}</Descriptions.Item>
      <Descriptions.Item label="Outcome"><OutcomeTag outcome={record.outcome} /></Descriptions.Item>
      <Descriptions.Item label="Summary">{record.summary}</Descriptions.Item>
      <Descriptions.Item label="Category">{record.category}</Descriptions.Item>
      <Descriptions.Item label="Service">{record.sourceService}</Descriptions.Item>
      <Descriptions.Item label="User">{userLabel(record)}{record.username && <Typography.Text type="secondary"> · {record.userId}</Typography.Text>}</Descriptions.Item>
      <Descriptions.Item label="Organisation">{dash(record.organizationId)}</Descriptions.Item>
      <Descriptions.Item label="Entity">{record.entityType ? `${record.entityType} ${record.entityId ?? ''}` : '—'}</Descriptions.Item>
      <Descriptions.Item label="Client">{[record.clientIp, record.userAgent].filter(Boolean).join(' · ') || '—'}</Descriptions.Item>
      <Descriptions.Item label="Correlation id">{dash(record.correlationId)}</Descriptions.Item>
      <Descriptions.Item label="Sequence">{record.sequenceNumber}</Descriptions.Item>
    </Descriptions>
  );
}

function RecordBody({ record }: { readonly record: AuditRecord }) {
  return (
    <>
      <RecordFacts record={record} />
      <Typography.Title level={5}>Changes</Typography.Title>
      <ValueDiffTable previous={record.previousValues} next={record.newValues} />
      {record.metadata && (
        <>
          <Typography.Title level={5} className="mt-6!">Metadata</Typography.Title>
          <Typography.Paragraph code className="break-all">{formatValue(record.metadata)}</Typography.Paragraph>
        </>
      )}
    </>
  );
}

/** One audit record with the field-level diff of its values (AuditTrail.md §1.5). Opening it is audited by the server. */
export function AuditRecordDrawer({ id, onClose }: { readonly id: string; readonly onClose: () => void }) {
  const drawerSize = useDrawerSize(640);
  const { state, reload } = useAuditRecord(id);
  return (
    <Drawer open title="Audit record" size={drawerSize} onClose={onClose} destroyOnHidden>
      {state.phase === 'failed' && <LoadError error={state.error} onRetry={() => void reload()} />}
      {state.phase === 'loading' && <Skeleton active paragraph={{ rows: 10 }} />}
      {state.phase === 'loaded' && state.data && <RecordBody record={state.data} />}
    </Drawer>
  );
}
