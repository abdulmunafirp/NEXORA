import { Table, Tag, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatWeight } from '@/domains/inventory/models/stockModels';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { LEDGER_PAGE_SIZE } from '../../models/reportModels';
import type { OrderBook, OrderBookRow } from '../../models/operationalReportModels';
import { Totals } from '../registers/registerCells';
import { CategoryTotalsTable } from './categoryTotalsTable';
import { Money } from './operationalCells';

/** Days to the promised date, or the days overdue in red. */
function promiseText(r: OrderBookRow) {
  if (r.overdue) return <Tag color="red">{`${r.daysOverdue} days overdue`}</Tag>;
  if (r.status === 'Invoiced' || r.status === 'Cancelled') return '';
  return `${r.daysToPromise} days`;
}

/** Locked rates of a rate-fixed order ("22K 13,260.00 / g · 10.000 g"). */
function lockText(r: OrderBookRow) {
  if (r.rateLocks.length === 0) return <Typography.Text type="secondary">{r.rateOption}</Typography.Text>;
  return r.rateLocks.map((l) => `${l.purityCode} ${l.ratePerGram.toLocaleString('en-IN', { minimumFractionDigits: 2 })} / g · ${formatWeight(l.lockedNetWeight)}`).join('; ');
}

const COLUMNS: ColumnsType<OrderBookRow> = [
  { key: 'number', title: 'Order', width: 160, render: (_: unknown, r) => r.number },
  { key: 'status', title: 'Status', width: 130, render: (_: unknown, r) => <Tag>{r.status}</Tag> },
  { key: 'party', title: 'Customer', render: (_: unknown, r) => r.partyName },
  { key: 'karigar', title: 'Karigar / job order', width: 200, responsive: ['md'], render: (_: unknown, r) => [r.karigarName, r.jobOrderNumber].filter(Boolean).join(' · ') },
  { key: 'booked', title: 'Booked', width: 110, responsive: ['lg'], render: (_: unknown, r) => formatAccountingDate(r.bookingDate) },
  { key: 'promised', title: 'Promised', width: 110, render: (_: unknown, r) => formatAccountingDate(r.promisedDate) },
  { key: 'due', title: 'Due', width: 140, render: (_: unknown, r) => promiseText(r) },
  { key: 'rate', title: 'Rate', width: 240, responsive: ['lg'], render: (_: unknown, r) => lockText(r) },
  { key: 'weight', title: 'Est. net weight', width: 130, align: 'right', render: (_: unknown, r) => formatWeight(r.estNetWeight) },
  { key: 'total', title: 'Est. total', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.estTotal} /> },
  { key: 'advance', title: 'Advance held', width: 130, align: 'right', render: (_: unknown, r) => <Money value={r.advanceHeld} /> },
];

interface OrderBookTableProps {
  readonly book: OrderBook;
  readonly loading: boolean;
  readonly page: number;
  readonly onPage: (page: number) => void;
}

/** Confirmed sales orders at the as-of date with days to promise / overdue and the totals of the filtered set. */
export function OrderBookTable({ book, loading, page, onPage }: OrderBookTableProps) {
  const t = book.totals;
  return (
    <>
      <Totals items={[{ title: 'Orders', value: t.orders, count: true }, { title: 'Overdue', value: t.overdue, count: true }, { title: 'Advance held', value: t.advanceHeld },
        { title: 'Estimated total', value: t.estTotal }]} />
      <Table<OrderBookRow> rowKey={(r) => r.orderId} size="small" sticky scroll={{ x: 'max-content' }} loading={loading} columns={COLUMNS} dataSource={book.orders.items}
        rowClassName={(r) => (r.overdue ? 'bg-red-50' : '')}
        pagination={{ current: page, pageSize: LEDGER_PAGE_SIZE, total: book.orders.totalCount, showSizeChanger: false, onChange: onPage, showTotal: (n) => `${n} orders` }} />
      <CategoryTotalsTable totals={book.categoryTotals} note="Order lines with their estimated net weight." />
    </>
  );
}
