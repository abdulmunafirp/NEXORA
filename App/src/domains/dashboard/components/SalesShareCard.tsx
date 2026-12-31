import { Card, Progress, Skeleton, Typography } from 'antd';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import { LoadError } from '@/shared/components/LoadError';
import type { AsyncData } from '@/shared/hooks/useAsyncData';
import { shareOf, type SalesInsights, type SalesShare } from '../models/salesInsights';

interface RowProps {
  readonly row: SalesShare;
  readonly whole: number;
  readonly color: string;
}

/** A ranked part: name, amount, a bar of its share and the share with the net weight in words. */
function ShareRow({ row, whole, color }: RowProps) {
  const share = shareOf(row.total, whole);
  return (
    <li className="flex flex-col gap-1">
      <div className="flex items-baseline justify-between gap-3 text-sm">
        <span className="truncate text-ink">{row.name}</span>
        <span className="font-semibold tabular-nums text-ink">{formatAmount(row.total)}</span>
      </div>
      <Progress className="m-0!" percent={share} showInfo={false} size="small" strokeColor={color} aria-hidden />
      <Typography.Text type="secondary" className="text-xs">{share.toFixed(1)}% of sales · {formatWeight(row.netWeight)}</Typography.Text>
    </li>
  );
}

interface Props {
  readonly title: string;
  readonly subtitle: string;
  readonly color: string;
  readonly state: AsyncData<SalesInsights | null>;
  readonly pick: (insights: SalesInsights) => readonly SalesShare[];
  readonly onRetry: () => void;
}

function Content({ state, pick, color, onRetry }: Omit<Props, 'title' | 'subtitle'>) {
  if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={onRetry} />;
  if (!state.data) return <Skeleton active paragraph={{ rows: 5 }} />;
  const rows = pick(state.data);
  if (rows.length === 0) return <Typography.Text type="secondary">No sales in this range.</Typography.Text>;
  const whole = rows.reduce((sum, r) => sum + r.total, 0);
  return <ul className="m-0 flex list-none flex-col gap-4 p-0">{rows.map((r) => <ShareRow key={r.key} row={r} whole={whole} color={color} />)}</ul>;
}

/** Net sales split into parts (categories or branches), largest first, on one hue: the bars share one baseline and compare directly. */
export function SalesShareCard({ title, subtitle, ...content }: Props) {
  return (
    <Card className="h-full" styles={{ body: { display: 'flex', flexDirection: 'column', gap: 16 } }}>
      <div>
        <Typography.Title level={5} className="mb-0!">{title}</Typography.Title>
        <Typography.Text type="secondary" className="text-xs">{subtitle}</Typography.Text>
      </div>
      <Content {...content} />
    </Card>
  );
}
