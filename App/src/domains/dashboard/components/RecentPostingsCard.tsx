import { ArrowRightOutlined } from '@ant-design/icons';
import { Card, Table, Tag, Typography } from 'antd';
import { useState } from 'react';
import { Link } from 'react-router';
import { JournalViewDrawer } from '@/domains/accounts/components/journals/JournalViewDrawer';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { toSearch } from '@/domains/reports/models/reportParams';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { DashboardPermissions, type DashboardFilter, type RecentPosting } from '../models/dashboardModels';

interface Props {
  readonly postings: readonly RecentPosting[];
  readonly filter: DashboardFilter;
}

function registerUrl(filter: DashboardFilter): string {
  return `/reports/journal-register?${toSearch({ from: filter.from, to: filter.to, ...(filter.unitIds.length > 0 ? { unitIds: filter.unitIds } : {}) })}`;
}

function columns(onOpen: ((id: string) => void) | null) {
  return [
    { key: 'number', title: 'Number', render: (_: unknown, r: RecentPosting) => (onOpen ? <Typography.Link onClick={() => onOpen(r.journalId)}>{r.number}</Typography.Link> : r.number) },
    { key: 'date', title: 'Date', render: (_: unknown, r: RecentPosting) => formatAccountingDate(r.date) },
    { key: 'type', title: 'Type', render: (_: unknown, r: RecentPosting) => <span className="flex flex-wrap gap-1"><Tag className="m-0!">{r.type}</Tag>{r.reversed && <Tag color="orange" className="m-0!">Reversed</Tag>}</span> },
    { key: 'branch', title: 'Branch', render: (_: unknown, r: RecentPosting) => r.unitName ?? '–' },
    { key: 'narration', title: 'Narration', ellipsis: true, render: (_: unknown, r: RecentPosting) => r.narration ?? '' },
    { key: 'amount', title: 'Amount', align: 'right' as const, render: (_: unknown, r: RecentPosting) => <Typography.Text strong className="tabular-nums">{formatAmount(r.amount)}</Typography.Text> },
  ];
}

/** Recent postings (ManagementDashboard.md §2.1): the last journals of the range in register order, newest first. */
export function RecentPostingsCard({ postings, filter }: Props) {
  const { has } = usePermissions();
  const [journalId, setJournalId] = useState<string | null>(null);
  const onOpen = has(DashboardPermissions.journalView) ? setJournalId : null;
  return (
    <Card title={<span>Recent postings<Typography.Text type="secondary" className="block text-xs font-normal">Newest first, in register order</Typography.Text></span>} extra={<Link to={registerUrl(filter)}>View all <ArrowRightOutlined /></Link>}>
      <Table<RecentPosting> size="small" pagination={false} rowKey="journalId" dataSource={[...postings]} columns={columns(onOpen)} scroll={{ x: 'max-content' }}
        locale={{ emptyText: 'No postings in this range.' }} />
      {journalId && <JournalViewDrawer journalId={journalId} onClose={() => setJournalId(null)} onOpen={setJournalId} />}
    </Card>
  );
}
