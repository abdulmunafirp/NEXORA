import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { OLD_GOLD_STATUSES, OLD_GOLD_STATUS_LABELS } from '../../../models/oldGoldModels';
import {
  OLD_GOLD_RETURN_MODES, OLD_GOLD_RETURN_STOCK_STATUSES, RETURN_MODE_LABELS, RETURN_STOCK_LABELS, type OldGoldReturnSummary,
} from '../../../models/oldGoldReturnModels';
import { formatMoney, formatWeight } from '../../../models/salesModels';
import { AccountingTag } from '../../OrderAdvances';
import { OldGoldStatusTag } from '../OldGoldParts';
import { ReturnModeTag, ReturnStockTag } from './ReturnParts';

/** Balance returns (OldGoldExchange.md §3.4): number, date, customer, mode, fine, amount, status, stock, accounting, branch. */
export const RETURN_COLUMNS: readonly DataColumn<OldGoldReturnSummary>[] = [
  { key: 'number', title: 'Return', sortable: true, width: 180, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'date', title: 'Date', sortable: true, width: 120, value: (r) => r.returnDate, render: (r) => formatAccountingDate(r.returnDate), exportValue: (r) => formatAccountingDate(r.returnDate) },
  { key: 'customer', title: 'Customer', sortable: true, width: 220, value: (r) => `${r.customerName} (${r.customerCode})` },
  { key: 'mode', title: 'Returned as', width: 130, filterOptions: OLD_GOLD_RETURN_MODES.map((m) => ({ label: RETURN_MODE_LABELS[m], value: m })),
    value: (r) => RETURN_MODE_LABELS[r.mode], render: (r) => <ReturnModeTag mode={r.mode} /> },
  { key: 'metal', title: 'Metal', width: 90, value: (r) => r.metalCode },
  { key: 'fineWeight', title: 'Fine (g)', width: 120, value: (r) => r.fineWeight, exportValue: (r) => formatWeight(r.fineWeight),
    render: (r) => <span className="tabular-nums">{formatWeight(r.fineWeight)}</span> },
  { key: 'amount', title: 'Amount', sortable: true, width: 130, value: (r) => r.amount, exportValue: (r) => formatMoney(r.amount),
    render: (r) => (r.mode === 'Gold' ? '—' : <b className="tabular-nums">{formatMoney(r.amount)}</b>) },
  { key: 'status', title: 'Status', sortable: true, width: 130, filterOptions: OLD_GOLD_STATUSES.map((s) => ({ label: OLD_GOLD_STATUS_LABELS[s], value: s })),
    value: (r) => OLD_GOLD_STATUS_LABELS[r.status], render: (r) => <OldGoldStatusTag status={r.status} /> },
  { key: 'stockStatus', title: 'Stock', width: 150, filterOptions: OLD_GOLD_RETURN_STOCK_STATUSES.map((s) => ({ label: RETURN_STOCK_LABELS[s], value: s })),
    value: (r) => r.stockDocumentNumber ?? RETURN_STOCK_LABELS[r.stockStatus], render: (r) => <ReturnStockTag status={r.stockStatus} document={r.stockDocumentNumber} /> },
  { key: 'accounting', title: 'Accounting', width: 150, responsive: ['lg'], value: (r) => r.journalNumber ?? r.accountingStatus,
    render: (r) => <AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={null} /> },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];
