import { CheckOutlined, InboxOutlined } from '@ant-design/icons';
import { Badge, Button, List, Segmented, Space, Tag, Typography } from 'antd';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { AppNotification, InboxStatus } from '../models/notificationModels';
import { announceNotificationsChanged } from '../models/notificationEvents';
import { notificationService } from '../services/notificationService';

const PAGE_SIZE = 20;
const FILTERS: { label: string; value: InboxStatus }[] = [{ label: 'Unread', value: 'unread' }, { label: 'All', value: 'all' }, { label: 'Archived', value: 'archived' }];

interface ItemProps {
  readonly notification: AppNotification;
  readonly onOpen: () => void;
  readonly onRead: () => void;
  readonly onArchive: () => void;
}

function InboxItem({ notification: n, onOpen, onRead, onArchive }: ItemProps) {
  const actions = [
    ...(n.readAt ? [] : [<Button key="read" type="link" size="small" icon={<CheckOutlined />} onClick={onRead}>Mark read</Button>]),
    ...(n.archivedAt ? [] : [<Button key="archive" type="link" size="small" icon={<InboxOutlined />} onClick={onArchive}>Archive</Button>]),
  ];
  return (
    <List.Item actions={actions}>
      <List.Item.Meta
        title={<Space wrap><Badge status={n.readAt ? 'default' : 'processing'} /><Typography.Link onClick={onOpen}>{n.title}</Typography.Link><Tag>{n.category}</Tag></Space>}
        description={<div className="flex flex-col"><span>{n.body}</span><Typography.Text type="secondary" className="text-xs">{formatDateTime(n.lastOccurredAt)}</Typography.Text></div>} />
    </List.Item>
  );
}

/** Inbox of the current company (N6): filter, open the link (marks read), mark read, archive, mark all read. */
export function InboxList() {
  const [status, setStatus] = useState<InboxStatus>('unread');
  const [page, setPage] = useState(1);
  const navigate = useNavigate();
  const { run } = useAction();
  const { state, reload } = useAsyncData((signal) => notificationService.list(status, page, PAGE_SIZE, signal), [status, page]);
  const act = (work: () => Promise<unknown>) => void run(work).then(() => { announceNotificationsChanged(); void reload(); });
  const open = (n: AppNotification) => void run(() => notificationService.markRead(n.id)).then(() => { announceNotificationsChanged(); if (n.link) void navigate(n.link); else void reload(); });
  if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <Segmented value={status} options={FILTERS} onChange={(v) => { setStatus(v); setPage(1); }} />
        <Button onClick={() => act(() => notificationService.markAllRead())}>Mark all read</Button>
      </div>
      <List loading={state.phase === 'loading'} dataSource={[...(state.data?.items ?? [])]} locale={{ emptyText: 'No notifications.' }}
        pagination={{ current: page, pageSize: PAGE_SIZE, total: state.data?.totalCount ?? 0, hideOnSinglePage: true, onChange: setPage }}
        renderItem={(n) => <InboxItem notification={n} onOpen={() => open(n)} onRead={() => act(() => notificationService.markRead(n.id))} onArchive={() => act(() => notificationService.archive(n.id))} />} />
    </div>
  );
}