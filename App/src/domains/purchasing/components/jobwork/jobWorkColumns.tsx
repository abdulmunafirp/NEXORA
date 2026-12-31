import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { formatMoney, formatWeight } from '../../models/purchasingModels';
import {
  JOB_ORDER_STATUSES, JOB_WORK_DOCUMENT_STATUSES, KIND_LABELS, METAL_DOCUMENT_KINDS, formatFine,
  type JobOrderSummary, type JobReceiptSummary, type KarigarBalance, type KarigarLedgerRow, type MetalDocumentSummary, LEDGER_TYPE_LABELS,
  SETTLEMENT_STATUSES, type MetalSettlementSummary,
} from '../../models/jobWorkModels';
import { RETURN_STOCK_STATUSES, STOCK_STATUS_LABELS } from '../../models/returnModels';
import { BillStatusTag } from '../BillStatusTag';

const filterOf = (values: readonly string[]) => values.map((v) => ({ label: v, value: v }));

type Numbered = { readonly number: string | null; readonly draftRef: string };
type Party = { readonly partyName: string; readonly partyCode: string };
type Answered = { readonly stockStatus: keyof typeof STOCK_STATUS_LABELS; readonly stockDocumentNumber: string | null; readonly accountingStatus: string; readonly journalNumber: string | null };

function numberColumn<T extends Numbered>(title: string): DataColumn<T> {
  return {
    key: 'number', title, sortable: true, width: 170, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>),
  };
}

function partyColumn<T extends Party>(): DataColumn<T> {
  return {
    key: 'party', title: 'Karigar', sortable: true, value: (r) => `${r.partyCode} ${r.partyName}`,
    render: (r) => <span>{r.partyName} <span className="text-ink-muted">{r.partyCode}</span></span>,
  };
}

function answerColumns<T extends Answered>(): DataColumn<T>[] {
  return [
    { key: 'stockStatus', title: 'Stock', width: 150, filterOptions: RETURN_STOCK_STATUSES.map((s) => ({ label: STOCK_STATUS_LABELS[s], value: s })),
      value: (r) => r.stockDocumentNumber ?? STOCK_STATUS_LABELS[r.stockStatus],
      render: (r) => (r.stockDocumentNumber ? r.stockDocumentNumber : <BillStatusTag status={r.stockStatus} />) },
    { key: 'accountingStatus', title: 'Accounts', width: 150, responsive: ['md'], value: (r) => r.journalNumber ?? r.accountingStatus,
      render: (r) => (r.accountingStatus === 'Posted' ? r.journalNumber : <BillStatusTag status={r.accountingStatus} />) },
  ];
}

const weight = <T,>(key: string, title: string, get: (r: T) => number, sortKey?: string): DataColumn<T> => ({
  key: sortKey ?? key, title, sortable: sortKey !== undefined, width: 130, value: get,
  render: (r) => <span className="tabular-nums">{formatWeight(get(r))}</span>, exportValue: (r) => formatWeight(get(r)),
});

/** Job orders (KarigarJobWork.md §1.2). */
export const JOB_ORDER_COLUMNS: readonly DataColumn<JobOrderSummary>[] = [
  numberColumn('Job order'),
  partyColumn(),
  { key: 'orderDate', title: 'Date', sortable: true, width: 120, value: (r) => r.orderDate, render: (r) => formatAccountingDate(r.orderDate),
    exportValue: (r) => formatAccountingDate(r.orderDate) },
  { key: 'promisedDate', title: 'Promised', width: 120, value: (r) => r.promisedDate ?? '', render: (r) => (r.promisedDate ? formatAccountingDate(r.promisedDate) : '—'),
    exportValue: (r) => (r.promisedDate ? formatAccountingDate(r.promisedDate) : '') },
  { key: 'pieces', title: 'Pieces received', width: 140, value: (r) => `${r.piecesReceived} / ${r.piecesOrdered}` },
  { key: 'status', title: 'Status', sortable: true, width: 120, filterOptions: filterOf(JOB_ORDER_STATUSES), value: (r) => r.status, render: (r) => <BillStatusTag status={r.status} /> },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];

/** Metal issues and returns (§1.3). */
export const METAL_DOCUMENT_COLUMNS: readonly DataColumn<MetalDocumentSummary>[] = [
  numberColumn('Document'),
  { key: 'kind', title: 'Kind', width: 130, filterOptions: METAL_DOCUMENT_KINDS.map((k) => ({ label: KIND_LABELS[k], value: k })), value: (r) => KIND_LABELS[r.kind] },
  partyColumn(),
  { key: 'documentDate', title: 'Date', sortable: true, width: 120, value: (r) => r.documentDate, render: (r) => formatAccountingDate(r.documentDate),
    exportValue: (r) => formatAccountingDate(r.documentDate) },
  { key: 'jobOrderNumber', title: 'Job order', width: 150, value: (r) => r.jobOrderNumber ?? '' },
  weight<MetalDocumentSummary>('totalFineWeight', 'Fine', (r) => r.totalFineWeight, 'fine'),
  { key: 'status', title: 'Status', width: 120, filterOptions: filterOf(JOB_WORK_DOCUMENT_STATUSES), value: (r) => r.status, render: (r) => <BillStatusTag status={r.status} /> },
  ...answerColumns<MetalDocumentSummary>(),
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];

/** Job-work receipts (§1.4). */
export const JOB_RECEIPT_COLUMNS: readonly DataColumn<JobReceiptSummary>[] = [
  numberColumn('Receipt'),
  partyColumn(),
  { key: 'jobOrderNumber', title: 'Job order', width: 150, value: (r) => r.jobOrderNumber },
  { key: 'receiptDate', title: 'Date', sortable: true, width: 120, value: (r) => r.receiptDate, render: (r) => formatAccountingDate(r.receiptDate),
    exportValue: (r) => formatAccountingDate(r.receiptDate) },
  { key: 'pieceCount', title: 'Pieces', width: 90, value: (r) => r.pieceCount },
  weight<JobReceiptSummary>('consumedWeight', 'Consumed fine', (r) => r.consumedWeight),
  weight<JobReceiptSummary>('owedWeight', 'Owed fine', (r) => r.owedWeight),
  { key: 'owedValue', title: 'Owed value', width: 140, value: (r) => r.owedValue, render: (r) => <span className="tabular-nums">{formatMoney(r.owedValue)}</span>,
    exportValue: (r) => formatMoney(r.owedValue) },
  { key: 'status', title: 'Status', width: 120, filterOptions: filterOf(JOB_WORK_DOCUMENT_STATUSES), value: (r) => r.status, render: (r) => <BillStatusTag status={r.status} /> },
  ...answerColumns<JobReceiptSummary>(),
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];

/** Karigar metal balances (§1.5): Dr = the karigar holds our metal, Cr = metal owed to the karigar (valued). */
export const BALANCE_COLUMNS: readonly DataColumn<KarigarBalance>[] = [
  { key: 'party', title: 'Karigar', sortable: true, searchable: true, value: (r) => `${r.partyName} ${r.partyCode}`,
    render: (r) => <span>{r.partyName} <span className="text-ink-muted">{r.partyCode}</span></span> },
  { key: 'metalCode', title: 'Metal', width: 100, sortable: true, value: (r) => r.metalCode ?? '' },
  { key: 'fineBalance', title: 'Fine balance', width: 160, sortable: true, value: (r) => r.fineBalance,
    render: (r) => <span className="tabular-nums">{formatFine(r.fineBalance)}</span>, exportValue: (r) => formatFine(r.fineBalance) },
  { key: 'owedValue', title: 'Owed value', width: 150, sortable: true, value: (r) => r.owedValue,
    render: (r) => <span className="tabular-nums">{r.owedValue > 0 ? formatMoney(r.owedValue) : '—'}</span>, exportValue: (r) => formatMoney(r.owedValue) },
  { key: 'unitName', title: 'Branch', width: 160, sortable: true, value: (r) => r.unitName ?? '' },
];

/** A karigar's ledger (§1.5) with its running balance. */
export const LEDGER_COLUMNS: readonly DataColumn<KarigarLedgerRow>[] = [
  { key: 'entryDate', title: 'Date', width: 120, sortable: true, value: (r) => r.entryDate, render: (r) => formatAccountingDate(r.entryDate),
    exportValue: (r) => formatAccountingDate(r.entryDate) },
  { key: 'documentType', title: 'Type', width: 140, value: (r) => LEDGER_TYPE_LABELS[r.documentType] ?? r.documentType },
  { key: 'documentNumber', title: 'Document', width: 170, searchable: true, value: (r) => r.documentNumber },
  weight<KarigarLedgerRow>('debitWeight', 'Debit (issued)', (r) => r.debitWeight),
  weight<KarigarLedgerRow>('creditWeight', 'Credit (returned / consumed)', (r) => r.creditWeight),
  { key: 'runningBalance', title: 'Balance', width: 150, value: (r) => r.runningBalance,
    render: (r) => <span className="tabular-nums">{formatFine(r.runningBalance)}</span>, exportValue: (r) => formatFine(r.runningBalance) },
  { key: 'owedValueChange', title: 'Owed value', width: 140, value: (r) => r.owedValueChange,
    render: (r) => <span className="tabular-nums">{r.owedValueChange !== 0 ? formatMoney(r.owedValueChange) : '—'}</span>, exportValue: (r) => formatMoney(r.owedValueChange) },
];

const optionalMoney = (value: number | null) => (value === null ? '—' : formatMoney(value));

/** Fine-gold settlements (§2.1); money columns are blank without inventory.cost.view. */
export const SETTLEMENT_COLUMNS: readonly DataColumn<MetalSettlementSummary>[] = [
  numberColumn('Settlement'),
  partyColumn(),
  { key: 'settlementDate', title: 'Date', sortable: true, width: 120, value: (r) => r.settlementDate, render: (r) => formatAccountingDate(r.settlementDate),
    exportValue: (r) => formatAccountingDate(r.settlementDate) },
  weight<MetalSettlementSummary>('totalFineWeight', 'Fine', (r) => r.totalFineWeight, 'fine'),
  { key: 'payableRelieved', title: 'Payable relieved', width: 150, value: (r) => r.payableRelieved ?? 0, render: (r) => optionalMoney(r.payableRelieved),
    exportValue: (r) => optionalMoney(r.payableRelieved) },
  { key: 'gainLoss', title: 'Gain / loss', width: 140, responsive: ['lg'], value: (r) => r.gainLoss ?? 0, render: (r) => optionalMoney(r.gainLoss),
    exportValue: (r) => optionalMoney(r.gainLoss) },
  { key: 'status', title: 'Status', width: 120, filterOptions: filterOf(SETTLEMENT_STATUSES), value: (r) => r.status, render: (r) => <BillStatusTag status={r.status} /> },
  ...answerColumns<MetalSettlementSummary>(),
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];
