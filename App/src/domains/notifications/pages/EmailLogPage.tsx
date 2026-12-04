import { Card, DatePicker, Segmented, Table } from 'antd';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { emailLogColumns } from '../components/emailLogColumns';
import { EMAIL_STATUSES, NotificationPermissions, type EmailLogFilter, type EmailMessage, type EmailStatus } from '../models/notificationModels';
import { notificationService } from '../services/notificationService';

const PAGE_SIZE = 20;
const STATUS_OPTIONS = ['All', ...EMAIL_STATUSES];

/** Administration → Email delivery log (Notifications.md §1.6, §4): messages of the active company, addresses masked. */
export default function EmailLogPage() {
  const { has } = usePermissions();
  const [filter, setFilter] = useState<EmailLogFilter>({ status: null, from: null, to: null, pageNumber: 1, pageSize: PAGE_SIZE });
  const { state, reload } = useAsyncData((signal) => notificationService.emails(filter, signal), [filter]);
  const { run } = useAction();
  const retry = (m: EmailMessage) => void run(() => notificationService.retryEmail(m.id), { success: 'The email is queued again.' }).then(() => void reload());
  const setRange = (range: [Dayjs | null, Dayjs | null] | null) =>
    setFilter({ ...filter, from: range?.[0]?.format('YYYY-MM-DD') ?? null, to: range?.[1]?.format('YYYY-MM-DD') ?? null, pageNumber: 1 });
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Email delivery log" titleExtra={<ScreenHelpButton />} subtitle="Notification emails of the active company: queued, sent, failed and suppressed." />
      <Card>
        <div className="mb-3 flex flex-wrap items-center gap-3">
          <Segmented value={filter.status ?? 'All'} options={STATUS_OPTIONS} onChange={(v) => setFilter({ ...filter, status: v === 'All' ? null : (v as EmailStatus), pageNumber: 1 })} />
          <DatePicker.RangePicker allowEmpty={[true, true]} onChange={(range) => setRange(range)} />
        </div>
        {state.phase === 'failed' && !state.data ? <LoadError error={state.error} onRetry={() => void reload()} /> : (
          <Table<EmailMessage> rowKey="id" size="small" loading={state.phase === 'loading'} columns={emailLogColumns(has(NotificationPermissions.deliveryRetry), retry)}
            dataSource={[...(state.data?.items ?? [])]} scroll={{ x: 900 }} locale={{ emptyText: 'No emails.' }}
            pagination={{ current: filter.pageNumber, pageSize: PAGE_SIZE, total: state.data?.totalCount ?? 0, hideOnSinglePage: true, onChange: (pageNumber) => setFilter({ ...filter, pageNumber }) }} />
        )}
      </Card>
    </div>
  );
}