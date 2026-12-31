import { DeleteOutlined } from '@ant-design/icons';
import { Button, Form, InputNumber, Table, Tag } from 'antd';
import type { FormListFieldData } from 'antd';
import type { SalesInvoicePreviewLine } from '../../models/invoiceModels';
import { formatMaking, formatMoney, formatWeight, type SalesFormOptions } from '../../models/salesModels';

interface ItemsProps {
  readonly options: SalesFormOptions;
  readonly lines: readonly SalesInvoicePreviewLine[];
}

type Row = { readonly field: FormListFieldData; readonly priced: SalesInvoicePreviewLine | undefined; readonly remove: () => void };

/** The piece of a row: tag (or Repair), HUID, description, karat and weights (from the server's pricing of the tag); the order line it sells. */
function PieceCell({ row }: { readonly row: Row }) {
  const p = row.priced;
  const tagNo = Form.useWatch(['lines', row.field.name, 'tagNo']) as string | null | undefined;
  const orderLineId = Form.useWatch(['lines', row.field.name, 'orderLineId']) as string | null | undefined;
  return (
    <span>
      {tagNo ? <Tag>{tagNo}</Tag> : <Tag color="blue">Repair</Tag>}{orderLineId && <Tag color="purple">Order line</Tag>}{p ? `${p.description} ` : ''}
      {p && <span className="text-ink-muted">{p.categoryCode}{p.purityCode ? ` · ${p.purityCode}` : ''} · {formatWeight(p.netWeight)} net{p.huid ? ` · HUID ${p.huid}` : ''}</span>}
    </span>
  );
}

/** Rate: the board rate, editable with sales.invoice.override-rate (beyond the tolerance the posting needs approval). */
function RateCell({ row, editable }: { readonly row: Row; readonly editable: boolean }) {
  const p = row.priced;
  const board = p?.boardRate ?? null;
  if (p?.rateSource === 'Locked' && p.lockedRate !== null) {
    const rest = p.netWeight - p.lockedWeight;
    return <span>Locked {formatMoney(p.lockedRate)}/g on {formatWeight(p.lockedWeight)}{rest > 0 && board !== null ? ` + ${formatWeight(rest)} at ${formatMoney(board)}/g` : ''}</span>;
  }
  if (p?.kind === 'Service') return <span>Service {formatMoney(p.serviceCharge)}</span>;
  if (!editable) return <span>{board === null ? '—' : `${formatMoney(board)}/g`}</span>;
  return (
    <Form.Item name={[row.field.name, 'rate']} className="mb-0!" extra={board === null ? undefined : `Board ${formatMoney(board)}/g`}>
      <InputNumber min={0.01} precision={2} className="w-full" placeholder="Board rate" />
    </Form.Item>
  );
}

/** Discount on the making charge, with sales.invoice.discount (beyond the limit the posting needs approval). */
function DiscountCell({ row, editable }: { readonly row: Row; readonly editable: boolean }) {
  if (!editable) return <span>{formatMoney(row.priced?.discount ?? 0)}</span>;
  return (
    <Form.Item name={[row.field.name, 'discount']} className="mb-0!">
      <InputNumber min={0} precision={2} className="w-full" placeholder="None" />
    </Form.Item>
  );
}

function columns(options: SalesFormOptions) {
  return [
    { key: 'no', title: '#', width: 40, render: (_: unknown, r: Row) => r.field.name + 1 },
    { key: 'piece', title: 'Item', render: (_: unknown, r: Row) => <PieceCell row={r} /> },
    { key: 'making', title: 'Making · wastage', width: 150, render: (_: unknown, r: Row) => (r.priced ? `${formatMaking(r.priced.makingBasis, r.priced.makingValue)} · ${r.priced.wastagePercent}%` : '—') },
    { key: 'rate', title: 'Rate', width: 160, render: (_: unknown, r: Row) => <RateCell row={r} editable={options.canOverrideRate === true} /> },
    { key: 'discount', title: 'Discount', width: 130, render: (_: unknown, r: Row) => <DiscountCell row={r} editable={options.canDiscount === true} /> },
    { key: 'stones', title: 'Stones ₹', width: 130, render: (_: unknown, r: Row) => (
      <Form.Item name={[r.field.name, 'stoneValue']} className="mb-0!"><InputNumber min={0} precision={2} className="w-full" placeholder="0" /></Form.Item>) },
    { key: 'value', title: 'Value', width: 130, render: (_: unknown, r: Row) => <b className="tabular-nums">{r.priced ? formatMoney(r.priced.lineValue) : '—'}</b> },
    { key: 'remove', title: '', width: 48, render: (_: unknown, r: Row) => <Button type="text" danger icon={<DeleteOutlined />} aria-label="Remove item" onClick={r.remove} /> },
  ];
}

/** The items of the invoice with the counter's changes; values come from the server preview. */
export function InvoiceItems({ options, lines }: ItemsProps) {
  return (
    <Form.List name="lines">
      {(fields, { remove }) => (
        <Table<Row> rowKey={(r) => r.field.key} size="small" pagination={false} scroll={{ x: 1000 }} locale={{ emptyText: 'Scan a tag to add an item.' }}
          dataSource={fields.map((field, i) => ({ field, priced: lines[i], remove: () => remove(field.name) }))} columns={columns(options)} />
      )}
    </Form.List>
  );
}
