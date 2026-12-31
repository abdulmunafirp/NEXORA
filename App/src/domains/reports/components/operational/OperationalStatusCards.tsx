import { Alert, Card, Descriptions, Tag, Typography } from 'antd';
import { Link } from 'react-router';
import { formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import { CHECK_LABEL, type OperationalCheckStatus, type OperationalStatus } from '../../models/operationalModels';
import { count, runColor, runLabel } from '../statusLabels';

/** One card per check (result of the latest finished run), and the open exceptions / pending events of that run (§4.4). */
export function OperationalStatusCards({ status }: { readonly status: OperationalStatus }) {
  return (
    <div className="flex flex-col gap-4">
      <LatestRunAlert status={status} />
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2 2xl:grid-cols-4">
        {status.checks.map((c) => <CheckCard key={c.check} check={c} />)}
        <InFlightCard status={status} />
      </div>
    </div>
  );
}

function CheckCard({ check }: { readonly check: OperationalCheckStatus }) {
  const information = check.check === 'J';
  return (
    <Card size="small" title={CHECK_LABEL[check.check]}>
      <Descriptions column={1} size="small" items={[
        { key: 's', label: 'Result', children: <Tag color={information && check.status !== 'NotRun' ? 'blue' : runColor(check.status)}>{information && check.status !== 'NotRun' ? 'Information' : runLabel(check.status)}</Tag> },
        ...(information ? [] : [{ key: 'd', label: 'Differences', children: count(check.differences) }]),
        { key: 't', label: 'Last run', children: formatDateTimeOrEmpty(check.checkedAt) || '—' },
      ]} />
    </Card>
  );
}

function InFlightCard({ status }: { readonly status: OperationalStatus }) {
  return (
    <Card size="small" title="Open exceptions and pending events">
      <Descriptions column={1} size="small" items={[
        { key: 'e', label: 'Open posting exceptions', children: <Link to="/accounts/posting-exceptions">{count(status.openExceptions)}</Link> },
        { key: 'p', label: 'Events waiting for the Engine', children: count(status.pendingEvents) },
        { key: 's', label: 'Scheduled runs', children: status.scheduledRuns ? `Every ${count(status.intervalMinutes)} minutes (last ${status.lookbackDays} days)` : 'Off' },
      ]} />
    </Card>
  );
}

/** A run in progress, or the latest run failed (no drift claimed, OR-R5). */
function LatestRunAlert({ status }: { readonly status: OperationalStatus }) {
  const run = status.latestRun;
  if (run?.outcome === 'Running') return <Alert type="info" showIcon message={`A reconciliation is running (started ${formatDateTimeOrEmpty(run.startedAt)}).`} />;
  if (run?.outcome !== 'Failed') return null;
  return (
    <Alert type="error" showIcon message={`The last reconciliation (${formatDateTimeOrEmpty(run.startedAt)}) could not run.`}
      description={<Typography.Text>{run.failureReason}</Typography.Text>} />
  );
}
