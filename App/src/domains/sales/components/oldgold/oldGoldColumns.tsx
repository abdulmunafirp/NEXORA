import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import {
  OLD_GOLD_SETTLEMENTS, OLD_GOLD_STATUSES, OLD_GOLD_STATUS_LABELS, OLD_GOLD_STOCK_LABELS, OLD_GOLD_STOCK_STATUSES, SETTLEMENT_LABELS, oldGoldCustomer,
  METAL_SOURCE_LABELS, type CustomerMetalBalance, type CustomerMetalLedgerRow, type OldGoldReceiptSummary,
} from '../../models/oldGoldModels';
import { formatMoney, formatWeight } from '../../models/salesModels';
import { AccountingTag } from '../OrderAdvances';
import { OldGoldStatusTag, OldGoldStockTag, SettlementTag } from './OldGoldParts';

const weight = (title: string, key: 'fineWeight' | 'creditedFineWeight'): DataColumn<OldGoldReceiptSummary> => ({
  key, title, width: 120, value: (r) => r[key], exportValue: (r) => formatWeight(r[key]), render: (r) => <span className="tabular-nums">{formatWeight(r[key])}</span>,
});

/** Old-gold receipts (OldGoldExchange.md §1.6): number, date, customer, settlement, weights, value, status, stock, accounting, branch. */
export const OLD_GOLD_COLUMNS: readonly DataColumn<OldGoldReceiptSummary>[] = [
  { key: 'number', title: 'Receipt', sortable: true, width: 180, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'date', title: 'Date', sortable: true, width: 120, value: (r) => r.receiptDate, render: (r) => formatAccountingDate(r.receiptDate), exportValue: (r) => formatAccountingDate(r.receiptDate) },
  { key: 'customer', title: 'Customer', sortable: true, width: 220, value: (r) => oldGoldCustomer(r) },
  { key: 'settlement', title: 'Settlement', width: 140, filterOptions: OLD_GOLD_SETTLEMENTS.map((s) => ({ label: SETTLEMENT_LABELS[s], value: s })),
    value: (r) => `${SETTLEMENT_LABELS[r.settlement]}${r.orderNumber ? ` · ${r.orderNumber}` : ''}`, render: (r) => <span><SettlementTag settlement={r.settlement} />{r.orderNumber ?? ''}</span> },
  { key: 'metal', title: 'Metal', width: 90, value: (r) => r.metalCode },
  { key: 'lines', title: 'Lines', width: 70, value: (r) => r.lineCount },
  weight('Fine (g)', 'fineWeight'), weight('Credited (g)', 'creditedFineWeight'),
  { key: 'value', title: 'Value', sortable: true, width: 130, value: (r) => r.totalValue, exportValue: (r) => formatMoney(r.totalValue),
    render: (r) => <b className="tabular-nums">{formatMoney(r.totalValue)}</b> },
  { key: 'status', title: 'Status', sortable: true, width: 130, filterOptions: OLD_GOLD_STATUSES.map((s) => ({ label: OLD_GOLD_STATUS_LABELS[s], value: s })),
    value: (r) => OLD_GOLD_STATUS_LABELS[r.status], render: (r) => <OldGoldStatusTag status={r.status} /> },
  { key: 'stockStatus', title: 'Stock', width: 150, filterOptions: OLD_GOLD_STOCK_STATUSES.map((s) => ({ label: OLD_GOLD_STOCK_LABELS[s], value: s })),
    value: (r) => r.stockDocumentNumber ?? OLD_GOLD_STOCK_LABELS[r.stockStatus], render: (r) => <OldGoldStockTag status={r.stockStatus} document={r.stockDocumentNumber} /> },
  { key: 'accounting', title: 'Accounting', width: 150, responsive: ['lg'], value: (r) => r.journalNumber ?? r.accountingStatus,
    render: (r) => <AccountingTag status={r.accountingStatus} journal={r.journalNumber} message={null} /> },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];

/** Customer metal balances (OldGoldExchange.md §1.5): customer, branch, metal, fine weight held, carried value (with inventory.cost.view). */
export const BALANCE_COLUMNS: readonly DataColumn<CustomerMetalBalance>[] = [
  { key: 'customer', title: 'Customer', value: (b) => `${b.customerName} (${b.customerCode})` },
  { key: 'unitName', title: 'Branch', width: 170, value: (b) => b.unitName ?? '' },
  { key: 'metal', title: 'Metal', width: 90, value: (b) => b.metalCode },
  { key: 'fineWeight', title: 'Fine held (g)', width: 140, value: (b) => b.fineWeight, exportValue: (b) => formatWeight(b.fineWeight),
    render: (b) => <b className="tabular-nums">{formatWeight(b.fineWeight)}</b> },
  { key: 'carriedValue', title: 'Carried value', width: 150, value: (b) => b.carriedValue ?? '', exportValue: (b) => (b.carriedValue === null ? '' : formatMoney(b.carriedValue)),
    render: (b) => (b.carriedValue === null ? '—' : <span className="tabular-nums">{formatMoney(b.carriedValue)}</span>) },
  { key: 'openOnly', title: 'Show', width: 120, filterOptions: [{ label: 'Open only', value: 'true' }, { label: 'All', value: 'false' }], value: (b) => (b.fineWeight > 0 ? 'Open' : 'Settled') },
  { key: 'updatedAt', title: 'Last change', width: 170, responsive: ['lg'], value: (b) => b.updatedAt, render: (b) => formatDateTime(b.updatedAt), exportValue: (b) => formatDateTime(b.updatedAt) },
];

/** Customer metal ledger rows (credit +, debit −), newest first. */
export const LEDGER_COLUMNS = [
  { key: 'date', title: 'Date', width: 120, render: (_: unknown, e: CustomerMetalLedgerRow) => formatAccountingDate(e.entryDate) },
  { key: 'source', title: 'Source', render: (_: unknown, e: CustomerMetalLedgerRow) => `${METAL_SOURCE_LABELS[e.sourceType] ?? e.sourceType} ${e.sourceNumber}` },
  { key: 'fine', title: 'Fine (g)', width: 120, render: (_: unknown, e: CustomerMetalLedgerRow) => <span className="tabular-nums">{formatWeight(e.fineWeight)}</span> },
  { key: 'after', title: 'Balance after (g)', width: 150, render: (_: unknown, e: CustomerMetalLedgerRow) => <span className="tabular-nums">{formatWeight(e.balanceFineAfter)}</span> },
  { key: 'value', title: 'Carried value', width: 140, render: (_: unknown, e: CustomerMetalLedgerRow) => (e.carriedValue === null ? '—' : formatMoney(e.carriedValue)) },
];
