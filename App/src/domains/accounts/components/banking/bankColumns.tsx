import { Tag } from 'antd';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatAmount } from '../../models/amountFormat';
import type { BankAccount, BankTransaction } from '../../models/bankModels';

/** Columns of the bank / cash account list (client-side table; account numbers masked). */
export const BANK_ACCOUNT_COLUMNS: readonly DataColumn<BankAccount>[] = [
  { key: 'name', title: 'Name', value: (a) => a.name, sortable: true, searchable: true, render: (a) => <b>{a.name}</b> },
  { key: 'kind', title: 'Kind', value: (a) => a.kind, sortable: true, width: 100, filterOptions: [{ label: 'Bank', value: 'Bank' }, { label: 'Cash', value: 'Cash' }], render: (a) => <Tag>{a.kind}</Tag> },
  { key: 'bankName', title: 'Bank', value: (a) => a.bankName ?? '', width: 160, responsive: ['md'] },
  { key: 'accountNumberMasked', title: 'Account no.', value: (a) => a.accountNumberMasked ?? '', width: 140, responsive: ['md'] },
  { key: 'ledger', title: 'Ledger account', value: (a) => (a.ledgerAccountCode ? `${a.ledgerAccountCode} ${a.ledgerAccountName ?? ''}` : ''), width: 200, responsive: ['lg'] },
  {
    key: 'bookBalance', title: 'Book balance', value: (a) => a.bookBalance, exportValue: (a) => `${formatAmount(a.bookBalance)} ${a.currencyCode}`, sortable: true, width: 160,
    render: (a) => <span className="tabular-nums">{formatAmount(a.bookBalance)} <span className="text-ink-muted">{a.currencyCode}</span></span>,
  },
  activeColumn<BankAccount>(),
];

export const BANK_TRANSACTION_COLUMNS = [
  { key: 'date', title: 'Date', width: 110, render: (_: unknown, t: BankTransaction) => formatAccountingDate(t.postingDate) },
  { key: 'number', title: 'Number', width: 160, render: (_: unknown, t: BankTransaction) => t.journalNumber },
  { key: 'description', title: 'Description', render: (_: unknown, t: BankTransaction) => t.description, responsive: ['md' as const] },
  { key: 'debit', title: 'Receipts', width: 120, align: 'right' as const, render: (_: unknown, t: BankTransaction) => formatAmount(t.debit || null) },
  { key: 'credit', title: 'Payments', width: 120, align: 'right' as const, render: (_: unknown, t: BankTransaction) => formatAmount(t.credit || null) },
  { key: 'balance', title: 'Balance', width: 140, align: 'right' as const, render: (_: unknown, t: BankTransaction) => formatAmount(t.balance) },
  {
    key: 'cleared', title: 'Cleared', width: 120,
    render: (_: unknown, t: BankTransaction) => (t.clearedDate ? <Tag color="success">{formatAccountingDate(t.clearedDate)}</Tag> : <span className="text-ink-muted">—</span>),
  },
];
