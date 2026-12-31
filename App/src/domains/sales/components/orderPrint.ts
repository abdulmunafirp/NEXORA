import type { Content, TableCell } from 'pdfmake/interfaces';
import { downloadFile } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { amountInWords } from '@/shared/pdf/amountInWords';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { brandColors } from '@/shared/theme/theme';
import type { SalesAdvancePrint, SalesInvoiceSeller, SalesOrderPrint } from '../models/invoiceModels';
import { MODE_LABELS, RATE_LABELS, TYPE_LABELS, type SalesOrder } from '../models/salesModels';

/** Amounts on the documents: Indian grouping, two decimals, no currency sign (the column heads say ₹). */
const amt = (value: number | null | undefined) => (value ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const wt = (value: number | null | undefined) => (value ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 });
const right = (text: string, bold = false): TableCell => ({ text, alignment: 'right', bold });
const head = (titles: readonly string[]): TableCell[] => titles.map((t) => ({ text: t, bold: true, color: '#ffffff', fillColor: brandColors.primary }));
const fileName = (value: string) => `${value.replace(/[^A-Za-z0-9._-]/g, '_')}.pdf`;
const STYLES = { title: { fontSize: 14, bold: true, alignment: 'center' as const }, note: { fontSize: 8, alignment: 'center' as const, margin: [0, 0, 0, 8] as [number, number, number, number] } };

/** The branch (seller registration) and the customer, with the document's number and dates. */
function parties(o: SalesOrder, s: SalesInvoiceSeller, companyName: string, facts: readonly string[]): Content {
  return {
    columns: [
      { stack: [{ text: 'From', bold: true }, s.legalName ?? companyName, `Branch: ${s.unitName} (${s.unitCode})`, `GSTIN: ${s.gstin ?? '—'}`] },
      { stack: [{ text: 'Customer', bold: true }, `${o.customerName} (${o.customerCode})`, o.customerGstin ? `GSTIN: ${o.customerGstin}` : '', o.customerStateCode ? `State code: ${o.customerStateCode}` : ''] },
      { stack: [...facts] },
    ],
    columnGap: 12, margin: [0, 0, 0, 8],
  };
}

function orderLines(o: SalesOrder): Content {
  const titles = ['#', 'Item', 'Karat', 'Est. net (g)', 'Making · wastage', 'Est. value ₹'];
  const rows: TableCell[][] = o.lines.map((l) => [String(l.lineNo), `${l.description}${l.tagNo ? `\nTag ${l.tagNo}` : ''}${l.designRef ? `\nDesign ${l.designRef}` : ''}`,
    l.purityCode ?? l.categoryCode, right(l.estNetWeight === null ? '—' : wt(l.estNetWeight)),
    l.serviceCharge !== null ? `Service ₹ ${amt(l.serviceCharge)}` : `${l.makingBasis ?? ''} ${amt(l.makingValue)} · ${l.wastagePercent ?? 0}%`, right(amt(l.estLineValue))]);
  const total: TableCell[] = [{ text: 'Estimate incl. GST', colSpan: 5, bold: true }, '', '', '', '', right(amt(o.estTotal), true)];
  return { table: { headerRows: 1, widths: [14, '*', 50, 56, 110, 70], body: [head(titles), ...rows, total] }, layout: 'lightHorizontalLines', fontSize: 8 };
}

/** Locked rates of a rate-fixed order. */
function rateLocks(o: SalesOrder): Content {
  if (o.rateLocks.length === 0) return { text: '' };
  return { margin: [0, 8, 0, 0], stack: [{ text: 'Gold rate locked', bold: true },
    ...o.rateLocks.map((l) => `${l.purityCode ?? ''}: ₹ ${amt(l.ratePerGram)}/g up to ${wt(l.lockedNetWeight)} g (locked ${formatDateTime(l.lockedAt)})`)] };
}

function signature(name: string): Content {
  return { columns: [{ text: 'Subject to the terms of the store. This is not a tax invoice.', fontSize: 8 },
    { stack: [`For ${name}`, { text: '\n\nAuthorised signatory', margin: [0, 18, 0, 0] }], alignment: 'right' }], margin: [0, 24, 0, 0] };
}

/** C9b: the order PDF (SalesOrders.md §5): header and logo from pdf-settings.json (`exports.sales-order`). */
export async function printOrder(p: SalesOrderPrint): Promise<SalesOrderPrint> {
  const o = p.order;
  const facts = [`Order no.: ${o.number ?? ''}`, `Type: ${TYPE_LABELS[o.orderType]}${o.rateOption !== 'NotApplicable' ? ` · ${RATE_LABELS[o.rateOption]}` : ''}`,
    `Booked: ${formatAccountingDate(o.bookingDate)}`, `Delivery: ${formatAccountingDate(o.promisedDate)}`, `Advance held: ₹ ${amt(o.advanceHeld)}`];
  const content: Content[] = [{ text: 'SALES ORDER', style: 'title' }, { text: `Estimate at booking · ${o.unitName ?? ''}`, style: 'note' },
    parties(o, p.seller, p.companyName, facts), orderLines(o), rateLocks(o), signature(p.seller.legalName ?? p.companyName)];
  const blob = await createPdf({ exportKey: 'sales-order', title: `Sales order ${o.number ?? ''}`, content, generatedAt: new Date(),
    overrides: { page: { orientation: 'portrait' }, header: { show: { taxId: false } } }, styles: STYLES });
  downloadFile(blob, fileName(o.number ?? o.draftRef));
  return p;
}

/** C9b: the advance receipt PDF (`exports.sales-advance`): amount in words, mode and account (masked), the order it is held against. */
export async function printAdvance(p: SalesAdvancePrint): Promise<SalesAdvancePrint> {
  const { order: o, advance: a } = p;
  const facts = [`Receipt no.: ${a.number}`, `Date: ${formatAccountingDate(a.advanceDate)}`, `Against order: ${o.number ?? ''}`];
  const body: TableCell[][] = [['Received', right(`₹ ${amt(a.amount)}`, true)], ['Mode', `${MODE_LABELS[a.mode]} · ${a.bankAccountName}`],
    ...(a.reference ? [['Reference', a.reference] as TableCell[]] : []), ['Amount in words', amountInWords(a.amount)]];
  const content: Content[] = [{ text: 'ADVANCE RECEIPT', style: 'title' }, { text: 'Advance against a sales order; adjusted on its invoice', style: 'note' },
    parties(o, p.seller, p.companyName, facts), { table: { widths: [120, '*'], body }, layout: 'lightHorizontalLines' }, signature(p.seller.legalName ?? p.companyName)];
  const blob = await createPdf({ exportKey: 'sales-advance', title: `Advance receipt ${a.number}`, content, generatedAt: new Date(),
    overrides: { page: { orientation: 'portrait' }, header: { show: { taxId: false } } }, styles: STYLES });
  downloadFile(blob, fileName(a.number));
  return p;
}
