import { AuditOutlined, ExclamationCircleOutlined } from '@ant-design/icons';
import { Alert, Button, Card, Skeleton, Tag, Typography } from 'antd';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import type { ApprovalInstance } from '@/domains/accounts/models/approvalModels';
import type { PostingException } from '@/domains/accounts/models/postingExceptionModels';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import type { PagedResult } from '@/shared/api/apiTypes';
import { LoadError } from '@/shared/components/LoadError';
import type { AsyncData } from '@/shared/hooks/useAsyncData';
import { chartColors } from '@/shared/theme/theme';
import { countsByType, oldestApprovals, oldestException, waitingTime, type AttentionData } from '../models/attention';
import { SERIES } from './chartTheme';

interface PanelProps {
  readonly icon: ReactNode;
  readonly title: string;
  readonly count: number;
  readonly action: ReactNode;
  readonly children?: ReactNode;
}

/** One kind of pending work: icon, the count, its action and the details. */
function Panel({ icon, title, count, action, children }: PanelProps) {
  return (
    <div className="flex flex-1 flex-col gap-3 rounded-lg border border-line p-4">
      <div className="flex items-center gap-3">
        <span className="flex size-10 items-center justify-center rounded-lg text-lg" style={{ background: chartColors.tint.orange, color: SERIES.second }} aria-hidden>{icon}</span>
        <div className="flex-1">
          <Typography.Text type="secondary" className="block text-xs">{title}</Typography.Text>
          <span className="block text-xl font-semibold leading-tight text-ink">{count}</span>
        </div>
        {action}
      </div>
      {children}
    </div>
  );
}

function ApprovalRow({ item }: { readonly item: ApprovalInstance }) {
  return (
    <div className="flex items-center justify-between gap-3 text-sm">
      <span className="min-w-0 truncate">
        <Link to="/accounts/approvals">{item.summary.reference}</Link>
        <Typography.Text type="secondary"> · {item.transactionTypeName}{item.unitCode ? ` · ${item.unitCode}` : ''}{item.initiatorName ? ` · by ${item.initiatorName}` : ''}</Typography.Text>
      </span>
      <span className="flex shrink-0 items-center gap-2">
        <span className="tabular-nums">{formatAmount(item.amount)} {item.currencyCode}</span>
        <Tag className="m-0!">{waitingTime(item.createdAt)}</Tag>
      </span>
    </div>
  );
}

function Approvals({ page }: { readonly page: PagedResult<ApprovalInstance> }) {
  return (
    <Panel icon={<AuditOutlined />} title="Awaiting my approval" count={page.totalCount} action={<Link to="/accounts/approvals"><Button size="small">Review</Button></Link>}>
      <div className="flex flex-wrap gap-1.5">{countsByType(page.items).map(([type, n]) => <Tag key={type} className="m-0!">{type} · {n}</Tag>)}</div>
      <div className="flex flex-col gap-2">{oldestApprovals(page.items).map((i) => <ApprovalRow key={i.id} item={i} />)}</div>
    </Panel>
  );
}

function Exceptions({ page }: { readonly page: PagedResult<PostingException> }) {
  const oldest = oldestException(page.items);
  return (
    <Panel icon={<ExclamationCircleOutlined />} title="Open posting exceptions" count={page.totalCount} action={<Link to="/accounts/posting-exceptions"><Button size="small">Resolve</Button></Link>}>
      {oldest && <Typography.Text type="secondary" className="text-sm">Oldest waiting {waitingTime(oldest)}. Postings that failed are held here until they are retried or discarded.</Typography.Text>}
    </Panel>
  );
}

/** Needs attention (ManagementDashboard.md §2.4): live approvals waiting for me and open posting exceptions; hidden when empty. */
export function NeedsAttentionCard({ state, onRetry }: { readonly state: AsyncData<AttentionData>; readonly onRetry: () => void }) {
  if (state.phase === 'failed' && !state.data) return <Card title="Needs attention"><LoadError error={state.error} onRetry={onRetry} /></Card>;
  if (!state.data) return <Card title="Needs attention"><Skeleton active paragraph={{ rows: 2 }} /></Card>;
  const { approvals, exceptions } = state.data;
  const hasApprovals = (approvals?.totalCount ?? 0) > 0;
  const hasExceptions = (exceptions?.totalCount ?? 0) > 0;
  if (!hasApprovals && !hasExceptions) return null;
  return (
    <Card title="Needs attention">
      {state.phase === 'failed' && <Alert className="mb-3" type="warning" showIcon message="Could not refresh; showing the last loaded figures." />}
      <div className="flex flex-col gap-4 lg:flex-row">
        {hasApprovals && approvals && <Approvals page={approvals} />}
        {hasExceptions && exceptions && <Exceptions page={exceptions} />}
      </div>
    </Card>
  );
}
