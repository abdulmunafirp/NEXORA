import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import {
  RETURN_STATUSES, RETURN_STATUS_LABELS, RETURN_STOCK_LABELS, RETURN_STOCK_STATUSES, type SalesReturnSummary,
} from '../../models/returnModels';
import { formatMoney } from '../../models/salesModels';
import { AccountingTag } from '../OrderAdvances';
import { ReturnStatusTag, ReturnStockTag } from './ReturnParts';

const money = (title: string, key: 'total' | 'refunded' | 'credit', bold = false): DataColumn<SalesReturnSummary> => ({
  key, title, width: 130, sortable: key === 'total', value: (r) => r[key], exportValue: (r) => formatMoney(r[key]),
  render: (r) => (bold ? <b className="tabular-nums">{formatMoney(r[key])}</b> : <span className="tabular-nums">{formatMoney(r[key])}</span>),
});

/** The customer: a walk-in by name with the masked mobile. */
const customerOf = (r: SalesReturnSummary) => (r.isWalkIn ? `${r.walkInName ?? r.customerName}${r.walkInMobile ? ` · ${r.walkInMobile}` : ''}` : `${r.customerName} (${r.customerCode})`);

/** Sales returns (SalesReturnsAndReceipts.md §6): credit note, date, invoice, customer, pieces, total, refunded, credit, status, stock, accounting. */
export const RETURN_COLUMNS: readonly DataColumn<SalesReturnSummary>[] = [
  { key: 'number', title: 'Credit note', sortable: true, width: 190, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'date', title: 'Date', sortable: true, width: 120, value: (r) => r.returnDate, render: (r) => formatAccountingDate(r.returnDate), exportValue: (r) => formatAccountingDate(r.returnDate) },
  { key: 'invoice', title: 'Invoice', sortable: true, width: 180, value: (r) => r.invoiceNumber },
  { key: 'customer', title: 'Customer', sortable: true, width: 220, value: customerOf },
  { key: 'lines', title: 'Pieces', width: 80, value: (r) => r.lineCount },
  money('Total', 'total', true), money('Refunded', 'refunded'), money('Credit', 'credit'),
  { key: 'status', title: 'Status', sortable: true, width: 130, filterOptions: RETURN_STATUSES.map((s) => ({ label: RETURN_STATUS_LABELS[s], value: s })),
    value: (r) => RETURN_STATUS_LABELS[r.status], render: (r) => <ReturnStatusTag status={r.status} /> },
  { key: 'stockStatus', title: 'Stock', width: 150, filterOptions: RETURN_STOCK_STATUSES.map((s) => ({ label: RETURN_STOCK_LABELS[s], value: s })),
    value: (r) => r.stockDocumentNumber ?? RETURN_STOCK_LABELS[r.stockStatus], render: (r) => <ReturnStockTag status={r.stockStatus} document={r.stockDocumentNumber} /> },
  { key: 'accounting', title: 'Accounting', width: 150, responsive: ['lg'], value: (r) => r.journalNumber ?? r.accountingStatus,
    render: (r) => <AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={null} /> },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];
