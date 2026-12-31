import { PlayCircleOutlined } from '@ant-design/icons';
import { Table, Tag, Typography } from 'antd';
import { TABLE_BODY_MAX_HEIGHT } from '@/shared/components/data-table/tableLayout';
import { IconAction } from '@/shared/components/IconAction';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { formatDifferences, MIGRATION_STATE_COLOR, type PartyMigration } from '../models/partyMasterModels';

interface PartyMigrationTableProps {
  readonly rows: readonly PartyMigration[];
  readonly loading: boolean;
  /** Runs the import of one company; omitted when the user may only look. */
  readonly onRun?: ((organizationId: string) => void) | undefined;
  readonly busy: boolean;
}

const COLUMNS = [
  { key: 'company', title: 'Company', render: (_: unknown, m: PartyMigration) => <span><b>{m.organizationCode ?? ''}</b> {m.organizationName ?? m.organizationId}</span> },
  { key: 'state', title: 'State', width: 110, render: (_: unknown, m: PartyMigration) => <Tag color={MIGRATION_STATE_COLOR[m.state]}>{m.state}</Tag> },
  { key: 'counts', title: 'Imported / source', width: 150, align: 'right' as const, render: (_: unknown, m: PartyMigration) => <span className="tabular-nums">{m.importedCount} / {m.sourceCount}</span> },
  { key: 'checksum', title: 'Checksum', width: 120, render: (_: unknown, m: PartyMigration) => (m.checksumMatches ? <Tag color="success">Matches</Tag> : <Tag color="warning">Differs</Tag>) },
  { key: 'attempts', title: 'Attempts', width: 100, align: 'right' as const, responsive: ['md' as const], render: (_: unknown, m: PartyMigration) => m.attempts },
  { key: 'started', title: 'Started', width: 220, responsive: ['lg' as const], render: (_: unknown, m: PartyMigration) => (m.startedAt ? `${formatDateTime(m.startedAt)} · ${userLabel(m.startedBy)}` : '') },
  { key: 'completed', title: 'Completed', width: 170, responsive: ['lg' as const], render: (_: unknown, m: PartyMigration) => (m.completedAt ? formatDateTime(m.completedAt) : '') },
];

function Differences({ migration }: { readonly migration: PartyMigration }) {
  return (
    <div className="flex flex-col gap-1">
      <Typography.Text strong>Differences between the Engine export and the import</Typography.Text>
      <pre className="m-0 max-h-80 overflow-auto rounded border border-line p-3 text-xs">{formatDifferences(migration.differences ?? '')}</pre>
    </div>
  );
}

/** Per company: state, counts, checksum, attempts, run times; companies with differences expand to show them. */
export function PartyMigrationTable({ rows, loading, onRun, busy }: PartyMigrationTableProps) {
  const runColumn = { key: 'run', width: 70, render: (_: unknown, m: PartyMigration) => (m.state === 'Migrated' || !onRun ? null
    : <IconAction title="Run the migration of this company" tone="edit" icon={<PlayCircleOutlined />} disabled={busy || m.state === 'Running'} onClick={() => onRun(m.organizationId)} />) };
  return (
    <Table<PartyMigration> rowKey="organizationId" size="middle" pagination={false} loading={loading} dataSource={[...rows]}
      columns={onRun ? [...COLUMNS, runColumn] : COLUMNS} scroll={{ x: 1040, y: TABLE_BODY_MAX_HEIGHT }} locale={{ emptyText: 'No companies to migrate.' }}
      expandable={{ rowExpandable: (m) => !!m.differences, expandedRowRender: (m) => <Differences migration={m} /> }} />
  );
}
