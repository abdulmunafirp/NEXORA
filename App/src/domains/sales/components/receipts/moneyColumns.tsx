import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { MONEY_STATUSES, MONEY_STATUS_LABELS, type CustomerMoneySummary } from '../../models/receiptModels';
import { ADVANCE_MODES, MODE_LABELS, formatMoney } from '../../models/salesModels';
import { AccountingTag } from '../OrderAdvances';
import { MoneyStatusTag } from './MoneyView';

const money = (title: string, key: 'amount' | 'allocated' | 'discount' | 'onAccount', bold = false): DataColumn<CustomerMoneySummary> => ({
  key, title, width: 130, sortable: key === 'amount', value: (r) => r[key], exportValue: (r) => formatMoney(r[key]),
  render: (r) => (bold ? <b className="tabular-nums">{formatMoney(r[key])}</b> : <span className="tabular-nums">{formatMoney(r[key])}</span>),
});

const COMMON_START: readonly DataColumn<CustomerMoneySummary>[] = [
  { key: 'number', title: 'Number', sortable: true, width: 180, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'date', title: 'Date', sortable: true, width: 120, value: (r) => r.date, render: (r) => formatAccountingDate(r.date), exportValue: (r) => formatAccountingDate(r.date) },
  { key: 'customer', title: 'Customer', sortable: true, width: 220, value: (r) => `${r.customerName} ${r.customerCode}` },
  { key: 'mode', title: 'Mode · account', width: 220, filterOptions: ADVANCE_MODES.map((m) => ({ label: MODE_LABELS[m], value: m })),
    value: (r) => `${MODE_LABELS[r.mode]} · ${r.bankAccountName}` },
];

const COMMON_END: readonly DataColumn<CustomerMoneySummary>[] = [
  { key: 'status', title: 'Status', sortable: true, width: 140, filterOptions: MONEY_STATUSES.map((s) => ({ label: MONEY_STATUS_LABELS[s], value: s })),
    value: (r) => MONEY_STATUS_LABELS[r.status], render: (r) => <MoneyStatusTag status={r.status} /> },
  { key: 'accounting', title: 'Accounting', width: 150, responsive: ['lg'], value: (r) => r.journalNumber ?? r.accountingStatus,
    render: (r) => <AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={null} /> },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];

/** Customer receipts (SalesReturnsAndReceipts.md §2.3): number, date, customer, mode, amount, allocated, discount, on account, status, accounting. */
export const RECEIPT_COLUMNS: readonly DataColumn<CustomerMoneySummary>[] = [
  ...COMMON_START, money('Amount', 'amount', true), money('Allocated', 'allocated'), money('Discount', 'discount'), money('On account', 'onAccount'), ...COMMON_END,
];

/** Customer refunds (§3): number, date, customer, mode, amount, status, accounting. */
export const REFUND_COLUMNS: readonly DataColumn<CustomerMoneySummary>[] = [...COMMON_START, money('Amount', 'amount', true), ...COMMON_END];
