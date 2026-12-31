import { BellOutlined } from '@ant-design/icons';
import { Badge, Button, Empty, List, Popover, Spin, Typography } from 'antd';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useUnreadCount } from '../hooks/useUnreadCount';
import type { AppNotification } from '../models/notificationModels';
import { announceNotificationsChanged } from '../models/notificationEvents';
import { notificationService } from '../services/notificationService';

const LATEST = 5;

interface LatestProps {
  readonly onOpen: (notification: AppNotification) => void;
  readonly onAllRead: () => void;
  readonly onViewAll: () => void;
}

/** The latest unread notifications, loaded when the popover opens. */
function LatestNotifications({ onOpen, onAllRead, onViewAll }: LatestProps) {
  const { state } = useAsyncData((signal) => notificationService.list('unread', 1, LATEST, signal), []);
  const items = state.data?.items ?? [];
  return (
    <div className="flex w-80 max-w-[85vw] flex-col gap-2">
      <div className="flex items-center justify-between">
        <Typography.Text strong>Notifications</Typography.Text>
        <Button type="link" size="small" disabled={items.length === 0} onClick={onAllRead}>Mark all read</Button>
      </div>
      <Spin spinning={state.phase === 'loading'}>
        {items.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="No unread notifications" /> : (
          <List size="small" dataSource={[...items]} renderItem={(n) => (
            <List.Item className="cursor-pointer" onClick={() => onOpen(n)}>
              <List.Item.Meta title={n.title} description={<Typography.Text type="secondary" className="text-xs">{formatDateTime(n.lastOccurredAt)}</Typography.Text>} />
            </List.Item>
          )} />
        )}
      </Spin>
      <Button block onClick={onViewAll}>View all</Button>
    </div>
  );
}

/** Footer bell (Notifications.md §4): unread count of the current company, latest unread in a popover. */
export function NotificationBell() {
  const { count, reload } = useUnreadCount();
  const [open, setOpen] = useState(false);
  const navigate = useNavigate();
  const go = (path: string) => { setOpen(false); void navigate(path); };
  const onOpen = (n: AppNotification) => void notificationService.markRead(n.id).finally(() => { announceNotificationsChanged(); go(n.link ?? '/notifications'); });
  const onAllRead = () => void notificationService.markAllRead().finally(() => { announceNotificationsChanged(); void reload(); setOpen(false); });
  return (
    <Popover open={open} onOpenChange={setOpen} trigger="click" placement="topRight" destroyOnHidden
      content={<LatestNotifications onOpen={onOpen} onAllRead={onAllRead} onViewAll={() => go('/notifications')} />}>
      <Button type="text" size="small" aria-label={count > 0 ? `Notifications, ${count} unread` : 'Notifications'}
        icon={<Badge count={count} size="small" overflowCount={99}><BellOutlined className="text-base" /></Badge>} />
    </Popover>
  );
}
