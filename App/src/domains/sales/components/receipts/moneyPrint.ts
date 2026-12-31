import type { Content, TableCell } from 'pdfmake/interfaces';
import { downloadFile } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { amountInWords } from '@/shared/pdf/amountInWords';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { brandColors } from '@/shared/theme/theme';
import { OPEN_ITEM_KIND_LABELS, type CustomerReceipt, type CustomerReceiptPrint, type CustomerRefund, type CustomerRefundPrint } from '../../models/receiptModels';
import { MODE_LABELS } from '../../models/salesModels';

/** Amounts: Indian grouping, two decimals, no currency sign (the column heads say ₹). */
const amt = (value: number | null | undefined) => (value ?? 0).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const right = (text: string, bold = false): TableCell => ({ text, alignment: 'right', bold });
const head = (titles: readonly string[]): TableCell[] => titles.map((t) => ({ text: t, bold: true, color: '#ffffff', fillColor: brandColors.primary }));
const fileName = (value: string) => `${value.replace(/[^A-Za-z0-9._-]/g, '_')}.pdf`;
const STYLES = { title: { fontSize: 14, bold: true, alignment: 'center' as const }, note: { fontSize: 8, alignment: 'center' as const, margin: [0, 0, 0, 8] as [number, number, number, number] } };
const OVERRIDES = { page: { orientation: 'portrait' as const }, header: { show: { taxId: false } } };

type Doc = CustomerReceipt | CustomerRefund;

/** Branch and customer on the left, number and date on the right. */
function parties(d: Doc, unit: string, facts: readonly string[]): Content {
  return {
    columns: [
      { stack: [{ text: 'Customer', bold: true }, `${d.customerName} (${d.customerCode})`, `Branch: ${unit}`] },
      { stack: facts.map((f) => ({ text: f })), alignment: 'right' },
    ],
    columnGap: 12, margin: [0, 0, 0, 8],
  };
}

/** Mode with the masked account and the cheque, the reference and the amount in words. */
function money(d: Doc, label: string): Content {
  const body: TableCell[][] = [[label, right(`₹ ${amt(d.amount)}`, true)], ['Mode', `${MODE_LABELS[d.mode]} · ${d.bankAccountName}`],
    ...(d.chequeNumber ? [['Cheque', `${d.chequeNumber}${d.chequeDate ? ` of ${formatAccountingDate(d.chequeDate)}` : ''}`] as TableCell[]] : []),
    ...(d.reference ? [['Reference', d.reference] as TableCell[]] : []), ['Amount in words', amountInWords(d.amount)]];
  return { table: { widths: [120, '*'], body }, layout: 'lightHorizontalLines', margin: [0, 0, 0, 10] };
}

function signature(name: string): Content {
  return { stack: [`For ${name}`, { text: '\n\nAuthorised signatory', margin: [0, 18, 0, 0] }], alignment: 'right', margin: [0, 24, 0, 0] };
}

function receiptAllocations(r: CustomerReceipt): Content {
  const rows: TableCell[][] = r.allocations.map((a) => [a.documentRef, a.dueDate ? formatAccountingDate(a.dueDate) : '', right(amt(a.amount)), right(amt(a.discount)), right(amt(a.amount + a.discount))]);
  const total: TableCell[] = [{ text: 'Total', colSpan: 2, bold: true }, '', right(amt(r.allocated), true), right(amt(r.discount), true), right(amt(r.allocated + r.discount), true)];
  const onAccount: Content = { text: `On account (advance): ₹ ${amt(r.onAccount)}`, margin: [0, 6, 0, 0] };
  if (r.allocations.length === 0) return { text: 'Received on account (advance).', margin: [0, 6, 0, 0] };
  return { stack: [{ table: { headerRows: 1, widths: ['*', 70, 80, 70, 80], body: [head(['Invoice', 'Due', 'Received ₹', 'Discount ₹', 'Settled ₹']), ...rows, total] }, layout: 'lightHorizontalLines' }, onAccount] };
}

/** Client-side receipt (SalesReturnsAndReceipts.md §2.3): header and logo from pdf-settings.json (`exports.sales-receipt`). */
export async function printReceipt(p: CustomerReceiptPrint): Promise<CustomerReceiptPrint> {
  const r = p.receipt;
  const facts = [`Receipt no.: ${r.number ?? ''}`, `Date: ${formatAccountingDate(r.receiptDate)}`, r.postedAt ? `Posted ${formatDateTime(r.postedAt)}` : ''];
  const content: Content[] = [{ text: 'RECEIPT', style: 'title' }, { text: 'Money received from the customer', style: 'note' },
    parties(r, `${p.unitName} (${p.unitCode})`, facts), money(r, 'Received'), receiptAllocations(r), signature(p.companyName)];
  const blob = await createPdf({ exportKey: 'sales-receipt', title: `Receipt ${r.number ?? ''}`, content, generatedAt: new Date(), overrides: OVERRIDES, styles: STYLES });
  downloadFile(blob, fileName(r.number ?? r.draftRef));
  return p;
}

function refundAllocations(r: CustomerRefund): Content {
  const rows: TableCell[][] = r.allocations.map((a) => [a.documentRef, OPEN_ITEM_KIND_LABELS[a.kind] ?? a.kind, right(amt(a.amount))]);
  return { table: { headerRows: 1, widths: ['*', 100, 90], body: [head(['Against', 'Kind', 'Refunded ₹']), ...rows] }, layout: 'lightHorizontalLines' };
}

/** Client-side refund voucher (§3): header and logo from pdf-settings.json (`exports.sales-refund`); the reason is printed. */
export async function printRefund(p: CustomerRefundPrint): Promise<CustomerRefundPrint> {
  const r = p.refund;
  const facts = [`Refund no.: ${r.number ?? ''}`, `Date: ${formatAccountingDate(r.refundDate)}`, r.postedAt ? `Posted ${formatDateTime(r.postedAt)}` : ''];
  const content: Content[] = [{ text: 'REFUND VOUCHER', style: 'title' }, { text: 'Money paid back to the customer', style: 'note' },
    parties(r, `${p.unitName} (${p.unitCode})`, facts), money(r, 'Refunded'), { text: `Reason: ${r.reason}`, margin: [0, 0, 0, 8] }, refundAllocations(r),
    { text: 'Received the above amount.', margin: [0, 24, 0, 0] }, signature(p.companyName)];
  const blob = await createPdf({ exportKey: 'sales-refund', title: `Refund voucher ${r.number ?? ''}`, content, generatedAt: new Date(), overrides: OVERRIDES, styles: STYLES });
  downloadFile(blob, fileName(r.number ?? r.draftRef));
  return p;
}
