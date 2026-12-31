import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { ExportCell, ExportTable } from '../../hooks/useReportExport';
import type { BoardRateHistory, KarigarMetal, StockLedger, StockLedgerRow, StockSummary } from '../../models/stockReportModels';

const w = (v: number) => v.toFixed(3);
const GROUP_HEADERS: Readonly<Record<string, string>> = { branch: 'Branch', location: 'Location', mainCategory: 'Main category', category: 'Subcategory', purity: 'Purity' };

/** Stock summary: the groups, the sub-totals and the grand total (value column only with the cost permission). */
export function stockSummaryExport(s: StockSummary): ExportTable {
  const cost = !s.meta.costHidden;
  const keys = (r: StockSummary['rows'][number]): ExportCell[] => s.groupBy.map((g) => ({ branch: r.unitCode, location: r.locationCode, mainCategory: r.mainCategoryName ?? 'Not grouped',
    category: r.categoryCode, purity: r.purityCode })[g] ?? null);
  const figures = (r: { pieces: number; grossWeight: number; netWeight: number; fineWeight: number; value: number | null }): ExportCell[] =>
    [String(r.pieces), w(r.grossWeight), w(r.netWeight), w(r.fineWeight), ...(cost ? [r.value] : [])];
  const headers = [...s.groupBy.map((g) => GROUP_HEADERS[g] ?? g), 'Pieces', 'Gross weight', 'Net weight', 'Fine weight', ...(cost ? ['Value'] : [])];
  const pad = (label: string): ExportCell[] => [label, ...Array.from({ length: s.groupBy.length - 1 }, () => null)];
  const rows = [...s.rows.map((r) => [...keys(r), ...figures(r)]), ...s.subtotals.map((t) => [...pad(`Sub-total ${t.label}`), ...figures(t)]), [...pad('Total'), ...figures(s.total)]];
  return { headers, rows, notes: cost ? [] : ['Values hidden: they need the inventory cost permission.'], formatNumber: formatAmount };
}

const legCells = (r: StockLedgerRow, cost: boolean): ExportCell[] => [formatAccountingDate(r.date), r.documentType, r.documentNumber, r.movementType, r.tagNumber ?? r.lotNumber,
  categoryPath({ name: r.categoryCode ?? '', mainCategoryName: r.mainCategoryName }), r.purityCode, r.fromLocationCode, r.toLocationCode, String(r.pieces), w(r.grossWeight), w(r.netWeight), w(r.fineWeight), ...(cost ? [r.value] : []),
  w(r.runningNet), w(r.runningFine)];

/** Stock ledger: opening, every leg (all pages) with the running balance, closing. */
export function stockLedgerExport(ledger: StockLedger, rows: readonly StockLedgerRow[]): ExportTable {
  const cost = !ledger.meta.costHidden;
  const headers = ['Date', 'Document', 'Number', 'Movement', 'Tag / lot', 'Category', 'Purity', 'From', 'To', 'Pieces', 'Gross', 'Net', 'Fine', ...(cost ? ['Value'] : []), 'Running net', 'Running fine'];
  const balance = (label: string, b: StockLedger['opening']): ExportCell[] => [label, ...Array.from({ length: 8 }, () => null), String(b.pieces), w(b.grossWeight), w(b.netWeight),
    w(b.fineWeight), ...(cost ? [b.value] : []), null, null];
  return { headers, rows: [balance('Opening', ledger.opening), ...rows.map((r) => legCells(r, cost)), balance('Closing', ledger.closing)], notes: [], formatNumber: formatAmount };
}

/** Karigar metal balances with the ageing buckets, then the totals per metal. */
export function karigarMetalExport(k: KarigarMetal): ExportTable {
  const headers = ['Karigar', 'Metal', 'Fine balance', 'Side', 'Owed fine', 'Owed value', ...k.bucketLabels.map((l) => `Age ${l}`), 'Oldest open issue'];
  const rows = k.rows.map((r): ExportCell[] => [r.partyName ?? r.partyCode, r.metalCode, w(Math.abs(r.fineBalance)), r.side, w(r.owedFine), r.owedValue, ...r.buckets.map(w),
    r.oldestOpenIssue ? formatAccountingDate(r.oldestOpenIssue) : null]);
  const totals = k.totals.map((t): ExportCell[] => ['Total', t.metalCode, w(t.fineBalance), null, w(t.owedFine), t.owedValue, ...t.buckets.map(w), null]);
  return { headers, rows: [...rows, ...totals], notes: [], formatNumber: formatAmount };
}

/** Board-rate history: the end-of-day rate per day and purity (carried days marked), then the changes. */
export function boardRateExport(h: BoardRateHistory): ExportTable {
  const headers = ['Date', ...h.series.map((s) => s.purityCode)];
  const days = h.series[0]?.days ?? [];
  const rows = days.map((d, i): ExportCell[] => [formatAccountingDate(d.date), ...h.series.map((s) => {
    const day = s.days[i];
    return day?.rate === null || day === undefined ? null : `${formatAmount(day.rate)}${day.carried ? ' (carried)' : ''}`;
  })]);
  const notes = h.changes.map((c) => `${c.purityCode} ${formatAmount(c.ratePerGram)} from ${formatAccountingDate(c.rateDate)} (${c.source}${c.approvedBy ? `, approved by ${c.approvedBy}` : ''})`);
  return { headers, rows, notes, formatNumber: formatAmount };
}
