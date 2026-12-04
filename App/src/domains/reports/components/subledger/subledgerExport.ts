import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import type { ExportCell, ExportTable } from '../../hooks/useReportExport';
import { formatStatementAmount } from '../../models/reportFormat';
import type { Ageing, AgeingItem, PartyStatement } from '../../models/registerModels';

/** Reconciliation and fallback notes of an ageing (printed under the title block). */
function ageingNotes(ageing: Ageing): string[] {
  const notes = ageing.reconciliation.map((r) =>
    `${r.accountCode ?? 'Account'}: open items ${formatStatementAmount(r.openItems)}, ledger ${formatStatementAmount(r.ledgerBalance)}${r.flagged ? `, DIFFERENCE ${formatStatementAmount(r.difference)}` : ', agrees'}`);
  return ageing.settingsFallback ? ['Ageing settings could not be read; defaults used.', ...notes] : notes;
}

/** Ageing: one row per group (its open items below it when shown) and the totals row; bucket columns from the answer. */
export function ageingExport(ageing: Ageing, unallocatedLabel: string): ExportTable {
  const headers = ['Party / group', 'Category', 'Item', 'Due date', 'Days', ...ageing.bucketLabels, unallocatedLabel, 'Balance'];
  const itemRow = (i: AgeingItem): ExportCell[] => {
    const buckets: ExportCell[] = ageing.bucketLabels.map((label) => (!i.unallocated && label === i.bucket ? i.openAmount : null));
    return [null, null, [i.journalNumber, i.documentRef].filter((x) => x).join(' '), formatAccountingDate(i.dueDate), String(i.days), ...buckets, i.unallocated ? i.openAmount : null, null];
  };
  const rows = [...ageing.rows, ageing.totals].flatMap((r) => [
    [r === ageing.totals ? 'Total' : r.label, r.category, null, null, null, ...r.buckets, r.unallocated, r.balance] as ExportCell[],
    ...(r.items ?? []).map(itemRow),
  ]);
  return { headers, rows, notes: ageingNotes(ageing), formatNumber: formatStatementAmount };
}

/** Party statement (statement layout): opening, transactions with running balance, closing, then the open items at the end date. */
export function statementExport(s: PartyStatement): ExportTable {
  const headers = ['Date', 'Journal', 'Type', 'Document', 'Description', 'Debit', 'Credit', 'Balance'];
  const line = (label: string, balance: number, debit: number | null = null, credit: number | null = null): ExportCell[] => [null, null, null, null, label, debit, credit, balance];
  const transactions = s.transactions.map((t): ExportCell[] => [formatAccountingDate(t.date), t.journalNumber, t.journalType, t.documentRef, t.description, t.debit || null, t.credit || null, t.balance]);
  const open = s.openItems.map((i): ExportCell[] => [formatAccountingDate(i.documentDate), i.journalNumber, i.kind, i.documentRef,
    `Due ${formatAccountingDate(i.dueDate)}, ${i.days} days, ${i.unallocated ? 'unallocated' : i.bucket}`, null, null, i.unallocated ? -i.openAmount : i.openAmount]);
  const rows = [line('Opening balance', s.openingBalance), ...transactions, line('Closing balance', s.closingBalance, s.totalDebit, s.totalCredit),
    line(`Open items at ${formatAccountingDate(s.to)}`, s.openItemsTotal), ...open];
  const notes = s.flagged ? [`The closing balance differs from the open items by ${formatStatementAmount(s.difference)}.`] : [];
  return { headers, rows, notes, formatNumber: formatStatementAmount };
}
