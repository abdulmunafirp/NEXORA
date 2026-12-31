import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { BILL_STATUSES, formatMoney, type BillSummary } from '../models/purchasingModels';
import { BillStatusTag } from './BillStatusTag';

const filterOf = (values: readonly string[]) => values.map((v) => ({ label: v, value: v }));

const dateColumn = (key: keyof BillSummary & string, title: string, sortable = false): DataColumn<BillSummary> => ({
  key, title, sortable, width: 120, value: (b) => b[key], render: (b) => formatAccountingDate(String(b[key])), exportValue: (b) => formatAccountingDate(String(b[key])),
});

/** Accounting and stock status: '—' while nothing is due, the journal / receipt number once there. */
const followUp = (status: string, reference: string | null) => (status === 'NotRequired' ? '—' : reference ?? status);

/** Supplier bills (SupplierBills.md §1.11): our number (draft reference before posting), supplier, their no., dates, total and statuses. */
export const BILL_COLUMNS: readonly DataColumn<BillSummary>[] = [
  { key: 'number', title: 'Number', sortable: true, width: 170, value: (b) => b.number ?? b.draftRef,
    render: (b) => (b.number ? <b>{b.number}</b> : <span className="text-ink-muted">{b.draftRef}</span>) },
  { key: 'party', title: 'Supplier', sortable: true, width: 220, value: (b) => `${b.partyCode} ${b.partyName}`, render: (b) => <span>{b.partyName} <span className="text-ink-muted">{b.partyCode}</span></span> },
  { key: 'supplierBillNo', title: 'Their no.', width: 140, value: (b) => b.supplierBillNo },
  dateColumn('billDate', 'Bill date', true),
  dateColumn('dueDate', 'Due date'),
  { key: 'total', title: 'Total', sortable: true, width: 150, value: (b) => b.totalAmount, render: (b) => <span className="tabular-nums">{formatMoney(b.totalAmount)}</span>,
    exportValue: (b) => formatMoney(b.totalAmount) },
  { key: 'status', title: 'Status', sortable: true, width: 120, filterOptions: filterOf(BILL_STATUSES), value: (b) => b.status, render: (b) => <BillStatusTag status={b.status} /> },
  { key: 'accountingStatus', title: 'Accounts', width: 150, responsive: ['md'], value: (b) => followUp(b.accountingStatus, b.journalNumber),
    render: (b) => (b.accountingStatus === 'Posted' ? b.journalNumber : <BillStatusTag status={b.accountingStatus} />) },
  { key: 'stockStatus', title: 'Stock', width: 150, responsive: ['lg'], value: (b) => followUp(b.stockStatus, b.stockDocumentNumber),
    render: (b) => (b.stockStatus === 'Received' ? b.stockDocumentNumber : <BillStatusTag status={b.stockStatus} />) },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (b) => b.unitName ?? '' },
];
