import { Alert, Switch, Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { LoadError } from '@/shared/components/LoadError';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { NotificationPreference } from '../models/notificationModels';
import { notificationService } from '../services/notificationService';

function columns(onChange: (category: string, enabled: boolean) => void): ColumnsType<NotificationPreference> {
  return [
    { key: 'category', title: 'Category', dataIndex: 'category', width: 160 },
    { key: 'types', title: 'Notifications', render: (_: unknown, p) => p.types.join(', ') },
    {
      key: 'email', title: 'Email', width: 140,
      render: (_: unknown, p) => <Switch checked={p.emailEnabled} disabled={p.locked} checkedChildren="On" unCheckedChildren="Off" aria-label={`Email for ${p.category}`} onChange={(v) => onChange(p.category, v)} />,
    },
  ];
}

/** Email on / off per category (Notifications.md §1.8); in-app is always on, mandatory (security) emails cannot be switched off. */
export function PreferencesPanel() {
  const { state, reload } = useAsyncData((signal) => notificationService.preferences(signal), []);
  const { run } = useAction();
  const change = (category: string, enabled: boolean) => void run(() => notificationService.setPreference(category, enabled), { success: 'Preference saved.' }).then(() => void reload());
  if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
  return (
    <div className="flex flex-col gap-3">
      <Alert type="info" showIcon message="Notifications always appear here in the application. Choose which categories are also sent to you by email." />
      <Table<NotificationPreference> rowKey="category" size="small" pagination={false} loading={state.phase === 'loading'} columns={columns(change)} dataSource={[...(state.data ?? [])]} />
      <Typography.Text type="secondary">Security emails (such as password reset) are always sent.</Typography.Text>
    </div>
  );
}