import { FallOutlined, FundOutlined, RiseOutlined, WalletOutlined } from '@ant-design/icons';
import { Card, Progress, Typography } from 'antd';
import type { ReactNode } from 'react';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { chartColors } from '@/shared/theme/theme';
import { overdueOf, overdueShare, type AgeingSummary, type Dashboard } from '../models/dashboardModels';
import { pointLabel, SERIES } from './chartTheme';
import { Delta } from './Delta';
import { Sparkline } from './Sparkline';

type TileTint = keyof typeof chartColors.tint;

interface TileProps {
  readonly label: string;
  readonly value: number;
  readonly icon: ReactNode;
  readonly accent: string;
  readonly tint: TileTint;
  readonly detail: ReactNode;
  readonly visual?: ReactNode;
}

/** A headline figure on a tinted card: label, icon, the amount, one line of context and an optional trend or share bar. */
function KpiTile({ label, value, icon, accent, tint, detail, visual }: TileProps) {
  return (
    <Card className="h-full" style={{ background: chartColors.tint[tint], border: `1px solid ${chartColors.tintBorder[tint]}` }} styles={{ body: { padding: 20, display: 'flex', flexDirection: 'column', gap: 6, height: '100%' } }}>
      <div className="flex items-center justify-between">
        <Typography.Text className="text-sm">{label}</Typography.Text>
        <span className="text-lg leading-none" style={{ color: accent }} aria-hidden>{icon}</span>
      </div>
      <span className="text-[26px] font-semibold leading-tight text-ink">{formatAmount(value)}</span>
      <div className="text-xs">{detail}</div>
      {visual && <div className="mt-auto pt-1">{visual}</div>}
    </Card>
  );
}

function marginText(netProfit: number, income: number): string {
  if (income === 0) return 'No income in the range';
  return `${((netProfit / income) * 100).toFixed(1)}% margin`;
}

/** Overdue amount and share for a receivable / payable tile, with a bar of the overdue part. */
function ageingTile(ageing: AgeingSummary, accent: string, tint: TileTint, icon: ReactNode): TileProps {
  const overdue = overdueOf(ageing);
  const share = overdueShare(ageing);
  return {
    label: ageing.ledger === 'receivable' ? 'Receivables' : 'Payables', value: ageing.balance, icon, accent, tint,
    detail: <Typography.Text type="secondary">Overdue {formatAmount(overdue)} · {share.toFixed(0)}% of open items</Typography.Text>,
    visual: <Progress percent={share} showInfo={false} size="small" strokeColor={accent} aria-label={`${share.toFixed(0)}% overdue`} />,
  };
}

function cashTile(data: Dashboard): TileProps | null {
  if (!data.cash) return null;
  const points = data.cashFlowTrend?.points ?? [];
  return {
    label: 'Cash and bank', value: data.cash.total, icon: <WalletOutlined />, accent: SERIES.first, tint: 'blue',
    detail: <Delta value={data.cash.change} suffix="in the range" />,
    visual: <Sparkline name="Closing cash" values={points.map((p) => p.closingCash)} labels={points.map((p) => pointLabel(data.granularity, p.label))} color={SERIES.first} />,
  };
}

function profitTile(data: Dashboard): TileProps | null {
  const trend = data.profitTrend;
  if (!trend) return null;
  return {
    label: 'Net profit', value: trend.netProfit, icon: <FundOutlined />, accent: SERIES.third, tint: 'teal',
    detail: <Typography.Text type="secondary">{marginText(trend.netProfit, trend.income)} · income {formatAmount(trend.income)}</Typography.Text>,
    visual: <Sparkline name="Net profit" values={trend.points.map((p) => p.netProfit)} labels={trend.points.map((p) => pointLabel(data.granularity, p.label))} color={SERIES.third} />,
  };
}

/** The KPI row (ManagementDashboard.md §3): only the tiles whose widgets the user may see. */
export function KpiTiles({ data }: { readonly data: Dashboard }) {
  const tiles = [
    cashTile(data),
    profitTile(data),
    data.receivables ? ageingTile(data.receivables, SERIES.first, 'slate', <RiseOutlined />) : null,
    data.payables ? ageingTile(data.payables, SERIES.second, 'orange', <FallOutlined />) : null,
  ].filter((t): t is TileProps => t !== null);
  if (tiles.length === 0) return null;
  return <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">{tiles.map((t) => <KpiTile key={t.label} {...t} />)}</div>;
}
