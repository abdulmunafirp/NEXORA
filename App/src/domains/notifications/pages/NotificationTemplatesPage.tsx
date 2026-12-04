import { Card, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { TemplateDrawer } from '../components/templates/TemplateDrawer';
import { NotificationPermissions, type TemplateSummary } from '../models/notificationModels';
import { notificationService } from '../services/notificationService';

const COLUMNS: ColumnsType<TemplateSummary> = [
  { key: 'type', title: 'Notification', dataIndex: 'typeTitle' },
  { key: 'category', title: 'Category', dataIndex: 'category', width: 140, responsive: ['md'] },
  { key: 'channel', title: 'Channel', width: 110, render: (_: unknown, t) => (t.channel === 'Email' ? 'Email' : 'In-app') },
  { key: 'text', title: 'Text', width: 150, render: (_: unknown, t) => (t.overridden ? <Tag color="blue">Company text</Tag> : <Tag>Standard</Tag>) },
  { key: 'updated', title: 'Updated', width: 180, responsive: ['lg'], render: (_: unknown, t) => formatDateTime(t.updatedAt) },
];

/** Administration → Notification templates (Notifications.md §1.2, §4; N4). */
export default function NotificationTemplatesPage() {
  const { state, reload } = useAsyncData((signal) => notificationService.templates(signal), []);
  const { has } = usePermissions();
  const [opened, setOpened] = useState<TemplateSummary | null>(null);
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Notification templates" titleExtra={<ScreenHelpButton />} subtitle="Texts of the in-app notifications and emails of the active company." />
      <Card>
        {state.phase === 'failed' && !state.data ? <LoadError error={state.error} onRetry={() => void reload()} /> : (
          <Table<TemplateSummary> rowKey={(t) => `${t.typeCode}:${t.channel}`} size="small" pagination={false} loading={state.phase === 'loading'} columns={COLUMNS}
            dataSource={[...(state.data ?? [])]} onRow={(t) => ({ onClick: () => setOpened(t), className: 'cursor-pointer' })} />
        )}
      </Card>
      {opened && <TemplateDrawer typeCode={opened.typeCode} channel={opened.channel} canConfigure={has(NotificationPermissions.templateConfigure)} onClose={() => setOpened(null)} onChanged={() => void reload()} />}
    </div>
  );
}