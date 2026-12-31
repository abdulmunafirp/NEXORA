import type { MainCategoryTotal, SalesRegister } from '@/domains/reports/models/operationalReportModels';
import type { SalesPoint, SalesWidget } from './dashboardModels';

/** Sales analysis of the dashboard: every figure is taken from the sales register for the same dates and branches. */

export interface SalesShare {
  readonly key: string;
  readonly name: string;
  readonly total: number;
  readonly netWeight: number;
}

export interface BranchSales extends SalesShare {
  readonly documents: number;
}

export interface SalesInsights {
  readonly categories: readonly SalesShare[];
  /** Empty with one branch (nothing to compare) or with more branches than one card compares. */
  readonly branches: readonly BranchSales[];
}

export interface BranchRef {
  readonly id: string;
  readonly name: string;
}

/** One register request is made per compared branch; companies with more branches use the register itself. */
export const MAX_COMPARED_BRANCHES = 8;

const byTotal = (a: SalesShare, b: SalesShare) => b.total - a.total;

/** The item categories (subcategories of the register's totals), largest first. */
export function categoryShares(totals: readonly MainCategoryTotal[]): SalesShare[] {
  return totals.flatMap((main) => main.subcategories)
    .map((c) => ({ key: c.id ?? c.code, name: c.name ?? c.code, total: c.figures.total ?? 0, netWeight: c.figures.netWeight }))
    .sort(byTotal);
}

export function branchSales(branch: BranchRef, register: SalesRegister): BranchSales {
  return { key: branch.id, name: branch.name, total: register.totals.total, netWeight: register.totals.netWeight, documents: register.totals.documents };
}

/** Units that sold or took back something in the range, largest first; departments without a counter are left out. */
export const rankBranches = (rows: readonly BranchSales[]): BranchSales[] => rows.filter((r) => r.documents > 0).sort(byTotal);

/** Share of a part in the whole, 0–100. */
export const shareOf = (part: number, whole: number): number => (whole > 0 ? Math.min(Math.max((part / whole) * 100, 0), 100) : 0);

/** The chart point with the highest sales; null without sales. */
export function bestPoint(sales: SalesWidget): SalesPoint | null {
  const best = sales.points.reduce<SalesPoint | null>((top, p) => (top === null || p.total > top.total ? p : top), null);
  return best && best.total > 0 ? best : null;
}

/** Net sales per invoice of the range, to the paisa. */
export const averageInvoice = (sales: SalesWidget): number => (sales.invoices > 0 ? Math.round((sales.total / sales.invoices) * 100) / 100 : 0);
