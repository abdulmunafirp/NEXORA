import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { MODE_LABELS, PAYMENT_MODES, type PaymentSummary } from '../models/paymentModels';
import { BILL_STATUSES, formatMoney } from '../models/purchasingModels';
import { BillStatusTag } from './BillStatusTag';

const filterOf = (values: readonly string[]) => values.map((v) => ({ label: v, value: v }));

const money = (key: 'paidAmount' | 'discountAmount' | 'advanceAmount', title: string, sortKey?: string): DataColumn<PaymentSummary> => ({
  key: sortKey ?? key, title, sortable: sortKey !== undefined, width: 140, value: (p) => p[key],
  render: (p) => <span className="tabular-nums">{formatMoney(p[key])}</span>, exportValue: (p) => formatMoney(p[key]),
});

/** Supplier payments (SupplierPayments.md §1.7): our number (draft reference before posting), supplier, date, mode, amounts and statuses. */
export const PAYMENT_COLUMNS: readonly DataColumn<PaymentSummary>[] = [
  { key: 'number', title: 'Number', sortable: true, width: 170, value: (p) => p.number ?? p.draftRef,
    render: (p) => (p.number ? <b>{p.number}</b> : <span className="text-ink-muted">{p.draftRef}</span>) },
  { key: 'party', title: 'Supplier', sortable: true, width: 220, value: (p) => `${p.partyCode} ${p.partyName}`, render: (p) => <span>{p.partyName} <span className="text-ink-muted">{p.partyCode}</span></span> },
  { key: 'paymentDate', title: 'Date', sortable: true, width: 120, value: (p) => p.paymentDate, render: (p) => formatAccountingDate(p.paymentDate),
    exportValue: (p) => formatAccountingDate(p.paymentDate) },
  { key: 'mode', title: 'Mode', width: 130, filterOptions: PAYMENT_MODES.map((m) => ({ label: MODE_LABELS[m], value: m })), value: (p) => MODE_LABELS[p.mode],
    render: (p) => <span>{MODE_LABELS[p.mode]}{p.instrumentNo && <span className="text-ink-muted"> {p.instrumentNo}</span>}</span> },
  { key: 'bankAccountName', title: 'Paid from', width: 170, responsive: ['lg'], value: (p) => p.bankAccountName },
  money('paidAmount', 'Paid', 'amount'),
  money('discountAmount', 'Discount'),
  money('advanceAmount', 'Advance'),
  { key: 'status', title: 'Status', sortable: true, width: 120, filterOptions: filterOf(BILL_STATUSES), value: (p) => p.status, render: (p) => <BillStatusTag status={p.status} /> },
  { key: 'accountingStatus', title: 'Accounts', width: 150, responsive: ['md'], value: (p) => (p.accountingStatus === 'NotRequired' ? '—' : p.journalNumber ?? p.accountingStatus),
    render: (p) => (p.accountingStatus === 'Posted' ? p.journalNumber : <BillStatusTag status={p.accountingStatus} />) },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (p) => p.unitName ?? '' },
];
