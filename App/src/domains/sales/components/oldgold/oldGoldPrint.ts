import type { Content, TableCell } from 'pdfmake/interfaces';
import { downloadFile } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { amountInWords } from '@/shared/pdf/amountInWords';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { brandColors } from '@/shared/theme/theme';
import { MODE_LABELS } from '../../models/salesModels';
import { SETTLEMENT_LABELS, type OldGoldReceipt, type OldGoldReceiptPrint } from '../../models/oldGoldModels';

/** Amounts: Indian grouping, two decimals, no currency sign (the column heads say ₹). */
const amt = (value: number) => value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const wt = (value: number) => value.toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 });
const right = (text: string, bold = false): TableCell => ({ text, alignment: 'right', bold });
const head = (titles: readonly string[]): TableCell[] => titles.map((t) => ({ text: t, bold: true, color: '#ffffff', fillColor: brandColors.primary }));

/** The buying branch, the seller (walk-in mobile masked by the server) and the voucher. */
function parties(p: OldGoldReceiptPrint): Content {
  const r = p.receipt;
  const seller = r.isWalkIn ? [r.walkInName ?? '', r.walkInMobile ? `Mobile: ${r.walkInMobile}` : '', 'Walk-in seller'] : [`${r.customerName} (${r.customerCode})`];
  return {
    columns: [
      { stack: [{ text: 'Buyer', bold: true }, p.companyName, `Branch: ${p.unitName} (${p.unitCode})`] },
      { stack: [{ text: 'Seller', bold: true }, ...seller] },
      { stack: [`Voucher no.: ${r.number ?? ''}`, `Date: ${formatAccountingDate(r.receiptDate)}`, `Settlement: ${SETTLEMENT_LABELS[r.settlement]}`, r.orderNumber ? `For order: ${r.orderNumber}` : ''] },
    ],
    columnGap: 12, margin: [0, 0, 0, 8],
  };
}

function linesTable(r: OldGoldReceipt): Content {
  const titles = ['#', 'Item', 'Pcs', 'Gross (g)', 'Less (g)', 'Net (g)', 'Tested %', 'Fine (g)', 'Ded. %', 'Credited (g)', 'Value ₹'];
  const rows: TableCell[][] = r.lines.map((l) => [String(l.lineNo), `${l.description ?? l.categoryCode}\n${l.categoryCode} · ${l.purityCode}`, String(l.pieces),
    right(wt(l.grossWeight)), right(wt(l.lessWeight)), right(wt(l.netWeight)), right(String(l.testedPurityPercent)), right(wt(l.fineWeight)),
    right(String(l.deductionPercent)), right(wt(l.creditedFineWeight)), right(amt(l.value))]);
  return { table: { headerRows: 1, widths: [14, '*', 24, 46, 40, 46, 40, 46, 34, 52, 60], body: [head(titles), ...rows] }, layout: 'lightHorizontalLines', fontSize: 7.5 };
}

/** The value, how it was settled, the amount in words and the seller's declaration. */
function summary(r: OldGoldReceipt): Content {
  const paid = r.settlement === 'PayOut'
    ? `Paid by ${r.paymentMode ? MODE_LABELS[r.paymentMode] : ''}${r.paymentReference ? ` (${r.paymentReference})` : ''}`
    : `${wt(r.creditedFineWeight)} g fine ${r.metalCode} credited to the customer's metal balance`;
  const rows: TableCell[][] = [['Fine weight (g)', right(wt(r.fineWeight))], ['Credited fine (g)', right(wt(r.creditedFineWeight))],
    [{ text: 'Value ₹', bold: true }, right(amt(r.totalValue), true)]];
  return {
    columns: [
      { width: '*', stack: [{ text: 'Amount in words', bold: true }, amountInWords(r.totalValue), { text: paid, margin: [0, 6, 0, 0] },
        { text: 'Seller\'s declaration', bold: true, margin: [0, 10, 0, 0] },
        'I declare that the old gold sold above belongs to me, that I have the right to sell it and that it is not stolen or pledged. I accept the weights, the tested purity and the value shown.'] },
      { width: 200, table: { widths: ['*', 80], body: rows }, layout: 'lightHorizontalLines' },
    ],
    columnGap: 16, margin: [0, 10, 0, 0],
  };
}

const signatures = (p: OldGoldReceiptPrint): Content => ({
  columns: [{ text: '\n\nSeller\'s signature', margin: [0, 18, 0, 0] }, { stack: [`For ${p.companyName}`, { text: '\n\nAuthorised signatory', margin: [0, 18, 0, 0] }], alignment: 'right' }],
  margin: [0, 24, 0, 0],
});

/** Client-side old-gold purchase voucher (OldGoldExchange.md §1.6): header and logo from pdf-settings.json (`exports.sales-old-gold`). */
export async function printOldGoldVoucher(p: OldGoldReceiptPrint): Promise<OldGoldReceiptPrint> {
  const r = p.receipt;
  const content: Content[] = [
    { text: 'OLD GOLD PURCHASE VOUCHER', style: 'title' },
    { text: `Posted ${r.postedAt ? formatDateTime(r.postedAt) : ''}`, style: 'note' },
    parties(p), linesTable(r), summary(r), signatures(p),
  ];
  const blob = await createPdf({ exportKey: 'sales-old-gold', title: `Old gold voucher ${r.number ?? ''}`, content, generatedAt: new Date(),
    overrides: { page: { orientation: 'portrait' }, header: { show: { taxId: false } } },
    styles: { title: { fontSize: 14, bold: true, alignment: 'center' }, note: { fontSize: 8, alignment: 'center', margin: [0, 0, 0, 8] } } });
  downloadFile(blob, `${(r.number ?? r.draftRef).replace(/[^A-Za-z0-9._-]/g, '_')}.pdf`);
  return p;
}
