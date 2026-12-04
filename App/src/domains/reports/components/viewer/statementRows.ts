import type { ExportCell, ExportTable } from '../../hooks/useReportExport';
import { formatStatementAmount, formatVariancePercent } from '../../models/reportFormat';
import type { StatementAccount, StatementAmount, StatementLine, StatementReport } from '../../models/reportModels';

/** A row of a statement table: a layout line, or an account under it (level = account). */
export interface StatementRow {
  readonly key: string;
  readonly label: string;
  readonly depth: number;
  readonly kind: string;
  readonly amount: number | null;
  readonly comparative: number | null;
  readonly variance: number | null;
  readonly branches: ReadonlyMap<string, number>;
  readonly flagged: boolean;
  readonly accountId?: string;
  readonly unsynchronised?: boolean;
  readonly children?: readonly StatementRow[];
}

export interface BranchColumn {
  readonly unitId: string;
  readonly code: string;
}

const byUnit = (amounts: readonly StatementAmount[] | null) => new Map((amounts ?? []).map((a) => [a.unitId, a.amount]));

function accountRow(line: StatementLine, a: StatementAccount): StatementRow {
  return {
    key: `${line.code}:${a.id}`, label: `${a.code} ${a.name}`, depth: line.depth + 1, kind: 'Account', amount: a.amount, comparative: a.comparativeAmount,
    variance: a.variance, branches: byUnit(a.branches), flagged: false, accountId: a.id, unsynchronised: a.isUnsynchronised,
  };
}

/** Lines in layout order; with level = account each line's accounts are its expandable children. */
export function statementRows(report: StatementReport): StatementRow[] {
  return report.lines.map((line) => {
    const children = (line.accounts ?? []).map((a) => accountRow(line, a));
    return {
      key: line.code, label: line.label, depth: line.depth, kind: line.kind, amount: line.amount, comparative: line.comparativeAmount, variance: line.variance,
      branches: byUnit(line.branches), flagged: line.flagged, ...(children.length > 0 ? { children } : {}),
    };
  });
}

/** Branch columns in order of first appearance (columns = branch). */
export function branchColumns(report: StatementReport): BranchColumn[] {
  const seen = new Map<string, string>();
  for (const line of report.lines) {
    for (const b of line.branches ?? []) if (!seen.has(b.unitId)) seen.set(b.unitId, b.unitCode ?? b.unitId);
  }
  return [...seen].map(([unitId, code]) => ({ unitId, code }));
}

function exportRow(row: StatementRow, branches: readonly BranchColumn[], comparative: boolean): ExportCell[] {
  const cells: ExportCell[] = [`${'  '.repeat(Math.max(0, row.depth - 1))}${row.label}`, ...branches.map((b) => row.branches.get(b.unitId) ?? null), row.amount];
  if (comparative) cells.push(row.comparative, row.variance, formatVariancePercent(row.variance, row.comparative));
  return cells;
}

/** The export table of a statement: every line (and account) as shown, amounts unformatted for CSV. */
export function statementExport(report: StatementReport, notes: readonly string[]): ExportTable {
  const branches = branchColumns(report);
  const comparative = report.comparative?.available === true;
  const headers = ['Line', ...branches.map((b) => b.code), 'Amount', ...(comparative ? ['Comparative', 'Variance', 'Variance %'] : [])];
  const rows = statementRows(report).flatMap((r) => [r, ...(r.children ?? [])]).map((r) => exportRow(r, branches, comparative));
  return { headers, rows, notes, formatNumber: formatStatementAmount };
}
