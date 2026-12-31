import type { Content, TableCell } from 'pdfmake/interfaces';
import { downloadFile } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { amountInWords } from '@/shared/pdf/amountInWords';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { brandColors } from '@/shared/theme/theme';
import { RETURN_TENDER_LABELS, type SalesReturn, type SalesReturnPrint } from '../../models/returnModels';

/** Amounts: Indian grouping, two decimals, no currency sign (the column heads say ₹). */
const amt = (value: number | null | undefined) => (value ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const wt = (value: number) => value.toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 });
const right = (text: string, bold = false): TableCell => ({ text, alignment: 'right', bold });
const head = (titles: readonly string[]): TableCell[] => titles.map((t) => ({ text: t, bold: true, color: '#ffffff', fillColor: brandColors.primary }));

/** Seller (branch registration), the customer and the credit note with the original invoice it reduces. */
function parties(p: SalesReturnPrint): Content {
  const { return: r, seller: s } = p;
  const buyer = r.isWalkIn
    ? [`${r.walkInName ?? ''}`, r.walkInMobile ? `Mobile: ${r.walkInMobile}` : '', 'Unregistered (B2C)']
    : [`${r.customerName} (${r.customerCode})`, r.customerGstin ? `GSTIN: ${r.customerGstin}` : 'Unregistered (B2C)', r.customerStateCode ? `State code: ${r.customerStateCode}` : ''];
  return {
    columns: [
      { stack: [{ text: 'Seller', bold: true }, s.legalName ?? p.companyName, `Branch: ${s.unitName} (${s.unitCode})`, `GSTIN: ${s.gstin ?? '—'}`, `State: ${s.stateName ?? ''} (${s.stateCode ?? ''})`] },
      { stack: [{ text: 'Customer', bold: true }, ...buyer] },
      { stack: [`Credit note no.: ${r.number ?? ''}`, `Date: ${formatAccountingDate(r.returnDate)}`, `Against invoice: ${r.invoiceNumber}`, `Invoice date: ${formatAccountingDate(r.invoiceDate)}`] },
    ],
    columnGap: 12, margin: [0, 0, 0, 8],
  };
}

function linesTable(r: SalesReturn): Content {
  const titles = ['#', 'Item', 'HSN', 'Net wt (g)', 'Metal ₹', 'VA ₹', 'Making ₹', 'Disc. ₹', 'Stones ₹', 'HM ₹', 'Taxable ₹'];
  const rows: TableCell[][] = r.lines.map((l) => [String(l.lineNo), `${l.description}\n${l.tagNo} · ${l.purityCode ?? l.categoryCode}${l.huid ? ` · HUID ${l.huid}` : ''}`,
    l.hsnCode ?? '', right(wt(l.netWeight)), right(amt(l.metalValue)), right(amt(l.valueAddition)), right(amt(l.making)), right(amt(l.discount)), right(amt(l.stones)),
    right(amt(l.hallmarking)), right(amt(l.taxable))]);
  return { table: { headerRows: 1, widths: [14, '*', 36, 44, 54, 44, 46, 42, 44, 36, 56], body: [head(titles), ...rows] }, layout: 'lightHorizontalLines', fontSize: 7.5 };
}

/** Taxable value, GST by head, round-off and the credit note total; how it was settled; the amount in words. */
function taxSummary(r: SalesReturn): Content {
  const tax: [string, number][] = r.igst > 0 ? [['IGST', r.igst]] : [['CGST', r.cgst], [r.utgst > 0 ? 'UTGST' : 'SGST', r.utgst > 0 ? r.utgst : r.sgst]];
  const rows: TableCell[][] = [['Taxable value', right(amt(r.taxable))], ...tax.map(([n, v]): TableCell[] => [n, right(amt(v))]),
    ...(r.cess ? [['Cess', right(amt(r.cess))] as TableCell[]] : []), ...(r.roundOff ? [['Round-off', right(amt(r.roundOff))] as TableCell[]] : []),
    [{ text: 'Credit note total ₹', bold: true }, right(amt(r.total), true)]];
  const settled = r.tenders.map((t) => `${RETURN_TENDER_LABELS[t.mode]}: ₹ ${amt(t.amount)}${t.reference ? ` (${t.reference})` : ''}`);
  return {
    columns: [
      { width: '*', stack: [{ text: 'Amount in words', bold: true }, amountInWords(r.total), { text: 'Settled', bold: true, margin: [0, 6, 0, 0] }, ...settled,
        { text: `Reason: ${r.reason}`, margin: [0, 6, 0, 0] }] },
      { width: 200, table: { widths: ['*', 80], body: rows }, layout: 'lightHorizontalLines' },
    ],
    columnGap: 16, margin: [0, 10, 0, 0],
  };
}

/** Client-side GST credit note (SalesReturnsAndReceipts.md §5.3): header and logo from pdf-settings.json (`exports.sales-credit-note`). */
export async function printCreditNote(p: SalesReturnPrint): Promise<SalesReturnPrint> {
  const r = p.return;
  const content: Content[] = [
    { text: 'CREDIT NOTE', style: 'title' },
    { text: `Goods returned against a tax invoice · posted ${r.postedAt ? formatDateTime(r.postedAt) : ''}`, style: 'note' },
    parties(p), linesTable(r), taxSummary(r),
    { stack: [`For ${p.seller.legalName ?? p.companyName}`, { text: '\n\nAuthorised signatory', margin: [0, 18, 0, 0] }], alignment: 'right', margin: [0, 24, 0, 0] },
  ];
  const blob = await createPdf({ exportKey: 'sales-credit-note', title: `Credit note ${r.number ?? ''}`, content, generatedAt: new Date(),
    overrides: { page: { orientation: 'portrait' }, header: { show: { taxId: false } } },
    styles: { title: { fontSize: 14, bold: true, alignment: 'center' }, note: { fontSize: 8, alignment: 'center', margin: [0, 0, 0, 8] } } });
  downloadFile(blob, `${(r.number ?? r.draftRef).replace(/[^A-Za-z0-9._-]/g, '_')}.pdf`);
  return p;
}
