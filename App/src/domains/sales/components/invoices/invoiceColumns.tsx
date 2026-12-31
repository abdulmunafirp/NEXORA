import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import {
  INVOICE_STATUSES, INVOICE_STATUS_LABELS, STOCK_LABELS, STOCK_STATUSES, type SalesInvoiceSummary,
} from '../../models/invoiceModels';
import { formatMoney, formatWeight } from '../../models/salesModels';
import { AccountingTag } from '../OrderAdvances';
import { InvoiceStatusTag, StockTag } from './InvoiceParts';

const customer = (r: SalesInvoiceSummary) => (r.isWalkIn ? `${r.walkInName ?? ''} (walk-in${r.walkInMobile ? ` · ${r.walkInMobile}` : ''})` : `${r.customerName} ${r.customerCode}`);

/** Sales invoices (SalesInvoices.md §5): number, date, customer (walk-in mobile masked), items, weight, taxable, GST, total, payment, status, stock and accounting. */
export const INVOICE_COLUMNS: readonly DataColumn<SalesInvoiceSummary>[] = [
  { key: 'number', title: 'Invoice', sortable: true, width: 190, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'invoiceDate', title: 'Date', sortable: true, width: 120, value: (r) => r.invoiceDate, render: (r) => formatAccountingDate(r.invoiceDate),
    exportValue: (r) => formatAccountingDate(r.invoiceDate) },
  { key: 'customer', title: 'Customer', sortable: true, width: 220, value: customer },
  { key: 'lineCount', title: 'Items', width: 80, responsive: ['lg'], value: (r) => r.lineCount },
  { key: 'netWeight', title: 'Net weight', width: 120, responsive: ['lg'], value: (r) => r.netWeight,
    render: (r) => <span className="tabular-nums">{formatWeight(r.netWeight)}</span>, exportValue: (r) => formatWeight(r.netWeight) },
  { key: 'taxable', title: 'Taxable', width: 130, responsive: ['xl'], value: (r) => r.taxable,
    render: (r) => <span className="tabular-nums">{formatMoney(r.taxable)}</span>, exportValue: (r) => formatMoney(r.taxable) },
  { key: 'tax', title: 'GST', width: 120, responsive: ['xl'], value: (r) => r.tax,
    render: (r) => <span className="tabular-nums">{formatMoney(r.tax)}</span>, exportValue: (r) => formatMoney(r.tax) },
  { key: 'total', title: 'Total', sortable: true, width: 140, value: (r) => r.total,
    render: (r) => <b className="tabular-nums">{formatMoney(r.total)}</b>, exportValue: (r) => formatMoney(r.total) },
  { key: 'paymentModes', title: 'Paid by', width: 130, responsive: ['lg'], value: (r) => r.paymentModes ?? '' },
  { key: 'status', title: 'Status', sortable: true, width: 140, filterOptions: INVOICE_STATUSES.map((s) => ({ label: INVOICE_STATUS_LABELS[s], value: s })),
    value: (r) => INVOICE_STATUS_LABELS[r.status], render: (r) => <InvoiceStatusTag status={r.status} /> },
  { key: 'stockStatus', title: 'Stock', width: 150, filterOptions: STOCK_STATUSES.map((s) => ({ label: STOCK_LABELS[s], value: s })),
    value: (r) => r.stockDocumentNumber ?? STOCK_LABELS[r.stockStatus], render: (r) => <StockTag status={r.stockStatus} document={r.stockDocumentNumber} /> },
  { key: 'accounting', title: 'Accounting', width: 150, responsive: ['lg'], value: (r) => r.journalNumber ?? r.accountingStatus,
    render: (r) => <AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={null} /> },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];
