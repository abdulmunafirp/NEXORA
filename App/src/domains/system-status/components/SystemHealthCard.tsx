import { ReloadOutlined } from '@ant-design/icons';
import { Alert, Badge, Button, Card, List, Skeleton, Typography } from 'antd';
import type { BadgeProps } from 'antd';
import type { HealthStatus, SystemHealth } from '../models/systemHealth';
import { useSystemHealth, type SystemHealthState } from '../hooks/useSystemHealth';

const BADGE_STATUS: Readonly<Record<HealthStatus, NonNullable<BadgeProps['status']>>> = {
  Healthy: 'success',
  Degraded: 'warning',
  Unhealthy: 'error',
  Unknown: 'default',
};

function HealthDetails({ health }: { readonly health: SystemHealth }) {
  return (
    <>
      <Badge status={BADGE_STATUS[health.status]} text={<Typography.Text strong>{health.status}</Typography.Text>} />
      <List
        className="mt-3"
        size="small"
        dataSource={health.checks}
        locale={{ emptyText: 'The gateway has no downstream readiness checks.' }}
        renderItem={(check) => (
          <List.Item extra={<Typography.Text type="secondary">{check.durationMs} ms</Typography.Text>}>
            <Badge status={BADGE_STATUS[check.status]} text={check.name} />
          </List.Item>
        )}
      />
      <Typography.Text type="secondary" className="mt-2 block text-xs">
        Last checked {health.checkedAt.toLocaleTimeString()}
      </Typography.Text>
    </>
  );
}

function HealthBody({ state }: { readonly state: SystemHealthState }) {
  if (state.phase === 'loading') {
    return <Skeleton active paragraph={{ rows: 2 }} />;
  }
  if (state.phase === 'failed') {
    return <Alert type="error" showIcon message="Gateway unreachable" description={state.message} />;
  }
  return <HealthDetails health={state.health} />;
}

/** Shows whether the API Gateway is ready to serve requests. */
export function SystemHealthCard() {
  const { state, refresh } = useSystemHealth();
  return (
    <Card
      title="API Gateway status"
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void refresh()} loading={state.phase === 'loading'}>
          Refresh
        </Button>
      }
    >
      <HealthBody state={state} />
    </Card>
  );
}
