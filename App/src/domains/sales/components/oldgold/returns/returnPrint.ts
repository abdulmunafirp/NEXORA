import type { Content, TableCell } from 'pdfmake/interfaces';
import { downloadFile } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { amountInWords } from '@/shared/pdf/amountInWords';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { brandColors } from '@/shared/theme/theme';
import { RETURN_MODE_LABELS, type OldGoldReturn, type OldGoldReturnPrint } from '../../../models/oldGoldReturnModels';
import { MODE_LABELS } from '../../../models/salesModels';

/** Amounts: Indian grouping, two decimals, no currency sign (the column heads say ₹). */
const amt = (value: number) => value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const wt = (value: number) => value.toLocaleString('en-IN', { minimumFractionDigits: 3, maximumFractionDigits: 3 });
const right = (text: string, bold = false): TableCell => ({ text, alignment: 'right', bold });
const head = (titles: readonly string[]): TableCell[] => titles.map((t) => ({ text: t, bold: true, color: '#ffffff', fillColor: brandColors.primary }));

/** The branch, the customer and the voucher. */
function parties(p: OldGoldReturnPrint): Content {
  const r = p.return;
  return {
    columns: [
      { stack: [{ text: 'From', bold: true }, p.companyName, `Branch: ${p.unitName} (${p.unitCode})`] },
      { stack: [{ text: 'Customer', bold: true }, `${r.customerName} (${r.customerCode})`] },
      { stack: [`Voucher no.: ${r.number ?? ''}`, `Date: ${formatAccountingDate(r.returnDate)}`, `Returned as: ${RETURN_MODE_LABELS[r.mode]}`] },
    ],
    columnGap: 12, margin: [0, 0, 0, 8],
  };
}

/** Gold: the lots given back. */
function lotsTable(r: OldGoldReturn): Content {
  const rows: TableCell[][] = r.lines.map((l) => [String(l.lineNo), `${l.lotNumber}\n${l.categoryCode} · ${l.purityCode ?? ''}`, right(`${l.purityPercent}`),
    right(wt(l.grossWeight)), right(wt(l.fineWeight))]);
  return { table: { headerRows: 1, widths: [14, '*', 50, 70, 70], body: [head(['#', 'Lot', 'Purity %', 'Weight (g)', 'Fine (g)']), ...rows] }, layout: 'lightHorizontalLines', fontSize: 8 };
}

/** The fine returned and (Cash / Bank) the rate, amount and payment, with the customer's acknowledgement. */
function summary(r: OldGoldReturn): Content {
  const money = r.mode !== 'Gold';
  const rows: TableCell[][] = [['Fine returned (g)', right(wt(r.fineWeight))],
    ...(money ? [['Fine rate ₹/g', right(amt(r.fineRate))], [{ text: 'Amount ₹', bold: true }, right(amt(r.amount), true)]] as TableCell[][] : [])];
  const paid = money ? `Paid by ${r.paymentMode ? MODE_LABELS[r.paymentMode] : ''}${r.paymentReference ? ` (${r.paymentReference})` : ''}` : 'Fine gold handed over from the lots above';
  return {
    columns: [
      { width: '*', stack: [...(money ? [{ text: 'Amount in words', bold: true }, amountInWords(r.amount)] : []), { text: paid, margin: [0, 6, 0, 0] },
        { text: 'Customer\'s acknowledgement', bold: true, margin: [0, 10, 0, 0] },
        `I have received the above in settlement of ${wt(r.fineWeight)} g fine ${r.metalCode} of my old-gold metal balance.`] },
      { width: 200, table: { widths: ['*', 80], body: rows }, layout: 'lightHorizontalLines' },
    ],
    columnGap: 16, margin: [0, 10, 0, 0],
  };
}

const signatures = (p: OldGoldReturnPrint): Content => ({
  columns: [{ text: '\n\nCustomer\'s signature', margin: [0, 18, 0, 0] }, { stack: [`For ${p.companyName}`, { text: '\n\nAuthorised signatory', margin: [0, 18, 0, 0] }], alignment: 'right' }],
  margin: [0, 24, 0, 0],
});

/** Client-side balance return voucher (OldGoldExchange.md §3.4): header and logo from pdf-settings.json (`exports.sales-old-gold-return`). */
export async function printReturnVoucher(p: OldGoldReturnPrint): Promise<OldGoldReturnPrint> {
  const r = p.return;
  const content: Content[] = [
    { text: 'OLD GOLD BALANCE RETURN VOUCHER', style: 'title' },
    { text: `Posted ${r.postedAt ? formatDateTime(r.postedAt) : ''}`, style: 'note' },
    parties(p), ...(r.lines.length > 0 ? [lotsTable(r)] : []), summary(r), signatures(p),
  ];
  const blob = await createPdf({ exportKey: 'sales-old-gold-return', title: `Balance return ${r.number ?? ''}`, content, generatedAt: new Date(),
    overrides: { page: { orientation: 'portrait' }, header: { show: { taxId: false } } },
    styles: { title: { fontSize: 14, bold: true, alignment: 'center' }, note: { fontSize: 8, alignment: 'center', margin: [0, 0, 0, 8] } } });
  downloadFile(blob, `${(r.number ?? r.draftRef).replace(/[^A-Za-z0-9._-]/g, '_')}.pdf`);
  return p;
}
