import { formatAmount } from '@/domains/accounts/models/amountFormat';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { ExportCell, ExportTable } from '../../hooks/useReportExport';
import type {
  CategoryFigures, GstSummary, GstSummaryRow, MainCategoryTotal, OrderBook, OrderBookRow, PurchaseDocumentRow, PurchaseLineRow, PurchaseRegister, SalesDocumentRow, SalesLineRow, SalesRegister,
} from '../../models/operationalReportModels';

const date = (value: string | null) => (value ? formatAccountingDate(value) : null);
const blanks = (n: number): ExportCell[] => Array.from({ length: n }, () => null);

const weightCell = (value: number | null) => value?.toFixed(3) ?? null;
const path = (r: { categoryCode: string; mainCategoryName: string | null }) => categoryPath({ name: r.categoryCode, mainCategoryName: r.mainCategoryName });

/** Figures of a category under the export's own column headers (a header the report does not have is left out). */
const figureCells = (f: CategoryFigures): Readonly<Record<string, ExportCell>> => ({
  Pieces: f.pieces === null ? null : String(f.pieces), 'Gross weight': weightCell(f.grossWeight), 'Net weight': weightCell(f.netWeight), 'Est. net weight': weightCell(f.netWeight),
  'Fine weight': weightCell(f.fineWeight), Taxable: f.taxable, Amount: f.taxable, Tax: f.tax, Total: f.total, 'Line value': f.total,
});

/** Totals by category below the totals row: a row per main category, then its subcategories ("Gold › Chains"). */
function categoryRows(headers: readonly string[], totals: readonly MainCategoryTotal[]): ExportCell[][] {
  const row = (label: string, figures: CategoryFigures): ExportCell[] => {
    const cells = figureCells(figures);
    return ['Category total', label, ...headers.slice(2).map((h) => cells[h] ?? null)];
  };
  return totals.flatMap((m) => {
    const main = m.name ?? m.code;
    return [row(main ?? 'Not grouped', m.figures), ...m.subcategories.map((c) => row(categoryPath({ name: c.name ?? c.code, mainCategoryName: main }), c.figures))];
  });
}

/** Sales register, document level: every document (all pages) and a totals row. */
export function salesDocumentsExport(register: SalesRegister, rows: readonly SalesDocumentRow[]): ExportTable {
  const headers = ['Date', 'Number', 'Type', 'Customer', 'Branch', 'Place of supply', 'Order / invoice', 'Pieces', 'Net weight', 'Taxable', 'CGST', 'SGST', 'IGST', 'Cess', 'Round-off', 'Total', 'Tenders'];
  const body = rows.map((r): ExportCell[] => [date(r.date), r.number, r.type, r.partyName, r.unitCode, r.stateCode, r.orderNumber ?? r.originalDocumentNumber, String(r.pieces),
    r.netWeight.toFixed(3), r.taxable, r.cgst, r.sgst + r.utgst, r.igst, r.cess, r.roundOff, r.total, r.tenderSummary]);
  const t = register.totals;
  const totals: ExportCell[] = ['Total', `${t.documents} documents`, ...blanks(5), String(t.pieces), t.netWeight.toFixed(3), t.taxable, t.cgst, t.sgst + t.utgst, t.igst, t.cess, t.roundOff, t.total, null];
  return { headers, rows: [...body, totals, ...categoryRows(headers, register.categoryTotals)], notes: [], formatNumber: formatAmount };
}

/** Sales register, line level. */
export function salesLinesExport(register: SalesRegister, rows: readonly SalesLineRow[]): ExportTable {
  const headers = ['Date', 'Number', 'Line', 'Tag', 'Description', 'Category', 'Purity', 'HSN', 'Rate %', 'Net weight', 'Rate / g', 'Taxable', 'CGST', 'SGST', 'IGST', 'Line value'];
  const body = rows.map((r): ExportCell[] => [date(r.date), r.number, String(r.lineNo), r.tagNumber, r.description, path(r), r.purityCode, r.hsnCode, String(r.taxRatePercent),
    r.netWeight.toFixed(3), r.ratePerGram, r.taxable, r.cgst, r.sgst, r.igst, r.lineValue]);
  const t = register.totals;
  return { headers, rows: [...body, ['Total', `${t.lines} lines`, ...blanks(7), t.netWeight.toFixed(3), null, t.taxable, t.cgst, t.sgst, t.igst, t.total],
    ...categoryRows(headers, register.categoryTotals)], notes: [], formatNumber: formatAmount };
}

/** Purchase register, document level. */
export function purchaseDocumentsExport(register: PurchaseRegister, rows: readonly PurchaseDocumentRow[]): ExportTable {
  const headers = ['Date', 'Number', 'Type', 'Supplier', 'Supplier bill no.', 'Branch', 'Tax treatment', 'Fine weight', 'Taxable', 'Tax', 'Round-off', 'Total'];
  const body = rows.map((r): ExportCell[] => [date(r.date), r.number, r.type, r.partyName, r.supplierBillNo ?? r.originalDocumentNumber, r.unitCode, r.taxTreatment,
    r.fineWeight.toFixed(3), r.taxable, r.tax, r.roundOff, r.total]);
  const t = register.totals;
  return { headers, rows: [...body, ['Total', `${t.documents} documents`, ...blanks(5), t.fineWeight.toFixed(3), t.taxable, t.tax, t.roundOff, t.total],
    ...categoryRows(headers, register.categoryTotals)], notes: [], formatNumber: formatAmount };
}

/** Purchase register, line level. */
export function purchaseLinesExport(register: PurchaseRegister, rows: readonly PurchaseLineRow[]): ExportTable {
  const headers = ['Date', 'Number', 'Line', 'Kind', 'Category', 'Description', 'HSN', 'Rate %', 'Gross weight', 'Fine weight', 'Amount', 'Tax'];
  const body = rows.map((r): ExportCell[] => [date(r.date), r.number, String(r.lineNo), r.lineKind, path(r), r.description, r.hsnCode,
    r.taxRatePercent === null ? null : String(r.taxRatePercent), r.grossWeight?.toFixed(3) ?? null, r.fineWeight?.toFixed(3) ?? null, r.amount, r.tax]);
  const t = register.totals;
  return { headers, rows: [...body, ['Total', `${t.lines} lines`, ...blanks(6), t.grossWeight.toFixed(3), t.fineWeight.toFixed(3), t.taxable, t.tax],
    ...categoryRows(headers, register.categoryTotals)], notes: [], formatNumber: formatAmount };
}

const gstRow = (r: GstSummaryRow): ExportCell[] => [r.section, String(r.ratePercent), r.hsnCode, r.stateCode, r.b2b ? 'B2B' : 'B2C', r.interState ? 'Inter-state' : 'Intra-state',
  String(r.documents), r.taxable, r.cgst, r.sgst + r.utgst, r.igst, r.cess, r.tax];

/** GST summary: output, input and notes rows, then the totals and the net. */
export function gstSummaryExport(summary: GstSummary): ExportTable {
  const headers = ['Section', 'Rate %', 'HSN', 'State', 'B2B / B2C', 'Supply', 'Documents', 'Taxable', 'CGST', 'SGST / UTGST', 'IGST', 'Cess', 'Tax'];
  const total = (label: string, t: GstSummary['net']): ExportCell[] => [label, ...blanks(5), String(t.documents), t.taxable, t.cgst, t.sgst + t.utgst, t.igst, t.cess, t.tax];
  const rows = [...summary.output, ...summary.input, ...summary.notes].map(gstRow);
  return { headers, rows: [...rows, total('Output total', summary.outputTotal), total('Input total', summary.inputTotal), total('Net', summary.net)], notes: [], formatNumber: formatAmount };
}

const lockCell = (r: OrderBookRow) => r.rateLocks.map((l) => `${l.purityCode} ${l.ratePerGram} x ${l.lockedNetWeight} g`).join('; ') || r.rateOption;

/** Order book: every order (all pages) and the totals. */
export function orderBookExport(book: OrderBook, rows: readonly OrderBookRow[]): ExportTable {
  const headers = ['Order', 'Status', 'Customer', 'Karigar', 'Job order', 'Booked', 'Promised', 'Days to promise', 'Overdue days', 'Rate', 'Est. net weight', 'Est. total', 'Advance held'];
  const body = rows.map((r): ExportCell[] => [r.number, r.status, r.partyName, r.karigarName, r.jobOrderNumber, date(r.bookingDate), date(r.promisedDate), String(r.daysToPromise),
    r.overdue ? String(r.daysOverdue) : null, lockCell(r), r.estNetWeight.toFixed(3), r.estTotal, r.advanceHeld]);
  const t = book.totals;
  return { headers, rows: [...body, ['Total', `${t.orders} orders`, ...blanks(6), `${t.overdue} overdue`, null, null, t.estTotal, t.advanceHeld],
    ...categoryRows(headers, book.categoryTotals)], notes: [], formatNumber: formatAmount };
}
