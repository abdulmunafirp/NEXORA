import type { Content, TableCell } from 'pdfmake/interfaces';
import { downloadFile } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { brandColors } from '@/shared/theme/theme';
import { formatAmount } from '../../models/amountFormat';
import type { VoucherPrint } from '../../models/voucherModels';

const TITLES = { Receipt: 'Receipt voucher', Payment: 'Payment voucher', Contra: 'Contra voucher' } as const;

/** Header facts of the voucher: number, date, bank / cash account, counter party, instrument. */
function facts(v: VoucherPrint): Content {
  const party = v.voucherType === 'Contra' ? `To: ${v.counterBankAccountName ?? ''}` : `${v.voucherType === 'Receipt' ? 'Received from' : 'Paid to'}: ${v.partyName ?? v.payee ?? ''}`;
  const bank = `${v.voucherType === 'Receipt' ? 'Received into' : 'From'}: ${v.bankAccountName ?? ''}${v.bankName ? ` (${v.bankName}${v.accountNumberMasked ? ` ${v.accountNumberMasked}` : ''})` : ''}`;
  return {
    columns: [
      { stack: [`No.: ${v.number ?? `${v.draftNumber} (DRAFT – not posted)`}`, `Date: ${formatAccountingDate(v.journalDate)}`, `Branch: ${v.branchCode ?? ''}`] },
      { stack: [bank, party, v.instrumentNo ? `Instrument: ${v.instrumentNo}${v.instrumentDate ? ` of ${formatAccountingDate(v.instrumentDate)}` : ''}` : ''] },
    ],
    margin: [0, 0, 0, 8],
  };
}

function linesTable(v: VoucherPrint): Content {
  const head: TableCell[] = ['#', 'Account', 'Party / document', 'Debit', 'Credit'].map((t) => ({ text: t, bold: true, color: '#ffffff', fillColor: brandColors.primary }));
  const rows: TableCell[][] = v.lines.map((l) => [String(l.lineNo), `${l.accountCode ?? ''} ${l.accountName ?? ''}${l.description ? `\n${l.description}` : ''}`,
    `${l.partyName ?? ''}${l.documentRef ? ` ${l.documentRef}` : ''}`, { text: formatAmount(l.debit || null), alignment: 'right' }, { text: formatAmount(l.credit || null), alignment: 'right' }]);
  const total: TableCell[] = [{ text: 'Total', colSpan: 3, bold: true }, '', '', { text: formatAmount(v.amount), alignment: 'right', bold: true }, { text: formatAmount(v.amount), alignment: 'right', bold: true }];
  return { table: { headerRows: 1, widths: [18, '*', 120, 70, 70], body: [head, ...rows, total] }, layout: 'lightHorizontalLines' };
}

function signatures(v: VoucherPrint): Content {
  return {
    columns: [`Prepared by: ${userLabel(v.preparedBy)}`, `Submitted by: ${userLabel(v.submittedBy)}`, `Posted by: ${userLabel(v.postedBy)}${v.postedAt ? `\n${formatDateTime(v.postedAt)}` : ''}`],
    margin: [0, 24, 0, 0],
  };
}

/** Client-side PDF of a voucher (P2B-Q14): header from pdf-settings.json, one layout per voucher type (`exports.voucher-<type>`). */
export async function printVoucher(v: VoucherPrint): Promise<VoucherPrint> {
  const title = TITLES[v.voucherType];
  const content: Content[] = [
    { text: v.companyName, style: 'brand' },
    { text: title, style: 'title' },
    facts(v),
    linesTable(v),
    { text: `Amount: ${formatAmount(v.amount)} ${v.currencyCode}`, bold: true, margin: [0, 8, 0, 0] },
    { text: `Narration: ${v.narration}`, margin: [0, 4, 0, 0] },
    signatures(v),
  ];
  const blob = await createPdf({ exportKey: `voucher-${v.voucherType.toLowerCase()}`, title, content, generatedAt: new Date(),
    styles: { brand: { fontSize: 11, color: brandColors.primary, bold: true }, title: { fontSize: 14, bold: true, margin: [0, 2, 0, 8] } } });
  downloadFile(blob, `${(v.number ?? v.draftNumber).replace(/[^A-Za-z0-9._-]/g, '_')}.pdf`);
  return v;
}
