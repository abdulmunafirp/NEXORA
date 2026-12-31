import { Typography } from 'antd';
import type { ReactNode } from 'react';
import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import type { BoardRatesWidget, Dashboard, SalesWidget } from '../models/dashboardModels';
import { averageInvoice, bestPoint } from '../models/salesInsights';
import { pointLabel } from './chartTheme';

interface FigureProps {
  readonly label: string;
  readonly children: ReactNode;
}

/** A secondary figure on the brand panel. */
function Figure({ label, children }: FigureProps) {
  return (
    <div className="flex min-w-0 flex-col gap-0.5">
      <span className="text-xs text-white/70">{label}</span>
      <span className="truncate text-lg font-semibold text-white">{children}</span>
    </div>
  );
}

function SalesFigures({ sales, data }: { readonly sales: SalesWidget; readonly data: Dashboard }) {
  const best = bestPoint(sales);
  return (
    <>
      <Figure label="Invoices">{sales.invoices.toLocaleString('en-IN')}</Figure>
      <Figure label="Average invoice">{formatAmount(averageInvoice(sales))}</Figure>
      <Figure label="Net weight sold">{formatWeight(sales.netWeight)}</Figure>
      {best && <Figure label="Best period">{pointLabel(data.granularity, best.label)}</Figure>}
    </>
  );
}

/** Today's board rates as compact chips; purities without a rate are left out. */
function RateChips({ rates }: { readonly rates: BoardRatesWidget }) {
  const priced = rates.rates.filter((r) => r.rate !== null);
  if (priced.length === 0) return null;
  return (
    <div className="flex flex-wrap items-center gap-2" aria-label={`Board rates per gram, ${rates.metalCode}`}>
      <span className="text-xs text-white/70">Board rate / g</span>
      {priced.map((r) => (
        <span key={r.purityId} className="rounded-md border border-white/20 bg-white/10 px-2.5 py-1 text-xs text-white">
          {r.purityCode} <strong className="font-semibold tabular-nums">₹{formatAmount(r.rate ?? 0)}</strong>
        </span>
      ))}
    </div>
  );
}

interface Props {
  readonly data: Dashboard;
  readonly company: string;
}

/** Brand panel above the KPI tiles: the headline figure of the range (sales, or income without sales access) and the board rates. */
export function DashboardHero({ data, company }: Props) {
  const sales = data.sales ?? null;
  const headline = sales ? sales.total : data.profitTrend?.income;
  if (headline === undefined) return null;
  return (
    <section className="flex flex-col gap-5 rounded-lg p-6" style={{ background: 'var(--identity-background)' }} aria-label="Headline figures">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex flex-col gap-1">
          <span className="text-sm text-white/70">{sales ? 'Net sales including tax' : 'Income'} · {company}</span>
          <Typography.Title level={2} className="m-0! text-[40px]! leading-tight! text-white!">₹{formatAmount(headline)}</Typography.Title>
        </div>
        {data.boardRates && <RateChips rates={data.boardRates} />}
      </div>
      {sales && <div className="grid grid-cols-2 gap-x-6 gap-y-4 border-t border-white/15 pt-4 md:grid-cols-4"><SalesFigures sales={sales} data={data} /></div>}
    </section>
  );
}
