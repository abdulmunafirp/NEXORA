import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { BILL_STATUSES, formatMoney } from '../../models/purchasingModels';
import { RETURN_STOCK_STATUSES, STOCK_STATUS_LABELS, type ReturnSummary } from '../../models/returnModels';
import { BillStatusTag } from '../BillStatusTag';

const filterOf = (values: readonly string[]) => values.map((v) => ({ label: v, value: v }));

const money = (key: 'taxableAmount' | 'taxAmount' | 'totalAmount', title: string, sortKey?: string): DataColumn<ReturnSummary> => ({
  key: sortKey ?? key, title, sortable: sortKey !== undefined, width: 140, value: (r) => r[key],
  render: (r) => <span className="tabular-nums">{formatMoney(r[key])}</span>, exportValue: (r) => formatMoney(r[key]),
});

/** Purchase returns (SupplierBills.md §2.5): debit note number (draft reference before posting), bill, supplier, date, amounts and statuses. */
export const RETURN_COLUMNS: readonly DataColumn<ReturnSummary>[] = [
  { key: 'number', title: 'Debit note', sortable: true, width: 170, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'billNumber', title: 'Against bill', width: 160, value: (r) => r.billNumber },
  { key: 'party', title: 'Supplier', sortable: true, width: 220, value: (r) => `${r.partyCode} ${r.partyName}`, render: (r) => <span>{r.partyName} <span className="text-ink-muted">{r.partyCode}</span></span> },
  { key: 'returnDate', title: 'Date', sortable: true, width: 120, value: (r) => r.returnDate, render: (r) => formatAccountingDate(r.returnDate),
    exportValue: (r) => formatAccountingDate(r.returnDate) },
  money('taxableAmount', 'Taxable'),
  money('taxAmount', 'GST'),
  money('totalAmount', 'Total', 'amount'),
  { key: 'status', title: 'Status', sortable: true, width: 120, filterOptions: filterOf(BILL_STATUSES), value: (r) => r.status, render: (r) => <BillStatusTag status={r.status} /> },
  { key: 'stockStatus', title: 'Stock', width: 140, filterOptions: RETURN_STOCK_STATUSES.map((s) => ({ label: STOCK_STATUS_LABELS[s], value: s })),
    value: (r) => r.stockDocumentNumber ?? STOCK_STATUS_LABELS[r.stockStatus],
    render: (r) => (r.stockDocumentNumber ? r.stockDocumentNumber : <BillStatusTag status={r.stockStatus} />) },
  { key: 'accountingStatus', title: 'Accounts', width: 150, responsive: ['md'], value: (r) => r.journalNumber ?? r.accountingStatus,
    render: (r) => (r.accountingStatus === 'Posted' ? r.journalNumber : <BillStatusTag status={r.accountingStatus} />) },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];
