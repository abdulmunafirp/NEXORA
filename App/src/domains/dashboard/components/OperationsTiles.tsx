import { ArrowRightOutlined, ClockCircleOutlined, GoldOutlined, ShoppingOutlined, TeamOutlined } from '@ant-design/icons';
import { Card, Typography } from 'antd';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import { toSearch } from '@/domains/reports/models/reportParams';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { chartColors } from '@/shared/theme/theme';
import type { BoardRatesWidget, BoardRateTile, Dashboard, DashboardFilter, MetalWithKarigars, OverdueOrdersWidget, SalesWidget } from '../models/dashboardModels';
import { pointLabel, SERIES } from './chartTheme';
import { Delta } from './Delta';
import { Sparkline } from './Sparkline';
import { StockByKaratCard } from './StockByKaratCard';

const units = (filter: DashboardFilter) => (filter.unitIds.length > 0 ? { unitIds: filter.unitIds } : {});

interface TileProps {
  readonly label: string;
  readonly icon: ReactNode;
  readonly tint: string;
  readonly accent: string;
  readonly to: string;
  readonly link: string;
  readonly children: ReactNode;
}

/** An operational tile: tinted icon, label, its content and a link to the report it summarises. */
function OpTile({ label, icon, tint, accent, to, link, children }: TileProps) {
  return (
    <Card className="h-full" styles={{ body: { padding: 20, display: 'flex', flexDirection: 'column', gap: 6, height: '100%' } }}>
      <div className="flex items-center justify-between">
        <Typography.Text type="secondary" className="text-sm">{label}</Typography.Text>
        <span className="flex size-9 items-center justify-center rounded-lg text-base" style={{ background: tint, color: accent }} aria-hidden>{icon}</span>
      </div>
      <div className="flex flex-1 flex-col gap-1">{children}</div>
      <Link to={to} className="mt-auto pt-1 text-sm">{link} <ArrowRightOutlined /></Link>
    </Card>
  );
}

function SalesTile({ sales, data, filter }: { readonly sales: SalesWidget; readonly data: Dashboard; readonly filter: DashboardFilter }) {
  return (
    <OpTile label="Sales" icon={<ShoppingOutlined />} tint={chartColors.tint.blue} accent={SERIES.first} link="Open the sales register"
      to={`/reports/sales-register?${toSearch({ from: filter.from, to: filter.to, ...units(filter) })}`}>
      <span className="text-[26px] font-semibold leading-tight text-ink">{formatAmount(sales.total)}</span>
      <Typography.Text type="secondary" className="text-xs">{sales.invoices} invoices · {sales.returns} returns · net {formatWeight(sales.netWeight)}</Typography.Text>
      <Sparkline name="Sales" values={sales.points.map((p) => p.total)} labels={sales.points.map((p) => pointLabel(data.granularity, p.label))} color={SERIES.first} />
    </OpTile>
  );
}

function RateLine({ tile }: { readonly tile: BoardRateTile }) {
  return (
    <div className="flex items-baseline justify-between gap-2 text-sm">
      <span className={tile.isBasis ? 'font-semibold' : ''}>{tile.purityCode}</span>
      <span className="flex items-baseline gap-2">
        <span className="tabular-nums text-ink">{tile.rate === null ? '—' : `₹${formatAmount(tile.rate)}`}</span>
        {tile.change !== null && tile.change !== 0 && <span className="text-xs"><Delta value={tile.change} /></span>}
      </span>
    </div>
  );
}

function BoardRatesTile({ rates }: { readonly rates: BoardRatesWidget }) {
  return (
    <OpTile label={`Board rates · ${rates.metalCode} / g`} icon={<GoldOutlined />} tint={chartColors.tint.orange} accent={SERIES.second} link="Open the rate history"
      to={`/reports/board-rate-history?${toSearch({ metalId: rates.metalId, from: rates.asOf, to: rates.asOf })}`}>
      <Typography.Text type="secondary" className="text-xs">End of {formatAccountingDate(rates.asOf)}, change against the day before</Typography.Text>
      {rates.rates.length === 0 ? <Typography.Text type="secondary">No rates entered.</Typography.Text> : rates.rates.map((t) => <RateLine key={t.purityId} tile={t} />)}
    </OpTile>
  );
}

function OverdueTile({ overdue, filter }: { readonly overdue: OverdueOrdersWidget; readonly filter: DashboardFilter }) {
  return (
    <OpTile label="Overdue orders" icon={<ClockCircleOutlined />} tint={chartColors.tint.slate} accent={SERIES.third} link="Open the order book"
      to={`/reports/order-book?${toSearch({ asOf: new Date().toISOString().slice(0, 10), overdueOnly: 'true', ...units(filter) })}`}>
      <span className="text-[26px] font-semibold leading-tight text-ink">{overdue.count}</span>
      <Typography.Text type="secondary" className="text-xs">Advance held {formatAmount(overdue.advanceHeld)}</Typography.Text>
      {overdue.top.map((o) => (
        <div key={o.orderId} className="flex justify-between gap-2 text-xs"><span className="truncate">{o.number} · {o.partyName}</span><span className="tabular-nums">{o.daysOverdue} d</span></div>
      ))}
    </OpTile>
  );
}

function KarigarTile({ metals, filter }: { readonly metals: readonly MetalWithKarigars[]; readonly filter: DashboardFilter }) {
  return (
    <OpTile label="Metal with karigars" icon={<TeamOutlined />} tint={chartColors.tint.teal} accent={SERIES.third} link="Open karigar metal balances"
      to={`/reports/karigar-metal?${toSearch({ asOf: filter.to, ...units(filter) })}`}>
      {metals.length === 0 && <Typography.Text type="secondary">No metal is out with karigars.</Typography.Text>}
      {metals.map((m) => (
        <div key={m.metalId} className="flex flex-col text-sm">
          <span className="flex justify-between gap-2"><span>{m.metalCode ?? '—'}</span><span className="tabular-nums text-ink">{formatWeight(m.drFineBalance)}</span></span>
          <Typography.Text type="secondary" className="text-xs">Owed {formatWeight(m.owedFine)}{m.oldestOpenDays !== null ? ` · oldest ${m.oldestOpenDays} days` : ''}</Typography.Text>
        </div>
      ))}
    </OpTile>
  );
}

/** The "Operations" row (OperationalReports.md §3): only the widgets the user may see; a note while the data is being prepared. */
export function OperationsTiles({ data, filter }: { readonly data: Dashboard; readonly filter: DashboardFilter }) {
  if (data.operationalDataPending) return <Typography.Text type="secondary">Operational figures are being prepared; they appear here once loaded.</Typography.Text>;
  const tiles = [
    data.sales ? <SalesTile key="sales" sales={data.sales} data={data} filter={filter} /> : null,
    data.boardRates ? <BoardRatesTile key="rates" rates={data.boardRates} /> : null,
    data.overdueOrders ? <OverdueTile key="overdue" overdue={data.overdueOrders} filter={filter} /> : null,
    data.metalWithKarigars ? <KarigarTile key="karigar" metals={data.metalWithKarigars} filter={filter} /> : null,
  ].filter((t) => t !== null);
  if (tiles.length === 0 && !data.stockByKarat) return null;
  return (
    <section className="flex flex-col gap-4" aria-label="Operations">
      <Typography.Title level={5} className="mb-0!">Operations</Typography.Title>
      {tiles.length > 0 && <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">{tiles}</div>}
      {data.stockByKarat && <StockByKaratCard rows={data.stockByKarat} costHidden={data.costHidden ?? false} filter={filter} />}
    </section>
  );
}
