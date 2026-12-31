import { Tag } from 'antd';
import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import {
  DOCUMENT_STATUSES, PIECE_STATUSES, formatMoney, formatWeight, type StockDocumentSummary, type StockLot, type StockMovement, type StockPiece,
  type StockSummaryRow,
} from '../../models/stockModels';
import { StatusTag } from './StatusTag';

const filterOf = (values: readonly string[]) => values.map((v) => ({ label: v, value: v }));

const weightColumn = <T,>(key: string, title: string, value: (row: T) => number | null): DataColumn<T> => ({
  key, title, value, width: 120, render: (r) => <span className="tabular-nums">{formatWeight(value(r))}</span>, exportValue: (r) => formatWeight(value(r)),
});

const moneyColumn = <T,>(key: string, title: string, value: (row: T) => number | null): DataColumn<T> => ({
  key, title, value, width: 140, render: (r) => <span className="tabular-nums">{formatMoney(value(r))}</span>, exportValue: (r) => formatMoney(value(r)),
});

/** Pieces of the Stock screen; the cost column only for users with inventory.cost.view. */
export function pieceColumns(canSeeCost: boolean): readonly DataColumn<StockPiece>[] {
  return [
    { key: 'tagNo', title: 'Tag no.', value: (p) => p.tagNo, width: 160, render: (p) => <b>{p.tagNo}</b> },
    { key: 'description', title: 'Description', value: (p) => p.description },
    { key: 'category', title: 'Category', value: (p) => `${p.categoryCode} ${p.purityCode}`, width: 140 },
    weightColumn<StockPiece>('grossWeight', 'Gross', (p) => p.grossWeight),
    weightColumn<StockPiece>('netWeight', 'Net', (p) => p.netWeight),
    { key: 'huid', title: 'HUID', value: (p) => p.huid ?? '', width: 100, render: (p) => p.huid ?? (p.huidRequired ? <Tag color="orange">Missing</Tag> : '—') },
    { key: 'location', title: 'Location', value: (p) => p.locationName, width: 150, responsive: ['md'] },
    { key: 'status', title: 'Status', value: (p) => p.status, width: 120, filterOptions: filterOf(PIECE_STATUSES), render: (p) => <StatusTag status={p.status} /> },
    ...(canSeeCost ? [moneyColumn<StockPiece>('costTotal', 'Cost', (p) => p.costTotal)] : []),
  ];
}

/** Lots (untagged jewellery, bullion, old gold); open cost only with inventory.cost.view. */
export function lotColumns(canSeeCost: boolean): readonly DataColumn<StockLot>[] {
  return [
    { key: 'lotNo', title: 'Lot no.', value: (l) => l.lotNo, width: 160, render: (l) => <b>{l.lotNo}</b> },
    { key: 'category', title: 'Category', value: (l) => `${l.categoryCode} ${l.purityCode}`, width: 150 },
    { key: 'valuation', title: 'Valuation', value: (l) => l.valuation, width: 110, render: (l) => (l.valuation === 'Average' ? 'Metal pool' : 'Own cost') },
    weightColumn<StockLot>('openGrossWeight', 'Open gross', (l) => l.openGrossWeight),
    weightColumn<StockLot>('openFineWeight', 'Open fine', (l) => l.openFineWeight),
    { key: 'location', title: 'Location', value: (l) => l.locationName, width: 150, responsive: ['md'] },
    { key: 'status', title: 'Status', value: (l) => l.status, width: 100, filterOptions: filterOf(['Open', 'Closed']), render: (l) => <StatusTag status={l.status} /> },
    ...(canSeeCost ? [moneyColumn<StockLot>('openCost', 'Open cost', (l) => l.openCost)] : []),
  ];
}

/** Stock per location, category and karat (equal to the movements of the ledger). */
export function summaryColumns(canSeeCost: boolean): readonly DataColumn<StockSummaryRow>[] {
  return [
    { key: 'location', title: 'Location', value: (s) => s.locationName, sortable: true, searchable: true },
    { key: 'category', title: 'Category', value: (s) => `${s.categoryCode} ${s.purityCode}`, sortable: true, searchable: true, width: 160 },
    { key: 'pieces', title: 'Pieces', value: (s) => s.pieces, sortable: true, width: 90 },
    weightColumn<StockSummaryRow>('grossWeight', 'Gross', (s) => s.grossWeight),
    weightColumn<StockSummaryRow>('netWeight', 'Net', (s) => s.netWeight),
    weightColumn<StockSummaryRow>('fineWeight', 'Fine', (s) => s.fineWeight),
    ...(canSeeCost ? [moneyColumn<StockSummaryRow>('value', 'Value', (s) => s.value)] : []),
  ];
}

/** Documents of one type (number after posting, the draft reference before). */
export function documentColumns(canSeeCost: boolean): readonly DataColumn<StockDocumentSummary>[] {
  return [
    { key: 'number', title: 'Number', value: (d) => d.number ?? d.draftRef, width: 170, render: (d) => (d.number ? <b>{d.number}</b> : <span className="text-ink-muted">{d.draftRef}</span>) },
    { key: 'documentDate', title: 'Date', value: (d) => d.documentDate, width: 120, render: (d) => formatAccountingDate(d.documentDate), exportValue: (d) => formatAccountingDate(d.documentDate) },
    { key: 'status', title: 'Status', value: (d) => d.status, width: 120, filterOptions: filterOf(DOCUMENT_STATUSES), render: (d) => <StatusTag status={d.status} /> },
    { key: 'lineCount', title: 'Lines', value: (d) => d.lineCount, width: 80 },
    ...(canSeeCost ? [moneyColumn<StockDocumentSummary>('totalValue', 'Value', (d) => d.totalValue)] : []),
    { key: 'accountingStatus', title: 'Accounts', value: (d) => d.accountingStatus, width: 120, render: (d) => (d.accountingStatus === 'NotRequired' ? '—' : <StatusTag status={d.accountingStatus} />) },
    { key: 'createdBy', title: 'Created by', value: (d) => userLabel(d.createdBy), width: 160, responsive: ['lg'] },
  ];
}

/** The movements of a piece (its history in the ledger). */
export const MOVEMENT_COLUMNS: readonly DataColumn<StockMovement>[] = [
  { key: 'occurredAt', title: 'When', value: (m) => m.occurredAt, width: 160, render: (m) => formatDateTime(m.occurredAt) },
  { key: 'document', title: 'Document', value: (m) => m.documentNumber, width: 150 },
  { key: 'movementType', title: 'Movement', value: (m) => m.movementType, width: 120 },
  { key: 'route', title: 'From → to', value: (m) => `${m.fromLocationName ?? '—'} → ${m.toLocationName ?? '—'}` },
];
