import { Alert, Card, Descriptions, Tag } from 'antd';
import { formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import type { OperationalDataStatus } from '../models/projectionModels';
import { companyStatusColor, companyStatusLabel, count, runColor, runLabel } from './statusLabels';

const orDash = (value: string) => value || '—';

/** Last operational load / rebuild in one line ("Operational load · Completed · 1,204 records"). */
function lastRunText(status: OperationalDataStatus) {
  const run = status.lastRun;
  if (!run) return '—';
  return <><Tag color={runColor(run.status)}>{run.status}</Tag>{`${runLabel(run.kind)} · ${count(run.entriesLoaded)} records`}</>;
}

/**
 * Operational data (OperationalReports.md §1.3, C12 plan E-C12-7): the projected Sales and Purchasing documents and orders behind the
 * sales / purchase registers, GST summary and order book. Loaded on the first operational report, then kept by the owners' events.
 */
export function OperationalDataCard({ status }: { readonly status: OperationalDataStatus }) {
  return (
    <Card title="Operational data" size="small" extra={<Tag color={companyStatusColor(status.status)}>{companyStatusLabel(status.status)}</Tag>}>
      <Descriptions column={1} size="small" items={[
        { key: 'l', label: 'Loaded at', children: orDash(formatDateTimeOrEmpty(status.loadedAt)) },
        { key: 'e', label: 'Newest document', children: orDash(formatDateTimeOrEmpty(status.lastEventAt)) },
        { key: 'r', label: 'Last run', children: lastRunText(status) },
        ...(status.pendingResyncs.length > 0 ? [{ key: 'p', label: 'Waiting to re-read', children: status.pendingResyncs.join(', ') }] : []),
      ]} />
      {status.status === 'NotLoaded' && (
        <Alert className="mt-2" type="info" showIcon message="Loaded when an operational report is first opened." />
      )}
    </Card>
  );
}
