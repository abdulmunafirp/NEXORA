import { Card, Tabs } from 'antd';
import { PageHeader } from '@/shared/components/PageHeader';
import { InboxList } from '../components/InboxList';
import { PreferencesPanel } from '../components/PreferencesPanel';

/** Notifications (shell page, N12): the inbox of the current company and the email preferences. */
export default function NotificationsPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Notifications" subtitle="Approvals, posting exceptions and other messages for you in the active company." />
      <Card>
        <Tabs items={[
          { key: 'inbox', label: 'Inbox', children: <InboxList /> },
          { key: 'preferences', label: 'Email preferences', children: <PreferencesPanel /> },
        ]} />
      </Card>
    </div>
  );
}