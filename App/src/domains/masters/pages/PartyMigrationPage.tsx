import { PlayCircleOutlined, ReloadOutlined } from '@ant-design/icons';
import { Button, Card, Popconfirm, Space } from 'antd';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { PartyMigrationTable } from '../components/PartyMigrationTable';
import { usePartyMigration } from '../hooks/usePartyMigration';
import { MastersPermissions } from '../models/mastersPermissions';

/** Administration → Party migration (PartyMaster.md §1.8): Phase 2B parties imported into the Party service per company. */
export default function PartyMigrationPage() {
  const { status, start, busy } = usePartyMigration();
  const canRun = usePermissions().has(MastersPermissions.migrationRun);
  const actions = (
    <Space wrap>
      <Button icon={<ReloadOutlined />} onClick={() => void status.reload()}>Refresh</Button>
      {canRun && (
        <Popconfirm title="Run the migration for every company that is not migrated yet?" onConfirm={() => start(null)}>
          <Button type="primary" icon={<PlayCircleOutlined />} loading={busy}>Run migration</Button>
        </Popconfirm>
      )}
    </Space>
  );
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Party migration" titleExtra={<ScreenHelpButton />} subtitle="Customers and suppliers moved from the Accounting Engine to the Party service, per company." actions={actions} />
      <Card>
        {status.state.phase === 'failed' && !status.state.data
          ? <LoadError error={status.state.error} onRetry={() => void status.reload()} />
          : <PartyMigrationTable rows={status.state.data ?? []} loading={status.state.phase === 'loading' || busy} onRun={canRun ? start : undefined} busy={busy} />}
      </Card>
    </div>
  );
}
