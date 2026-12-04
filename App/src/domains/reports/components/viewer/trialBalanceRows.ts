import type { ExportCell, ExportTable } from '../../hooks/useReportExport';
import { formatSideAmount } from '../../models/reportFormat';
import type { ReportTrialBalance, ReportTrialBalanceRow } from '../../models/reportModels';

export type Side = 'openingDebit' | 'openingCredit' | 'periodDebit' | 'periodCredit' | 'closingDebit' | 'closingCredit';

const PERIOD_SIDES: readonly { readonly key: Side; readonly title: string }[] = [
  { key: 'openingDebit', title: 'Opening debit' }, { key: 'openingCredit', title: 'Opening credit' },
  { key: 'periodDebit', title: 'Period debit' }, { key: 'periodCredit', title: 'Period credit' },
];
const CLOSING_SIDES: readonly { readonly key: Side; readonly title: string }[] = [{ key: 'closingDebit', title: 'Closing debit' }, { key: 'closingCredit', title: 'Closing credit' }];

/** Amount columns: closing only as of a date; opening, period and closing for a period range. */
export const sidesOf = (tb: ReportTrialBalance) => [...(tb.mode === 'asOf' ? [] : PERIOD_SIDES), ...CLOSING_SIDES];

export interface TrialBalanceBranchColumn { readonly unitId: string; readonly code: string }

/** Branch columns in order of first appearance (columns = branch). */
export function branchesOf(tb: ReportTrialBalance): TrialBalanceBranchColumn[] {
  const seen = new Map<string, string>();
  for (const row of tb.rows) for (const b of row.branches ?? []) if (!seen.has(b.unitId)) seen.set(b.unitId, b.unitCode ?? b.unitId);
  return [...seen].map(([unitId, code]) => ({ unitId, code }));
}

/** Closing balance of a branch, debit-positive. */
export const branchNet = (row: ReportTrialBalanceRow, unitId: string) => {
  const b = row.branches?.find((x) => x.unitId === unitId);
  return b ? b.closingDebit - b.closingCredit : 0;
};

/** Export table: the rows and the totals, amounts unformatted for CSV. */
export function trialBalanceExport(tb: ReportTrialBalance, notes: readonly string[]): ExportTable {
  const sides = sidesOf(tb);
  const branches = branchesOf(tb);
  const row = (r: ReportTrialBalanceRow): ExportCell[] => [r.code, r.name, ...sides.map((s) => r[s.key]), ...branches.map((b) => branchNet(r, b.unitId))];
  return {
    headers: ['Code', 'Name', ...sides.map((s) => s.title), ...branches.map((b) => `${b.code} closing (Dr +)`)],
    rows: [...tb.rows, tb.totals].map(row), notes, formatNumber: formatSideAmount,
  };
}
