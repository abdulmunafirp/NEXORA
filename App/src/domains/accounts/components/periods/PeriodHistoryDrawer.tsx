import { Drawer, Empty, Skeleton, Tag, Timeline, Typography } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { usePeriodHistory } from '../../hooks/useCalendarData';
import { PERIOD_STATUS_VIEW, type FinancialPeriod, type PeriodStatusChange } from '../../models/calendarModels';

interface PeriodHistoryDrawerProps {
  readonly period: FinancialPeriod;
  readonly onClose: () => void;
}

function ChangeItem({ change }: { readonly change: PeriodStatusChange }) {
  return (
    <div>
      <div><Tag>{PERIOD_STATUS_VIEW[change.fromStatus].label}</Tag>→ <Tag color={PERIOD_STATUS_VIEW[change.toStatus].color}>{PERIOD_STATUS_VIEW[change.toStatus].label}</Tag></div>
      <Typography.Text type="secondary">{formatDateTime(change.changedAt)} · {userLabel(change.changedByName)}</Typography.Text>
      {change.reason && <div>Reason: {change.reason}</div>}
    </div>
  );
}

/** Every status change of a period, newest first (FinancialPeriods.md §1.2). */
export function PeriodHistoryDrawer({ period, onClose }: PeriodHistoryDrawerProps) {
  const size = useDrawerSize(420);
  const { state, reload } = usePeriodHistory(period.id);
  const body = () => {
    if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active />;
    if (state.data.length === 0) return <Empty description="No status changes yet." />;
    return <Timeline items={state.data.map((change) => ({ key: change.changedAt, children: <ChangeItem change={change} /> }))} />;
  };
  return <Drawer open title={`History of ${period.name}`} onClose={onClose} size={size} destroyOnHidden>{body()}</Drawer>;
}
