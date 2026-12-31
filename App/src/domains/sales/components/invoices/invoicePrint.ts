import type { Content, TableCell } from 'pdfmake/interfaces';
import { downloadFile } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { amountInWords } from '@/shared/pdf/amountInWords';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { brandColors } from '@/shared/theme/theme';
import { TENDER_LABELS, type SalesInvoice, type SalesInvoiceLine, type SalesInvoicePrint, type SalesInvoiceTender } from '../../models/invoiceModels';

/** Amounts on the invoice: Indian grouping, two decimals, no currency sign (the column heads say ₹). */
const amt = (value: number | null | undefined) => (value ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const wt = (value: number) => value.toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 });
const right = (text: string, bold = false): TableCell => ({ text, alignment: 'right', bold });
const head = (titles: readonly string[]): TableCell[] => titles.map((t) => ({ text: t, bold: true, color: '#ffffff', fillColor: brandColors.primary }));

/** Seller (branch registration) and buyer, with the invoice number, date and place of supply. */
function parties(p: SalesInvoicePrint): Content {
  const { invoice: i, seller: s } = p;
  const buyer = i.isWalkIn
    ? [`${i.walkInName ?? ''}`, i.walkInMobile ? `Mobile: ${i.walkInMobile}` : '', 'Unregistered (B2C)']
    : [`${i.customerName} (${i.customerCode})`, i.customerGstin ? `GSTIN: ${i.customerGstin}` : 'Unregistered (B2C)', i.customerStateCode ? `State code: ${i.customerStateCode}` : ''];
  const supply = i.isWalkIn || !i.customerStateCode ? `${s.stateName ?? ''} (${s.stateCode ?? ''})` : i.customerStateCode;
  return {
    columns: [
      { stack: [{ text: 'Seller', bold: true }, s.legalName ?? p.companyName, s.tradeName && s.tradeName !== s.legalName ? s.tradeName : '', `Branch: ${s.unitName} (${s.unitCode})`,
        `GSTIN: ${s.gstin ?? '—'}`, `State: ${s.stateName ?? ''} (${s.stateCode ?? ''})`] },
      { stack: [{ text: 'Buyer', bold: true }, ...buyer] },
      { stack: [`Invoice no.: ${i.number ?? ''}`, `Date: ${formatAccountingDate(i.invoiceDate)}`, `Place of supply: ${supply}`, i.interState ? 'Inter-state supply (IGST)' : 'Intra-state supply',
        i.orderNumber ? `Against order: ${i.orderNumber}` : '', i.dueDate ? `Credit due: ${formatAccountingDate(i.dueDate)}` : ''] },
    ],
    columnGap: 12, margin: [0, 0, 0, 8],
  };
}

/** Item text: tag (or repair), karat, HUID; C9b the locked rate and weight of a rate-fixed order's line. */
const itemText = (l: SalesInvoiceLine) => `${l.description}\n${l.tagNo ?? 'Repair'} · ${l.purityCode ?? l.categoryCode}${l.huid ? ` · HUID ${l.huid}` : ''}${
  l.lockedRate !== null ? `\nLocked ₹ ${amt(l.lockedRate)}/g on ${wt(l.lockedWeight)} g` : ''}${
  (l.oldGoldCoveredNet ?? 0) > 0 ? `\nOld gold covers ${wt(l.oldGoldCoveredNet ?? 0)} g = ₹ ${amt(l.oldGoldCoveredValue ?? 0)}` : ''}`;

/** Payment line: mode, amount, and the advance adjusted / the credit due date. */
const tenderText = (t: SalesInvoiceTender) => `${TENDER_LABELS[t.mode]}: ₹ ${amt(t.amount)}${t.advanceNumber ? ` (${t.advanceNumber})` : ''}${
  t.mode === 'OldGold' ? ` (${wt(t.oldGoldFine ?? 0)} g fine ${t.oldGoldMetalCode ?? ''} from the customer's old-gold balance)` : ''}${
  t.dueDate ? ` (due ${formatAccountingDate(t.dueDate)})` : ''}${t.reference ? ` (${t.reference})` : ''}`;

function linesTable(i: SalesInvoice): Content {
  const titles = ['#', 'Item', 'HSN', 'Net wt (g)', 'Rate ₹/g', 'Metal ₹', 'VA ₹', 'Making ₹', 'Disc. ₹', 'Stones ₹', 'HM ₹', 'Taxable ₹'];
  const rows: TableCell[][] = i.lines.map((l) => [String(l.lineNo),
    itemText(l), l.hsnCode ?? '', right(wt(l.netWeight)),
    right(amt(l.rate)), right(amt(l.metalValue)), right(amt(l.valueAddition)), right(amt(l.making)), right(amt(l.discount)), right(amt(l.stones)),
    right(amt(l.hallmarking)), right(amt(l.taxable))]);
  const total: TableCell[] = [{ text: 'Total', colSpan: 3, bold: true }, '', '', right(wt(i.netWeight), true), '', right(amt(i.metalValue), true),
    right(amt(i.valueAddition), true), right(amt(i.making), true), right(amt(i.discount), true), right(amt(i.stones), true), right(amt(i.hallmarking), true),
    right(amt(i.taxable), true)];
  return { table: { headerRows: 1, widths: [14, '*', 34, 40, 44, 50, 40, 42, 38, 40, 34, 52], body: [head(titles), ...rows, total] },
    layout: 'lightHorizontalLines', fontSize: 7.5 };
}

/** Taxable value, GST by head, round-off and the invoice total with the amount in words. */
function taxSummary(i: SalesInvoice): Content {
  const tax: [string, number][] = i.interState ? [['IGST', i.igst]] : [['CGST', i.cgst], [i.utgst > 0 ? 'UTGST' : 'SGST', i.utgst > 0 ? i.utgst : i.sgst]];
  const rows: TableCell[][] = [['Taxable value', right(amt(i.taxable))], ...tax.map(([n, v]): TableCell[] => [n, right(amt(v))]),
    ...(i.cess ? [['Cess', right(amt(i.cess))] as TableCell[]] : []), ...(i.roundOff ? [['Round-off', right(amt(i.roundOff))] as TableCell[]] : []),
    [{ text: 'Invoice total ₹', bold: true }, right(amt(i.total), true)]];
  return {
    columns: [
      { width: '*', stack: [{ text: 'Amount in words', bold: true }, amountInWords(i.total), { text: 'Payment', bold: true, margin: [0, 6, 0, 0] },
        ...i.tenders.map(tenderText)] },
      { width: 200, table: { widths: ['*', 80], body: rows }, layout: 'lightHorizontalLines' },
    ],
    columnGap: 16, margin: [0, 10, 0, 0],
  };
}

function declaration(p: SalesInvoicePrint): Content {
  return {
    columns: [
      { text: 'Certified that the particulars given above are true and correct. Goods once sold are subject to the terms of the store.', fontSize: 8 },
      { stack: [`For ${p.seller.legalName ?? p.companyName}`, { text: '\n\nAuthorised signatory', margin: [0, 18, 0, 0] }], alignment: 'right' },
    ],
    margin: [0, 24, 0, 0],
  };
}

/** Client-side GST tax invoice (SalesInvoices.md §5): header and logo from pdf-settings.json (`exports.sales-invoice`), seller GSTIN of the branch. */
export async function printInvoice(p: SalesInvoicePrint): Promise<SalesInvoicePrint> {
  const i = p.invoice;
  const content: Content[] = [
    { text: 'TAX INVOICE', style: 'title' },
    { text: `Original for recipient · posted ${i.postedAt ? formatDateTime(i.postedAt) : ''}`, style: 'note' },
    parties(p), linesTable(i), taxSummary(i), declaration(p),
  ];
  const blob = await createPdf({ exportKey: 'sales-invoice', title: `Tax invoice ${i.number ?? ''}`, content, generatedAt: new Date(),
    overrides: { page: { orientation: 'portrait' }, header: { show: { taxId: false } } },
    styles: { title: { fontSize: 14, bold: true, alignment: 'center' }, note: { fontSize: 8, alignment: 'center', margin: [0, 0, 0, 8] } } });
  downloadFile(blob, `${(i.number ?? i.draftRef).replace(/[^A-Za-z0-9._-]/g, '_')}.pdf`);
  return p;
}
