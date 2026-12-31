import type { ReportMeta } from '@/domains/reports/models/reportModels';

/** Answer of `GET /api/v1/reports/dashboard` (ManagementDashboard.md §2). Every figure is computed by the server. */

export type DashboardGranularity = 'Day' | 'Week' | 'Period';

export interface CashAccount {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly kind: 'Cash' | 'Bank';
  readonly balance: number;
  readonly change: number;
}

export interface CashPosition {
  readonly accounts: readonly CashAccount[];
  readonly cashTotal: number;
  readonly bankTotal: number;
  readonly total: number;
  readonly change: number;
}

export interface DashboardParty {
  readonly id: string;
  readonly label: string;
  readonly balance: number;
}

export interface AgeingSummary {
  readonly ledger: 'receivable' | 'payable';
  readonly asOf: string;
  readonly bucketLabels: readonly string[];
  readonly buckets: readonly number[];
  readonly unallocated: number;
  readonly balance: number;
  readonly topParties: readonly DashboardParty[];
  readonly reconciliationFlagged: boolean;
}

interface PointBase {
  readonly label: string;
  readonly from: string;
  readonly to: string;
  readonly periodId: string | null;
  readonly wholePeriod: boolean;
}

export interface ProfitPoint extends PointBase {
  readonly income: number;
  readonly expense: number;
  readonly netProfit: number;
}

export interface ProfitTrend {
  readonly points: readonly ProfitPoint[];
  readonly income: number;
  readonly expense: number;
  readonly netProfit: number;
}

export interface CashFlowPoint extends PointBase {
  readonly openingCash: number;
  readonly cashIn: number;
  readonly cashOut: number;
  readonly netChange: number;
  readonly closingCash: number;
}

export interface CashFlowTrend {
  readonly points: readonly CashFlowPoint[];
  readonly openingCash: number;
  readonly cashIn: number;
  readonly cashOut: number;
  readonly netChange: number;
  readonly closingCash: number;
}

export interface RecentPosting {
  readonly journalId: string;
  readonly number: string;
  readonly date: string;
  readonly type: string;
  readonly unitId: string;
  readonly unitName: string | null;
  readonly narration: string | null;
  readonly amount: number;
  readonly reversed: boolean;
}

export interface Dashboard {
  readonly from: string;
  readonly to: string;
  readonly granularity: DashboardGranularity;
  readonly cash: CashPosition | null;
  readonly receivables: AgeingSummary | null;
  readonly payables: AgeingSummary | null;
  readonly profitTrend: ProfitTrend | null;
  readonly cashFlowTrend: CashFlowTrend | null;
  readonly recentPostings: readonly RecentPosting[] | null;
  readonly hiddenWidgets: readonly string[];
  readonly meta: ReportMeta;
  readonly sales?: SalesWidget | null;
  readonly boardRates?: BoardRatesWidget | null;
  readonly overdueOrders?: OverdueOrdersWidget | null;
  readonly stockByKarat?: readonly StockByKarat[] | null;
  readonly metalWithKarigars?: readonly MetalWithKarigars[] | null;
  /** The company's operational data is still being loaded: the operational widgets are not shown yet. */
  readonly operationalDataPending?: boolean;
  /** Stock values are hidden (no inventory.cost.view). */
  readonly costHidden?: boolean;
}

// ---- C12b operational widgets (OperationalReports.md §3) -------------------------------------------------------------

export interface SalesPoint {
  readonly label: string;
  readonly from: string;
  readonly to: string;
  readonly total: number;
}

export interface SalesWidget {
  readonly total: number;
  readonly taxable: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly invoices: number;
  readonly returns: number;
  readonly points: readonly SalesPoint[];
}

export interface BoardRateTile {
  readonly purityId: string;
  readonly purityCode: string;
  readonly isBasis: boolean;
  readonly rate: number | null;
  readonly previous: number | null;
  readonly change: number | null;
}

export interface BoardRatesWidget {
  readonly metalId: string;
  readonly metalCode: string;
  readonly asOf: string;
  readonly rates: readonly BoardRateTile[];
}

export interface OverdueOrder {
  readonly orderId: string;
  readonly number: string;
  readonly partyName: string;
  readonly promisedDate: string;
  readonly daysOverdue: number;
}

export interface OverdueOrdersWidget {
  readonly count: number;
  readonly advanceHeld: number;
  readonly top: readonly OverdueOrder[];
}

export interface StockByKarat {
  readonly purityId: string | null;
  readonly purityCode: string | null;
  readonly pieces: number;
  readonly netWeight: number;
  readonly fineWeight: number;
  readonly value: number | null;
}

export interface MetalWithKarigars {
  readonly metalId: string;
  readonly metalCode: string | null;
  readonly drFineBalance: number;
  readonly owedFine: number;
  readonly oldestOpenDays: number | null;
}

/** The applied filter: resolved dates and the chosen branches. */
export interface DashboardFilter {
  readonly from: string;
  readonly to: string;
  readonly unitIds: readonly string[];
}

export const DashboardPermissions = {
  view: 'reports.dashboard.view',
  approvals: 'workflow.approval.view',
  postingExceptions: 'accounts.posting-exception.view',
  journalView: 'accounts.journal.view',
} as const;

/** The overdue part of the open items: every ageing bucket after "Not due". */
export const overdueOf = (ageing: AgeingSummary): number => ageing.buckets.slice(1).reduce((sum, v) => sum + v, 0);

/** Overdue share of the open items (all buckets), 0–100. The balance is net of unallocated amounts, so it is not the base. */
export function overdueShare(ageing: AgeingSummary): number {
  const open = ageing.buckets.reduce((sum, v) => sum + v, 0);
  if (open <= 0) return 0;
  return Math.min(Math.max((overdueOf(ageing) / open) * 100, 0), 100);
}
