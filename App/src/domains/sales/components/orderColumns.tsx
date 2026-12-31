import { Tag } from 'antd';
import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import {
  JOB_ORDER_COLORS, JOB_ORDER_LABELS, ORDER_STATUSES, ORDER_TYPES, RATE_LABELS, RATE_OPTIONS, STATUS_LABELS, TYPE_LABELS, formatMoney, formatWeight,
  type SalesOrderSummary,
} from '../models/salesModels';
import { OrderStatusTag } from './OrderParts';

const date = (key: 'bookingDate' | 'promisedDate', title: string, sortKey: string): DataColumn<SalesOrderSummary> => ({
  key: sortKey, title, sortable: true, width: 120, value: (r) => r[key], render: (r) => formatAccountingDate(r[key]), exportValue: (r) => formatAccountingDate(r[key]),
});

/** Sales orders (SalesOrders.md §5): number, customer, type and rate option, karigar and job order, dates, weight, estimate, advance and status. */
export const ORDER_COLUMNS: readonly DataColumn<SalesOrderSummary>[] = [
  { key: 'number', title: 'Order', sortable: true, width: 170, value: (r) => r.number ?? r.draftRef,
    render: (r) => (r.number ? <b>{r.number}</b> : <span className="text-ink-muted">{r.draftRef}</span>) },
  { key: 'customer', title: 'Customer', sortable: true, width: 220, value: (r) => `${r.customerCode} ${r.customerName}`,
    render: (r) => <span>{r.customerName} <span className="text-ink-muted">{r.customerCode}</span></span> },
  { key: 'orderType', title: 'Type', width: 190, filterOptions: ORDER_TYPES.map((t) => ({ label: TYPE_LABELS[t], value: t })), value: (r) => TYPE_LABELS[r.orderType],
    render: (r) => <span className="flex flex-wrap gap-1"><Tag>{TYPE_LABELS[r.orderType]}</Tag>{r.rateOption !== 'NotApplicable' && <Tag color="gold">{RATE_LABELS[r.rateOption]}</Tag>}</span> },
  { key: 'rateOption', title: 'Gold rate', width: 120, responsive: ['xl'], filterOptions: RATE_OPTIONS.map((o) => ({ label: RATE_LABELS[o], value: o })),
    value: (r) => (r.lockedRatePerGram !== null ? `${formatMoney(r.lockedRatePerGram)}/g` : RATE_LABELS[r.rateOption]) },
  { key: 'karigar', title: 'Karigar', width: 190, responsive: ['lg'], value: (r) => `${r.karigarName ?? '—'}${r.jobOrderNumber ? ` · ${r.jobOrderNumber}` : ''}`,
    render: (r) => <span>{r.karigarName ?? '—'}{r.jobOrderStatus !== 'NotRequired' && <Tag color={JOB_ORDER_COLORS[r.jobOrderStatus]} className="ml-1">{r.jobOrderNumber ?? JOB_ORDER_LABELS[r.jobOrderStatus]}</Tag>}</span> },
  date('bookingDate', 'Booked', 'bookingDate'),
  date('promisedDate', 'Promised', 'promisedDate'),
  { key: 'estNetWeight', title: 'Est. net', width: 120, responsive: ['lg'], value: (r) => r.estNetWeight,
    render: (r) => <span className="tabular-nums">{formatWeight(r.estNetWeight)}</span>, exportValue: (r) => formatWeight(r.estNetWeight) },
  { key: 'estTotal', title: 'Estimate', sortable: true, width: 140, value: (r) => r.estTotal,
    render: (r) => <span className="tabular-nums">{formatMoney(r.estTotal)}</span>, exportValue: (r) => formatMoney(r.estTotal) },
  { key: 'advanceHeld', title: 'Advance', width: 130, responsive: ['lg'], value: (r) => r.advanceHeld,
    render: (r) => <span className="tabular-nums">{formatMoney(r.advanceHeld)}</span>, exportValue: (r) => formatMoney(r.advanceHeld) },
  { key: 'status', title: 'Status', sortable: true, width: 130, filterOptions: ORDER_STATUSES.map((s) => ({ label: STATUS_LABELS[s], value: s })),
    value: (r) => STATUS_LABELS[r.status], render: (r) => <OrderStatusTag status={r.status} /> },
  { key: 'unitName', title: 'Branch', width: 150, responsive: ['xl'], value: (r) => r.unitName ?? '' },
];
